using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using Microsoft.Extensions.Caching.Memory;

namespace ContractManagement.API.Internal;

/// <summary>
/// The template editor opens the Word file in an OnlyOffice Document Server (docker-compose.onlyoffice.yml).
/// The server fetches the file from here by an unguessable key; the edited file comes back through the editor's
/// downloadAs link, which only the Document Server's own address may supply.
/// </summary>
public static class OnlyOfficeEndpoints
{
    public sealed record SessionInput(string FileName, string Base64);
    public sealed record DownloadInput(string Url);
    private const int MaxBytes = 20 * 1024 * 1024;

    public static void Register(IServiceCollection services) =>
        services.AddHttpClient("OnlyOffice", h => h.Timeout = TimeSpan.FromSeconds(60));

    /// <param name="api">Anonymous group the Document Server calls.</param>
    /// <param name="editors">Group already limited to who writes templates or contract drafts.</param>
    public static void Map(RouteGroupBuilder api, RouteGroupBuilder editors, IConfiguration configuration)
    {
        var section = configuration.GetSection("OnlyOffice");
        string Setting(string name) => section[name]?.TrimEnd('/') is { Length: > 0 } value ? value
            : throw new InternalAppException(503, "Chưa cấu hình OnlyOffice (OnlyOffice:" + name + ").");

        // shortcut: files live in this process's memory, so one backend instance only; move to shared storage when scaled out.
        api.MapGet("/onlyoffice/files/{key}", (string key, IMemoryCache cache) =>
            cache.TryGetValue("onlyoffice:" + key, out byte[]? bytes) && bytes is not null
                ? Results.File(bytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.document")
                : Results.NotFound());
        // Edits are read back with downloadAs, so the save callback only has to acknowledge.
        api.MapPost("/onlyoffice/callback/{key}", (string key) => Results.Ok(new { error = 0 }));

        editors.MapPost("/session", (SessionInput input, HttpContext c, IMemoryCache cache) =>
        {
            var (publicUrl, backendUrl, secret) = (Setting("PublicUrl"), Setting("BackendUrl"), Setting("JwtSecret"));
            byte[] bytes;
            try { bytes = Convert.FromBase64String(input.Base64 ?? ""); } catch (FormatException) { throw new ArgumentException("File Word không hợp lệ."); }
            if (bytes.Length is 0 or > MaxBytes) throw new ArgumentException("File Word trống hoặc quá 20 MB.");
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            cache.Set("onlyoffice:" + key, bytes, TimeSpan.FromHours(8));
            var user = (InternalUser)c.Items[InternalHost.UserKey]!;
            var title = Path.GetFileNameWithoutExtension(input.FileName ?? "") is { Length: > 0 } name ? name + ".docx" : "mau-van-ban.docx";
            var config = new
            {
                document = new { fileType = "docx", key, title, url = $"{backendUrl}/api/internal/onlyoffice/files/{key}",
                    permissions = new { edit = true, download = true, print = true, review = true, comment = true } },
                documentType = "word",
                editorConfig = new
                {
                    mode = "edit", lang = "vi", region = "vi-VN",
                    callbackUrl = $"{backendUrl}/api/internal/onlyoffice/callback/{key}",
                    user = new { id = user.Id.ToString(), name = user.Name },
                    customization = new { compactHeader = true, hideRightMenu = false, uiTheme = "theme-light" },
                },
            };
            return Results.Ok(new { documentServerUrl = publicUrl, config, token = Sign(config, secret) });
        });

        editors.MapPost("/download", async (DownloadInput input, IHttpClientFactory http, CancellationToken ct) =>
        {
            var publicUrl = Setting("PublicUrl");
            // Only the Document Server's own links: anything else would let a caller make this server fetch arbitrary URLs.
            if (!Uri.TryCreate(input.Url, UriKind.Absolute, out var url) || !url.AbsoluteUri.StartsWith(publicUrl + "/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Liên kết tải file không hợp lệ.");
            using var response = await http.CreateClient("OnlyOffice").GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new InternalAppException(502, "Không lấy được file từ OnlyOffice.");
            if (response.Content.Headers.ContentLength > MaxBytes) throw new ArgumentException("File Word quá 20 MB.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = await stream.ReadAsync(chunk, ct)) > 0;)
            {
                if (buffer.Length + read > MaxBytes) throw new ArgumentException("File Word quá 20 MB.");
                buffer.Write(chunk, 0, read);
            }
            return Results.Ok(new { base64 = Convert.ToBase64String(buffer.ToArray()) });
        });
    }

    /// <summary>HS256 JWT the Document Server requires for its editor config.</summary>
    public static string Sign(object payload, string secret)
    {
        var head = Base64Url.EncodeToString("""{"alg":"HS256","typ":"JWT"}"""u8);
        var body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web));
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(head + "." + body));
        return head + "." + body + "." + Base64Url.EncodeToString(signature);
    }
}
