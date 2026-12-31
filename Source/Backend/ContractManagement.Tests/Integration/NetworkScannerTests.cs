using System.Net;
using System.Text.Json;
using ContractManagement.API.Internal;
using ContractManagement.Application.Features.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SkiaSharp;

namespace ContractManagement.Tests.Integration;

public sealed class NetworkScannerTests
{
    private static readonly Uri Root = new("http://scanner.test/eSCL/");
    private static readonly ScannerRequest Request = new("scan", "escl:example", "duplex", "300", "color");

    private sealed class Printer(int sides) : HttpMessageHandler
    {
        public int Starts,
            Reads,
            Deletes;
        public bool Empty,
            Redirect;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("scanner.test", request.RequestUri!.Host);
            string path = request.RequestUri.AbsolutePath;
            if (path.EndsWith("ScannerCapabilities"))
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """
                        <ScannerCapabilities><UUID>example</UUID><MakeAndModel>QA</MakeAndModel>
                        <AdfDuplexInputCaps><DocumentFormat>image/jpeg</DocumentFormat><ColorMode>RGB24</ColorMode>
                        <XResolution>300</XResolution><YResolution>300</YResolution></AdfDuplexInputCaps></ScannerCapabilities>
                        """
                    ),
                };
            if (path.EndsWith("ScannerStatus"))
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        $"<ScannerStatus><AdfState>{(Empty ? "ScannerAdfEmpty" : "ScannerAdfLoaded")}</AdfState></ScannerStatus>"
                    ),
                };
            if (request.Method == HttpMethod.Post)
            {
                Starts++;
                Assert.Contains("<scan:Duplex>true", await request.Content!.ReadAsStringAsync(ct));
                return new(HttpStatusCode.Created)
                {
                    Headers =
                    {
                        Location = new Uri(Redirect ? "http://other.test/eSCL/ScanJobs/1" : "/eSCL/ScanJobs/1", UriKind.RelativeOrAbsolute),
                    },
                };
            }
            if (request.Method == HttpMethod.Delete)
            {
                Deletes++;
                return new(HttpStatusCode.OK);
            }
            Assert.EndsWith("/NextDocument", path);
            if (Reads++ >= sides)
                return new(HttpStatusCode.NotFound);
            using var image = new SKBitmap(240, 320);
            image.Erase(SKColors.White);
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg.ToArray()) };
        }
    }

    // Opt-in only. Exercises device discovery and status reads, never starts a scan.
    public sealed class OfficeScannerFactAttribute : FactAttribute
    {
        public OfficeScannerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CONTRACK_TEST_ESCL")))
                Skip = "Set CONTRACK_TEST_ESCL to run the read-only office device check.";
        }
    }

    [OfficeScannerFact]
    public async Task CheckOfficeScannerWhenConfigured()
    {
        var host = Environment.GetEnvironmentVariable("CONTRACK_TEST_ESCL")!;
        var settings = new Dictionary<string, string?>
        {
            ["NetworkScanners:Enabled"] = "true",
            ["NetworkScanners:Discover"] = "true",
            ["NetworkScanners:WindowsBridge"] = Environment.GetEnvironmentVariable("CONTRACK_TEST_BRIDGE"),
        };
        async Task<JsonElement> Call(ScannerRequest request)
        {
            var cfg = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var result = await NetworkScanners.Handle(request, new DefaultHttpContext(), cfg, timeout.Token);
            return JsonSerializer.SerializeToElement(
                ((IValueHttpResult)result).Value,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );
        }
        var list = await Call(Request with { Action = "list" });
        var target = list.GetProperty("devices").EnumerateArray().FirstOrDefault(d => d.GetProperty("name").GetString()!.Contains(host));
        if (target.ValueKind == JsonValueKind.Undefined)
        {
            settings["NetworkScanners:Addresses:0"] = host;
            list = await Call(Request with { Action = "list" });
            target = list.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("name").GetString()!.Contains(host));
        }
        var isWindows = target.GetProperty("id").GetString()!.StartsWith("server:", StringComparison.Ordinal);
        Console.WriteLine(
            isWindows ? "Found via Windows"
            : settings.Count == 3 ? "Found by mDNS"
            : "Found by configured IP"
        );
        var status = await Call(Request with { Action = "check", Id = target.GetProperty("id").GetString() });
        Assert.False(status.TryGetProperty("error", out var error), error.ToString());
        Assert.True(status.TryGetProperty("feederReady", out var ready));
        Console.WriteLine($"feederReady: {ready}");
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    [InlineData(100, true)]
    public async Task ReadsWholeBatchAndReleasesDevice(int count, bool warning)
    {
        using var handler = new Printer(count);
        using var client = new HttpClient(handler);
        int received = 0;
        var result = JsonSerializer.SerializeToElement(await new EsclScanner(client, Root).Run(Request, default, page =>
            {
                var data = JsonSerializer.SerializeToElement(page).GetProperty("page");
                Assert.True(data.GetProperty("blank").GetBoolean());
                Assert.NotEmpty(data.GetProperty("cleaned").GetBytesFromBase64());
                received++;
                return Task.CompletedTask;
            }));
        Assert.Equal(count, received);
        Assert.True(result.GetProperty("done").GetBoolean());
        Assert.Equal(warning, result.GetProperty("warning").ValueKind == JsonValueKind.String);
        Assert.Equal(1, handler.Deletes);
        Assert.Equal(1, handler.Starts);
    }

    [Fact]
    public async Task CheckAndInvalidSettingsNeverPullPaper()
    {
        using var handler = new Printer(0) { Empty = true };
        using var client = new HttpClient(handler);
        var scanner = new EsclScanner(client, Root);
        var result = await scanner.Run(Request with { Action = "check" }, default, _ => Task.CompletedTask);
        Assert.False(JsonSerializer.SerializeToElement(result).GetProperty("feederReady").GetBoolean());
        await Assert.ThrowsAsync<InternalAppException>(() => scanner.Run(Request, default, _ => Task.CompletedTask));
        await Assert.ThrowsAsync<InternalAppException>(() => scanner.Run(Request with { Dpi = "600" }, default, _ => Task.CompletedTask));
        Assert.Equal(0, handler.Starts);
    }

    [Fact]
    public async Task RejectsOffDeviceJobLocation()
    {
        using var handler = new Printer(0) { Redirect = true };
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => new EsclScanner(client, Root).Run(Request, default, _ => Task.CompletedTask));
        Assert.Equal(0, handler.Reads);
    }

    [Fact]
    public async Task CancellingAfterFirstSideClosesJob()
    {
        using var handler = new Printer(4);
        using var client = new HttpClient(handler);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EsclScanner(client, Root).Run(Request, cancel.Token, _ =>
            {
                cancel.Cancel();
                return Task.FromCanceled(cancel.Token);
            }));
        Assert.Equal(1, handler.Deletes);
        Assert.Equal(1, handler.Reads);
    }

    [Fact]
    public async Task DisabledByDefault()
    {
        var result = await NetworkScanners.Handle(Request, new DefaultHttpContext(), new ConfigurationBuilder().Build(), default);
        Assert.Equal(404, ((IStatusCodeHttpResult)result).StatusCode);
    }
}
