using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using Microsoft.Extensions.Caching.Memory;

namespace ContractManagement.Infrastructure.Persistence.Master;

/// <summary>
/// Word conversions (.doc → .docx, .docx → PDF) by the same OnlyOffice Document Server the editor uses, so a print looks like
/// what was written. The server fetches the source from /api/internal/onlyoffice/files/{key} and answers with a link to the result.
/// </summary>
public sealed class OnlyOfficeConverter(IConfiguration configuration, IMemoryCache cache, IHttpClientFactory http)
{
    public const string Client = "OnlyOffice",
        CachePrefix = "onlyoffice:";
    private const int MaxBytes = 25_000_000;
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(60);
    internal TimeSpan PollEvery { get; init; } = TimeSpan.FromMilliseconds(300);

    private sealed record Answer(int? Error, bool EndConvert, string? FileUrl);

    /// <summary>The address the backend reaches the Document Server at; browsers may use another one (PublicUrl).</summary>
    public static string ServerUrl(IConfiguration configuration) =>
        Setting(configuration, "InternalUrl", required: false) ?? Setting(configuration, "PublicUrl")!;

    /// <param name="from">doc or docx</param>
    /// <param name="to">docx or pdf</param>
    public async Task<byte[]> Convert(byte[] bytes, string from, string to, CancellationToken ct)
    {
        var (server, backend, secret) = (
            ServerUrl(configuration),
            Setting(configuration, "BackendUrl")!,
            Setting(configuration, "JwtSecret")!
        );
        var key = System.Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        cache.Set(CachePrefix + key, bytes, TimeSpan.FromMinutes(10));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Limit);
        try
        {
            var client = http.CreateClient(Client);
            var request = new Dictionary<string, object>
            {
                ["async"] = true,
                ["filetype"] = from,
                ["outputtype"] = to,
                ["key"] = key,
                ["title"] = "document." + from,
                ["url"] = $"{backend}/api/internal/onlyoffice/files/{key}",
            };
            request["token"] = Sign(request, secret);
            while (true)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, server + "/ConvertService.ashx")
                {
                    Content = JsonContent.Create(request),
                };
                message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var response = await client.SendAsync(message, timeout.Token);
                if (!response.IsSuccessStatusCode)
                    throw new InternalAppException(503, $"OnlyOffice không chuyển đổi được Word (HTTP {(int)response.StatusCode}).");
                var answer = await response.Content.ReadFromJsonAsync<Answer>(timeout.Token);
                if (answer?.Error is { } error and not 0)
                    throw Failure(error);
                // Not finished: asking again with the same key returns the same conversion.
                if (answer is not { EndConvert: true })
                {
                    await Task.Delay(PollEvery, timeout.Token);
                    continue;
                }
                return await Download(client, server, answer.FileUrl, to, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InternalAppException(503, $"OnlyOffice chuyển đổi Word quá {Limit.TotalSeconds:0} giây. Thử lại sau.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new InternalAppException(503, "Máy chủ OnlyOffice chưa chạy, chưa chuyển đổi được Word hoặc tạo được bản in.");
        }
        catch (JsonException)
        {
            throw new InternalAppException(503, "OnlyOffice trả lời không hợp lệ khi chuyển đổi Word.");
        }
        finally
        {
            cache.Remove(CachePrefix + key);
        }
    }

    private static async Task<byte[]> Download(HttpClient client, string server, string? link, string to, CancellationToken ct)
    {
        // Only the Document Server's own links are followed.
        if (
            !Uri.TryCreate(link, UriKind.Absolute, out var url)
            || !url.AbsoluteUri.StartsWith(server + "/", StringComparison.OrdinalIgnoreCase)
        )
            throw new InternalAppException(503, "OnlyOffice trả về liên kết tải file không hợp lệ.");
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new InternalAppException(503, "Không lấy được file đã chuyển đổi từ OnlyOffice.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        for (int read; (read = await stream.ReadAsync(chunk, ct)) > 0; )
        {
            if (buffer.Length + read > MaxBytes)
                throw new ArgumentException("File sau chuyển đổi quá 25 MB.");
            buffer.Write(chunk, 0, read);
        }
        var result = buffer.ToArray();
        if (result.Length == 0 || to == "pdf" && !result.AsSpan().StartsWith("%PDF-"u8))
            throw new ArgumentException("File sau chuyển đổi không hợp lệ.");
        return result;
    }

    /// <summary>The Document Server's error codes: the file's own fault is a 400, a setup problem a 503.</summary>
    private static Exception Failure(int error) =>
        error switch
        {
            -3 => new ArgumentException("Không chuyển đổi được Word. File có thể bị lỗi."),
            -5 => new ArgumentException("Không chuyển đổi được Word: file đặt mật khẩu."),
            -2 => new InternalAppException(503, "OnlyOffice chuyển đổi Word quá lâu. Thử lại sau."),
            -4 => new InternalAppException(503, "OnlyOffice không tải được file từ backend. Kiểm tra OnlyOffice:BackendUrl."),
            -8 => new InternalAppException(503, "OnlyOffice từ chối yêu cầu. Kiểm tra OnlyOffice:JwtSecret."),
            _ => new InternalAppException(503, $"OnlyOffice không chuyển đổi được Word (mã {error})."),
        };

    private static string? Setting(IConfiguration configuration, string name, bool required = true) =>
        configuration["OnlyOffice:" + name]?.TrimEnd('/') is { Length: > 0 } value ? value
        : required ? throw new InternalAppException(503, $"Chưa cấu hình OnlyOffice (OnlyOffice:{name}).")
        : null;

    /// <summary>HS256 JWT the Document Server requires for editor configs and conversions.</summary>
    public static string Sign(object payload, string secret)
    {
        var head = Base64Url.EncodeToString("""{"alg":"HS256","typ":"JWT"}"""u8);
        var body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web));
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(head + "." + body));
        return head + "." + body + "." + Base64Url.EncodeToString(signature);
    }
}
