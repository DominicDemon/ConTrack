using System.Net;
using System.Text;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace ContractManagement.Tests.Infrastructure;

public sealed class OnlyOfficeConverterTests
{
    private static readonly byte[] Source = "word"u8.ToArray();
    private readonly MemoryCache cache = new(new MemoryCacheOptions());

    [Fact]
    public async Task ConvertsWithASignedRequestAndDropsTheSourceAfterwards()
    {
        JsonElement sent = default;
        byte[]? served = null;
        string? path = null;
        var converter = Converter(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return File("%PDF-1.7 ok");
            path = request.RequestUri!.AbsoluteUri;
            Assert.Contains(request.Headers.Accept, a => a.MediaType == "application/json");
            sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement.Clone();
            served = cache.Get<byte[]>("onlyoffice:" + sent.GetProperty("key").GetString());
            return Json("""{"endConvert":true,"fileUrl":"http://office/cache/out.pdf","percent":100}""");
        });
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await converter.Convert(Source, "docx", "pdf", default)));
        Assert.Equal("http://office/ConvertService.ashx", path);
        Assert.Equal(Source, served);
        var key = sent.GetProperty("key").GetString()!;
        Assert.Equal(
            ("docx", "pdf", $"http://backend/api/internal/onlyoffice/files/{key}"),
            (sent.GetProperty("filetype").GetString(), sent.GetProperty("outputtype").GetString(), sent.GetProperty("url").GetString())
        );
        Assert.Equal(3, sent.GetProperty("token").GetString()!.Split('.').Length);
        Assert.False(cache.TryGetValue("onlyoffice:" + key, out _));
    }

    [Fact]
    public async Task AsksAgainUntilTheConversionIsDone()
    {
        var keys = new List<string?>();
        var converter = Converter(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return File("docx");
            keys.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement.GetProperty("key").GetString());
            return Json(
                keys.Count < 3 ? """{"endConvert":false,"percent":10}""" : """{"endConvert":true,"fileUrl":"http://office/out.docx"}"""
            );
        });
        Assert.Equal("docx"u8.ToArray(), await converter.Convert(Source, "doc", "docx", default));
        Assert.Equal(3, keys.Count);
        Assert.Single(keys.Distinct());
    }

    [Fact]
    public async Task ReportsFailuresClearly()
    {
        Task<byte[]> Run(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler, TimeSpan? limit = null) =>
            Converter(handler, limit).Convert(Source, "docx", "pdf", default);
        async Task Unavailable(string text, Func<Task> act)
        {
            var error = await Assert.ThrowsAsync<InternalAppException>(act);
            Assert.Equal(503, error.Status);
            Assert.Contains(text, error.Message);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => Run(_ => Task.FromResult(Json("""{"error":-3}"""))));
        await Unavailable("JwtSecret", () => Run(_ => Task.FromResult(Json("""{"error":-8}"""))));
        await Unavailable("BackendUrl", () => Run(_ => Task.FromResult(Json("""{"error":-4}"""))));
        await Unavailable("chưa chạy", () => Run(_ => throw new HttpRequestException("refused")));
        await Unavailable("quá", () => Run(_ => Task.FromResult(Json("""{"endConvert":false}""")), TimeSpan.FromMilliseconds(100)));
        await Unavailable("liên kết", () =>
            Run(r =>
                r.Method == HttpMethod.Get
                    ? throw new InvalidOperationException("followed a foreign link")
                    : Task.FromResult(Json("""{"endConvert":true,"fileUrl":"http://office.evil/out.pdf"}"""))
            )
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Run(r =>
                Task.FromResult(
                    r.Method == HttpMethod.Get ? File("<html>") : Json("""{"endConvert":true,"fileUrl":"http://office/out.pdf"}""")
                )
            )
        );
        Assert.Equal(0, cache.Count);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Converter(_ => Task.FromResult(Json("{}"))).Convert(Source, "docx", "pdf", cancelled.Token)
        );
    }

    private OnlyOfficeConverter Converter(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler, TimeSpan? limit = null) =>
        new(
            LiveOnlyOffice.Settings("http://browser", "http://backend", "secret", "http://office/"),
            cache,
            new Factory(new Handler(handler))
        )
        {
            PollEvery = TimeSpan.FromMilliseconds(5),
            Limit = limit ?? TimeSpan.FromSeconds(30),
        };

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage File(string body) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes(body)) };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return handle(request);
        }
    }

    internal sealed class Factory(HttpMessageHandler? handler = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => handler is null ? new HttpClient() : new HttpClient(handler, false);
    }
}

/// <summary>
/// The real Document Server (docker-compose.onlyoffice.yml) for tests that print: set ONLYOFFICE_JWT_SECRET to its secret.
/// A small server of this process stands in for the backend it fetches files from.
/// </summary>
internal static class LiveOnlyOffice
{
    public const string Url = "http://localhost:8080";
    private static string? Secret => Environment.GetEnvironmentVariable("ONLYOFFICE_JWT_SECRET");
    private static readonly MemoryCache Cache = new(new MemoryCacheOptions());
    private static readonly Lazy<string> Backend = new(() =>
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["AllowedHosts"] = "*"; // the API settings copied beside the tests allow localhost only
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapGet("/api/internal/onlyoffice/files/{key}", (string key) =>
            Cache.TryGetValue("onlyoffice:" + key, out byte[]? bytes) ? Results.File(bytes!) : Results.NotFound()
        );
        app.StartAsync().GetAwaiter().GetResult();
        return "http://host.docker.internal:" + new Uri(app.Urls.First()).Port;
    });

    /// <summary>Without the secret the converter still builds; only tests that convert then fail.</summary>
    public static OnlyOfficeConverter Converter() =>
        new(
            Secret is null ? new ConfigurationBuilder().Build() : Settings(Url, Backend.Value, Secret),
            Cache,
            new OnlyOfficeConverterTests.Factory()
        );

    public static IConfiguration Settings(string publicUrl, string backend, string secret, string? internalUrl = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["OnlyOffice:PublicUrl"] = publicUrl,
                    ["OnlyOffice:BackendUrl"] = backend,
                    ["OnlyOffice:JwtSecret"] = secret,
                    ["OnlyOffice:InternalUrl"] = internalUrl,
                }
            )
            .Build();

    public static bool Ready()
    {
        if (string.IsNullOrWhiteSpace(Secret))
            return false;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            return client.GetStringAsync(Url + "/healthcheck").GetAwaiter().GetResult().Trim() == "true";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }
}

internal sealed class OnlyOfficeFactAttribute : FactAttribute
{
    public OnlyOfficeFactAttribute()
    {
        if (!LiveOnlyOffice.Ready())
            Skip = "Needs the OnlyOffice container and ONLYOFFICE_JWT_SECRET.";
    }
}
