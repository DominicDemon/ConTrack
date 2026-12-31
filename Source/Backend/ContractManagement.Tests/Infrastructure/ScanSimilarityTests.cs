using ContractManagement.Application.Features.Internal;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal.Scans;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace ContractManagement.Tests.Infrastructure;

public sealed class ScanSimilarityTests
{
    private static readonly string Body = string.Join(" ", Enumerable.Range(1, 50).Select(i => $"điều{i}"));

    private static ScanProfile Profile(string body, string code = "", string tax = "") =>
        ScanProfile.From(new([new(ScanKeywordType.ContractCode, code, 1), new(ScanKeywordType.TaxCode, tax, 1)], 1, 1, body));

    [Fact]
    public void SameContractAndTaxTriggerWarningEvenOnShortPage() =>
        Assert.NotNull(Profile("", "hd1", "123").Match(Profile("", "HD1", "123")));

    [Fact]
    public void SharedTemplateWithDifferentTaxIdsDoesNotTriggerWarning() =>
        Assert.Null(Profile(Body, "HD1", "123").Match(Profile(Body, "HD1", "999")));

    [Fact]
    public void DifferentContractNumbersAreDistinct() => Assert.Null(Profile(Body, "1").Match(Profile(Body, "2")));

    [Fact]
    public void ShortBoilerplateDoesNotTriggerWarning() => Assert.Null(Profile("Cộng hòa xã hội").Match(Profile("Cộng hòa xã hội")));

    [Fact]
    public void ExtraSignatureDoesNotPreventSimilarityWarning() =>
        Assert.NotNull(Profile(Body).Match(Profile(Body.ToUpperInvariant() + " ký tên")));

    [Fact]
    public void UnrelatedTextIsDistinct() => Assert.Null(Profile(Body).Match(Profile(Body.Replace("điều", "khác"))));

    private sealed class Reader : IScanKeywordReader
    {
        public Task<ScanKeywordResult> ReadAsync(byte[] file, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ScanKeywordResult([], 1, 1, Body));
    }

    private sealed class Store : IFileStore
    {
        public readonly Dictionary<string, byte[]> Data = [];

        public Task SaveAsync(string storageKey, byte[] content, CancellationToken cancellationToken = default)
        {
            Data[storageKey] = content;
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(Data.GetValueOrDefault(storageKey));

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Data.Remove(storageKey);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RenamedFileBlockedOnlyInVisibleScopeAndSimilarityCanBeConfirmed()
    {
        await using var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        var hash = ScanDuplicates.Hash("original"u8.ToArray());
        db.FileStorages.Add(
            new FileStorage
            {
                FileStorageStoragekey = "scanned-contracts/1",
                FileStorageFilename = "old.pdf",
                FileStorageSha256 = hash,
                FileStorageUploadedbyemployeeid = 1,
                FileStorageObjecttype = "scan",
                FileStorageFiletype = "pdf",
                FileStorageContenttype = "application/pdf",
                FileStorageFilepath = "old.pdf",
            }
        );
        await db.SaveChangesAsync();
        await ScanDuplicates.EnsureNewAsync(db, "new.pdf", hash, 2, false, null, default);
        var blocked = await Assert.ThrowsAsync<InternalAppException>(() =>
            ScanDuplicates.EnsureNewAsync(db, "new.pdf", hash, 1, false, null, default)
        );
        Assert.Equal(409, blocked.Status);
        var store = new Store();
        var keys = new EphemeralDataProtectionProvider();
        var ctx = new DefaultHttpContext();
        ScanSimilarity Service() =>
            new(new Reader(), store, keys, new HttpContextAccessor { HttpContext = ctx }, NullLogger<ScanSimilarity>.Instance);
        var candidates = db.FileStorages.Select(f => new ScanSimilarity.Candidate(f.FileStorageStoragekey, f.FileStorageFilename));
        var first = Service();
        await first.IndexAsync("scanned-contracts/1", Profile(Body));
        await first.CheckAsync("%PDF-another"u8.ToArray(), "new.pdf", candidates, default);
        Assert.Equal("scan_similar", Assert.Throws<InternalAppException>(first.RequireConfirmation).Code);
        ctx.Request.ContentType = "application/x-www-form-urlencoded";
        ctx.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["confirmSimilar"] = "true" });
        var second = Service();
        await second.CheckAsync("%PDF-another"u8.ToArray(), "new.pdf", candidates, default);
        second.RequireConfirmation();
    }
}
