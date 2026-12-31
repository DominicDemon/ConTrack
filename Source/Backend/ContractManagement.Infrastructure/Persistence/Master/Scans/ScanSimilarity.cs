using System.Text.Json;
using System.Text.RegularExpressions;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Internal.Scans;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

internal sealed record ScanProfile(string[] Codes, string[] TaxIds, Dictionary<string, int> Counts)
{
    public static ScanProfile From(ScanKeywordResult result)
    {
        string[] Values(ScanKeywordType kind) =>
            result
                .Keywords.Where(k => k.Type == kind)
                .Select(k => k.Value.Trim().ToUpperInvariant())
                .Where(v => v.Length > 0)
                .Distinct()
                .ToArray();
        var text = Regex.Replace(result.Text, @"--- Trang \d+ ---", "").Normalize().ToUpperInvariant();
        var words = Regex.Matches(text, @"[\p{L}\p{N}]+").Select(m => m.Value).Take(16000).ToArray();
        // Adjacent words distinguish similar forms better than isolated common words.
        var pairs = words.Zip(words.Skip(1), (a, b) => a + " " + b);
        return new(
            Values(ScanKeywordType.ContractCode),
            Values(ScanKeywordType.TaxCode),
            pairs.GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count())
        );
    }

    public string? Match(ScanProfile other)
    {
        var code = Codes.Intersect(other.Codes).Any();
        var tax = TaxIds.Intersect(other.TaxIds).Any();
        if (code && tax)
            return "Trùng số hợp đồng và mã số thuế";
        if (
            (!code && Codes.Length > 0 && other.Codes.Length > 0)
            || (!tax && TaxIds.Length > 0 && other.TaxIds.Length > 0)
            || Counts.Count < 20
            || other.Counts.Count < 20
        )
            return null;
        static double Norm(Dictionary<string, int> v) => Math.Sqrt(v.Values.Sum(n => (double)n * n));
        var dot = Counts.Sum(p => (double)p.Value * other.Counts.GetValueOrDefault(p.Key));
        var score = dot / (Norm(Counts) * Norm(other.Counts));
        return score >= 0.90 ? $"Nội dung OCR tương đồng {score:P0}" : null;
    }
}

// The confirmation retry and the OCR worker consume the same bytes. Bound the
// short-lived in-memory cache so they do not run Tesseract three times.
internal sealed class RecentScanReads : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 8 * 1024 * 1024 });

    public void Dispose() => cache.Dispose();

    public async Task<ScanKeywordResult> ReadAsync(IScanKeywordReader reader, byte[] content, CancellationToken ct)
    {
        var hash = ScanDuplicates.Hash(content);
        if (cache.TryGetValue(hash, out ScanKeywordResult? previous) && previous != null)
            return previous;
        var result = await reader.ReadAsync(content, ct);
        cache.Set(
            hash,
            result,
            new MemoryCacheEntryOptions()
                .SetSize(512 + 2L * result.Text.Length + result.Keywords.Sum(k => 128L + 2L * k.Value.Length))
                .SetAbsoluteExpiration(TimeSpan.FromMinutes(2))
        );
        return result;
    }
}

internal sealed class ReusingKeywordReader(ContractScanKeywordReader reader, RecentScanReads recent) : IScanKeywordReader
{
    public Task<ScanKeywordResult> ReadAsync(byte[] file, CancellationToken cancellationToken = default) =>
        recent.ReadAsync(reader, file, cancellationToken);
}

// Keep a protected search index next to each encrypted file. Only the database decides
// which candidates are visible. Missing indexes never prevent an exact SHA-256 check.
public sealed class ScanSimilarity(
    IScanKeywordReader reader,
    IFileStore files,
    IDataProtectionProvider keys,
    IHttpContextAccessor context,
    ILogger<ScanSimilarity> logger
)
{
    internal sealed record Candidate(string Key, string Name);

    private readonly TimeSpan budget = TimeSpan.FromSeconds(35);
    private readonly System.Diagnostics.Stopwatch elapsed = new();
    private readonly IDataProtector protector = keys.CreateProtector("ConTrack.ScanProfile.v1");
    private readonly List<(string Name, ScanProfile Profile)> pending = [];
    private readonly List<string> warnings = [];

    internal async Task<ScanProfile?> CheckAsync(byte[] content, string name, IQueryable<Candidate> visible, CancellationToken ct)
    {
        if (ScanFileKinds.Detect(content) is null || elapsed.Elapsed >= budget)
            return null;
        elapsed.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = budget - elapsed.Elapsed;
        timeout.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        ScanProfile profile;
        try
        {
            profile = ScanProfile.From(await reader.ReadAsync(content, timeout.Token));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            logger.LogWarning("Duplicate OCR unavailable ({Reason})", ex.GetType().Name);
            return null;
        }
        if (profile.Counts.Count < 20 && (profile.Codes.Length == 0 || profile.TaxIds.Length == 0))
            return null;
        var request = context.HttpContext?.Request;
        var confirmed = request?.HasFormContentType == true && (await request.ReadFormAsync(ct))["confirmSimilar"] == "true";
        if (confirmed)
            return profile;

        var previous = pending.FirstOrDefault(p => profile.Match(p.Profile) != null);
        pending.Add((name, profile));
        if (previous.Profile != null)
        {
            warnings.Add($"“{name}” và “{previous.Name}” trong cùng lượt tải. {profile.Match(previous.Profile)}.");
            return profile;
        }
        foreach (var candidate in await visible.ToListAsync(ct))
        {
            try
            {
                if (elapsed.Elapsed >= budget)
                    break;
                var bytes = await files.ReadAsync(candidate.Key + ".similar", ct);
                if (bytes is null)
                    continue;
                var other = JsonSerializer.Deserialize<ScanProfile>(protector.Unprotect(bytes));
                if (other != null && profile.Match(other) is string reason)
                {
                    warnings.Add($"“{name}” và “{candidate.Name}”. {reason}.");
                    break;
                }
            }
            catch (Exception ex)
                when (ex
                        is IOException
                            or System.Security.Cryptography.CryptographicException
                            or JsonException
                            or UnauthorizedAccessException
                )
            {
                logger.LogWarning("Cannot read scan index ({Reason})", ex.GetType().Name);
            }
        }
        return profile;
    }

    internal void RequireConfirmation()
    {
        if (warnings.Count != 0)
            throw new InternalAppException(
                409,
                "Phát hiện tài liệu tương tự\n" + string.Join("\n", warnings) + "\nKiểm tra chữ ký, con dấu và phiên bản trước khi lưu.",
                "scan_similar"
            );
    }

    internal async Task IndexAsync(string key, ScanProfile? profile)
    {
        if (profile == null)
            return;
        try
        {
            await files.SaveAsync(
                key + ".similar",
                protector.Protect(JsonSerializer.SerializeToUtf8Bytes(profile)),
                CancellationToken.None
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            logger.LogWarning("Cannot write scan index ({Reason})", ex.GetType().Name);
        }
    }
}
