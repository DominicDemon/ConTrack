using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;

namespace ContractManagement.API.Internal;

// One trusted office per backend. Never accept a network address or executable from a browser.
internal static class NetworkScanners
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> Jobs = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Busy = new();
    private static readonly HttpClient Client = new(
        new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(90),
        MaxResponseContentBufferSize = 524288,
    };

    private static bool PrivateV4(IPAddress ip) =>
        ip.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _];

    // DNS-SD legacy unicast query for _uscan._tcp.local. Only use the responder's
    // own private address. Do not follow records pointing to third-party hosts.
    private static async Task Discover(HashSet<IPAddress> addresses, CancellationToken ct)
    {
        // Bind explicitly: on Windows the default multicast route can point at a virtual adapter.
        var interfaces = NetworkInterface
            .GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(PrivateV4)
            .Distinct()
            .Take(8);
        foreach (var group in await Task.WhenAll(interfaces.Select(ip => Query(ip, ct))))
            addresses.UnionWith(group);
    }

    private static async Task<HashSet<IPAddress>> Query(IPAddress local, CancellationToken ct)
    {
        var addresses = new HashSet<IPAddress>();
        var query = Convert.FromHexString("000000000001000000000000065F757363616E045F746370056C6F63616C00000C0001");
        System.Security.Cryptography.RandomNumberGenerator.Fill(query.AsSpan(0, 2));
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(1300);
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            await udp.SendAsync(query, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), timer.Token);
            while (addresses.Count < 12)
            {
                var reply = await udp.ReceiveAsync(timer.Token);
                var from = reply.RemoteEndPoint;
                if (
                    from.Port == 5353
                    && PrivateV4(from.Address)
                    && reply.Buffer.Length >= 12
                    && reply.Buffer[0] == query[0]
                    && reply.Buffer[1] == query[1]
                    && (reply.Buffer[2] & 128) != 0
                    && reply.Buffer.AsSpan().IndexOf(query.AsSpan(12, 19)) >= 0
                )
                    addresses.Add(from.Address);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (SocketException)
        { /* Static entries still work on networks without multicast. */
        }
        return addresses;
    }

    internal static async Task<IResult> Handle(ScannerRequest request, HttpContext context, IConfiguration config, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var options = config.GetSection("NetworkScanners");
        if (!options.GetValue<bool>("Enabled"))
            return Results.NotFound();
        var owner = request.Action is "scan" or "stop" ? context.Session.Id : "";
        if (request.Action == "stop")
        {
            if (Jobs.TryGetValue(owner, out var job))
                try
                {
                    await job.CancelAsync();
                }
                catch (ObjectDisposedException) { }
            return Results.Ok(new { stopped = true });
        }
        if (request.Action is not ("list" or "check" or "scan"))
            return Results.BadRequest();
        if (
            request.Action != "list"
            && (
                request.Source is not ("adf" or "duplex" or "glass")
                || request.Color is not ("gray" or "mono" or "color")
                || request.Dpi is not ("200" or "300" or "600")
            )
        )
            return Results.BadRequest();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.Action == "scan" ? 840 : 20));
        var scan = request.Action == "scan";
        if (scan && (string.IsNullOrWhiteSpace(request.Id) || request.Id.Length > 512))
            return Results.BadRequest();
        if (scan && !Jobs.TryAdd(owner, timeout))
            throw new InternalAppException(409, "Phiên này đang quét tài liệu.");
        if (scan && !Busy.TryAdd(request.Id!, 0))
        {
            Jobs.TryRemove(owner, out _);
            throw new InternalAppException(409, "Máy quét đang được người khác sử dụng. Hãy thử lại sau.");
        }
        async Task Emit(object message)
        {
            var response = context.Response;
            if (!response.HasStarted)
                response.ContentType = "application/x-ndjson; charset=utf-8";
            await JsonSerializer.SerializeAsync(response.Body, message, cancellationToken: ct);
            await response.WriteAsync("\n", ct);
            await response.Body.FlushAsync(ct);
        }
        try
        {
            var result = await Dispatch(request, options, Emit, timeout.Token);
            if (!scan)
                return Results.Ok(result);
            await Emit(result);
            return Results.Empty;
        }
        catch (OperationCanceledException) when (scan && !ct.IsCancellationRequested)
        {
            await Emit(new { done = true, warning = "Đã dừng quét. Kiểm tra các trang vừa nhận." });
            return Results.Empty;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InternalAppException(
                504,
                "Máy quét không phản hồi kịp. Kiểm tra nguồn, kết nối mạng và trạng thái máy trên máy chủ."
            );
        }
        catch (Exception e)
            when (e
                    is HttpRequestException
                        or System.Xml.XmlException
                        or IOException
                        or InvalidDataException
                        or JsonException
                        or OperationCanceledException
                        or System.ComponentModel.Win32Exception
            )
        {
            if (context.Response.HasStarted && !ct.IsCancellationRequested)
            {
                await Emit(new { error = "Lượt quét bị gián đoạn. Kiểm tra các trang vừa nhận." });
                return Results.Empty;
            }
            throw new InternalAppException(503, "Không nhận được phản hồi hợp lệ từ máy quét. Kiểm tra kết nối và tìm lại máy.");
        }
        finally
        {
            if (scan)
            {
                Busy.TryRemove(request.Id!, out _);
                Jobs.TryRemove(owner, out _);
            }
        }
    }

    private static async Task<object> Dispatch(
        ScannerRequest request,
        IConfigurationSection config,
        Func<object, Task> emit,
        CancellationToken ct
    )
    {
        var devices = new List<NetworkDevice>();
        var addresses = new HashSet<IPAddress>();
        foreach (var entry in config.GetSection("Addresses").GetChildren())
            if (IPAddress.TryParse(entry.Value, out var ip) && PrivateV4(ip))
                addresses.Add(ip);
        if (request.Action != "list" && request.Id?.StartsWith("server:", StringComparison.Ordinal) == true)
            addresses.Clear();
        else if (config.GetValue<bool>("Discover"))
            await Discover(addresses, ct);
        var found = await Task.WhenAll(
            addresses
                .Take(12)
                .Select(async ip =>
                {
                    using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    probe.CancelAfter(3500);
                    var scanner = new EsclScanner(Client, new Uri($"http://{ip}/eSCL/"));
                    try
                    {
                        return (scanner, device: await scanner.Describe(probe.Token));
                    }
                    catch (Exception e)
                        when (e is HttpRequestException or OperationCanceledException or System.Xml.XmlException or InvalidDataException)
                    {
                        return (scanner, device: (NetworkDevice?)null);
                    }
                })
        );
        foreach (var (scanner, device) in found)
        {
            if (device == null || devices.Any(d => d.Id == device.Id))
                continue;
            devices.Add(device);
            if (request.Action != "list" && device.Id == request.Id)
                return await scanner.Run(request, ct, emit);
        }

        // Windows exposes paired WSD scanners through its built-in WIA class driver.
        var bridge = config["WindowsBridge"];
        if (string.IsNullOrWhiteSpace(bridge) && config.GetValue<bool>("UseWindowsBridge"))
            bridge = Path.GetFullPath(
                "../../SystemAdmin/tools/ScanBridge/bin/Release/net10.0-windows/ScanBridge.exe",
                Directory.GetCurrentDirectory()
            );
        if (
            OperatingSystem.IsWindows()
            && config.GetValue("UseWindowsBridge", true)
            && !string.IsNullOrWhiteSpace(bridge)
            && File.Exists(bridge)
        )
        {
            JsonElement list;
            using var listTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            listTimeout.CancelAfter(TimeSpan.FromSeconds(6));
            try
            {
                list = await Invoke(bridge, ["list"], listTimeout.Token);
            }
            catch (Exception ex)
                when (devices.Count > 0
                    && request.Action == "list"
                    && ex is IOException or JsonException or System.ComponentModel.Win32Exception or OperationCanceledException
                )
            {
                return new { devices };
            }
            if (list.TryGetProperty("devices", out var items))
                foreach (var item in items.EnumerateArray())
                {
                    var id = item.GetProperty("id").GetString()!;
                    var label = item.GetProperty("name").GetString();
                    var kind = item.TryGetProperty("wsd", out var wsd) && wsd.GetBoolean() ? "WSD" : "WIA";
                    devices.Add(new("server:" + id, $"{label} · {kind}"));
                    if (request.Action != "list" && request.Id == "server:" + id)
                        return await Invoke(
                            bridge,
                            [
                                request.Action,
                                id,
                                request.Source!,
                                request.Dpi!,
                                request.Color!,
                                request.Source == "duplex" ? "100"
                                : request.Source == "adf" ? "50"
                                : "1",
                            ],
                            ct,
                            request.Action == "scan" ? emit : null
                        );
                }
        }
        if (request.Action != "list")
            throw new InternalAppException(404, "Không tìm thấy thiết bị. Hãy tìm lại máy quét.");
        return new { devices };
    }

    private static async Task<JsonElement> Invoke(string path, string[] args, CancellationToken ct, Func<object, Task>? emit = null)
    {
        var info = new ProcessStartInfo(Path.GetFullPath(path))
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException();
        try
        {
            if (emit != null)
            {
                while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
                {
                    var item = JsonSerializer.Deserialize<JsonElement>(line);
                    if (!item.TryGetProperty("page", out _))
                        return item;
                    await emit(item);
                }
                throw new IOException("ScanBridge ended without a completion message.");
            }
            var json = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.StandardInput.Close(); // ScanBridge treats EOF as a stop request.
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try
                {
                    await process.WaitForExitAsync(grace.Token);
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited)
                        process.Kill(true);
                }
            }
        }
    }
}
