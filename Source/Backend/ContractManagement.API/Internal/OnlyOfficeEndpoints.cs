using System.Security.Cryptography;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.Extensions.Caching.Memory;

namespace ContractManagement.API.Internal;

/// <summary>
/// The template editor opens the Word file in an OnlyOffice Document Server (docker-compose.onlyoffice.yml).
/// The server fetches the file from here by an unguessable key; the edited file comes back through the editor's
/// downloadAs link, which only the Document Server's own address may supply.
/// </summary>
public static class OnlyOfficeEndpoints
{
    public sealed record SessionInput(string FileName, string Base64, bool Spreadsheet = false, bool ReadOnly = false);

    public sealed record DownloadInput(string Url);

    private const int MaxBytes = 20 * 1024 * 1024;

    public static void Register(IServiceCollection services) =>
        services.AddHttpClient(OnlyOfficeConverter.Client, h => h.Timeout = TimeSpan.FromSeconds(90));

    /// <param name="api">Anonymous group the Document Server calls.</param>
    /// <param name="editors">Group already limited to who writes templates or contract drafts.</param>
    /// <param name="configuration">OnlyOffice connection and signing settings.</param>
    /// <param name="environment">Enables local defaults only in development.</param>
    public static void Map(RouteGroupBuilder api, RouteGroupBuilder editors, IConfiguration configuration, IHostEnvironment environment)
    {
        // shortcut: files live in this process's memory, so one backend instance only; move to shared storage when scaled out.
        api.MapGet("/onlyoffice/files/{key}", (string key, IMemoryCache cache) =>
            cache.Get(OnlyOfficeConverter.CachePrefix + key) switch
            {
                CachedFile file => Results.File(file.Bytes, file.ContentType, file.FileName),
                // Word files being converted to PDF (OnlyOfficeConverter) are stored as plain bytes.
                byte[] bytes => Results.File(bytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
                _ => Results.NotFound(),
            }
        );
        // Edits are read back with downloadAs, so the save callback only has to acknowledge.
        api.MapPost("/onlyoffice/callback/{key}", (string key) => Results.Ok(new { error = 0 }));

        editors
            .MapPost("/session", (SessionInput input, HttpContext c, IMemoryCache cache) =>
            {
                var (publicUrl, backendUrl, secret) = (
                    Setting(configuration, environment, "PublicUrl"),
                    Setting(configuration, environment, "BackendUrl"),
                    Setting(configuration, environment, "JwtSecret")
                );
                var user = c.Items.TryGetValue(InternalHost.UserKey, out var value) ? value as InternalUser : null;
                return CreateSession(input, c, cache, publicUrl, backendUrl, secret, user, input.ReadOnly);
            })
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));

        editors.MapPost("/download", async (DownloadInput input, IHttpClientFactory http, CancellationToken ct) =>
        {
            var publicUrl = Setting(configuration, environment, "PublicUrl");
            // Only the Document Server's own links: anything else would let a caller make this server fetch arbitrary URLs.
            if (
                !Uri.TryCreate(input.Url, UriKind.Absolute, out var url)
                || !url.AbsoluteUri.StartsWith(publicUrl + "/", StringComparison.OrdinalIgnoreCase)
            )
                throw new ArgumentException("Liên kết tải file không hợp lệ.");
            using var response = await http.CreateClient(OnlyOfficeConverter.Client)
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw new InternalAppException(502, "Không lấy được file từ OnlyOffice.");
            if (response.Content.Headers.ContentLength > MaxBytes)
                throw new ArgumentException("File quá 20 MB.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = await stream.ReadAsync(chunk, ct)) > 0; )
            {
                if (buffer.Length + read > MaxBytes)
                    throw new ArgumentException("File quá 20 MB.");
                buffer.Write(chunk, 0, read);
            }
            return Results.Ok(new { base64 = Convert.ToBase64String(buffer.ToArray()) });
        });
    }

    public static string Sign(object payload, string secret) => OnlyOfficeConverter.Sign(payload, secret);

    public static void MapCustomer(RouteGroupBuilder customerApi, IConfiguration configuration, IHostEnvironment environment) =>
        customerApi.MapPost("/onlyoffice/session", (SessionInput input, HttpContext c, IMemoryCache cache) =>
        {
            if (!input.ReadOnly)
                throw new ArgumentException("Khách hàng chỉ được xem tài liệu ở chế độ chỉ đọc.");
            return CreateSession(
                input,
                c,
                cache,
                Setting(configuration, environment, "PublicUrl"),
                Setting(configuration, environment, "BackendUrl"),
                Setting(configuration, environment, "JwtSecret"),
                null,
                true
            );
        });

    private static string Setting(IConfiguration configuration, IHostEnvironment environment, string name)
    {
        if (configuration[$"OnlyOffice:{name}"]?.TrimEnd('/') is { Length: > 0 } value)
            return value;
        if (environment.IsDevelopment())
            return name switch
            {
                "PublicUrl" => "http://localhost:8080",
                "BackendUrl" => "http://host.docker.internal:5005",
                "JwtSecret" => "contrack-local-onlyoffice-dev-secret-change-for-deployment",
                _ => throw new ArgumentOutOfRangeException(nameof(name)),
            };
        throw new InternalAppException(503, "Chưa cấu hình OnlyOffice (OnlyOffice:" + name + ").");
    }

    private static IResult CreateSession(
        SessionInput input,
        HttpContext c,
        IMemoryCache cache,
        string publicUrl,
        string backendUrl,
        string secret,
        InternalUser? user,
        bool readOnly
    )
    {
        var expectedExtension = input.Spreadsheet ? ".xlsx" : ".docx";
        if (!Path.GetExtension(input.FileName).Equals(expectedExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Định dạng tên file không khớp với tài liệu {expectedExtension}.");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(input.Base64 ?? "");
        }
        catch (FormatException)
        {
            throw new ArgumentException("File không hợp lệ.");
        }
        if (bytes.Length is 0 or > MaxBytes)
            throw new ArgumentException("File trống hoặc quá 20 MB.");
        var extension = expectedExtension;
        var contentType = input.Spreadsheet
            ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        var title = Path.GetFileNameWithoutExtension(input.FileName ?? "") is { Length: > 0 } name
            ? name + extension
            : "mau-van-ban" + extension;
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        cache.Set(OnlyOfficeConverter.CachePrefix + key, new CachedFile(bytes, title, contentType), TimeSpan.FromHours(8));
        var edit = !readOnly;
        var config = new
        {
            document = new
            {
                fileType = input.Spreadsheet ? "xlsx" : "docx",
                key,
                title,
                url = $"{backendUrl}/api/internal/onlyoffice/files/{key}",
                permissions = new
                {
                    edit,
                    download = true,
                    print = true,
                    review = !input.Spreadsheet && edit,
                    comment = edit,
                },
            },
            documentType = input.Spreadsheet ? "cell" : "word",
            editorConfig = new
            {
                mode = edit ? "edit" : "view",
                lang = "vi",
                region = "vi-VN",
                callbackUrl = $"{backendUrl}/api/internal/onlyoffice/callback/{key}",
                user = new { id = user?.Id.ToString() ?? "customer", name = user?.Name ?? "Khách hàng" },
                customization = new
                {
                    compactHeader = true,
                    compactToolbar = readOnly,
                    hideRightMenu = readOnly,
                    uiTheme = "theme-light",
                },
            },
        };
        return Results.Ok(
            new
            {
                documentServerUrl = publicUrl,
                config,
                token = Sign(config, secret),
            }
        );
    }

    private sealed record CachedFile(byte[] Bytes, string FileName, string ContentType);
}
