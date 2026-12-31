using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ContractManagement.Application.Features.Internal;
using SkiaSharp;

namespace ContractManagement.API.Internal;

internal sealed record ScanMode(string Source, string[] Dpis, string[] Colors);

internal sealed record NetworkDevice(string Id, string Name, ScanMode[]? Modes = null);

internal sealed record ScannerRequest(string Action, string? Id, string? Source, string? Dpi, string? Color);

internal sealed class EsclScanner(HttpClient client, Uri root)
{
    private static readonly Dictionary<string, string> Colors = new()
    {
        ["color"] = "RGB24",
        ["gray"] = "Grayscale8",
        ["mono"] = "BlackAndWhite1",
    };

    private static string? Value(XContainer xml, string key) =>
        xml.Descendants().FirstOrDefault(x => x.Name.LocalName == key)?.Value.Trim();

    private async Task<XDocument> Read(string path, CancellationToken ct)
    {
        using var response = await client.GetAsync(new Uri(root, path), HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(512 * 1024, ct);
        using var reader = XmlReader.Create(
            await response.Content.ReadAsStreamAsync(ct),
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 524288,
            }
        );
        return XDocument.Load(reader);
    }

    internal async Task<NetworkDevice> Describe(CancellationToken ct)
    {
        var xml = await Read("ScannerCapabilities", ct);
        var modes = new List<ScanMode>();
        foreach (
            var (key, source) in new[] { ("AdfSimplexInputCaps", "adf"), ("AdfDuplexInputCaps", "duplex"), ("PlatenInputCaps", "glass") }
        )
        {
            var caps = xml.Descendants().FirstOrDefault(x => x.Name.LocalName == key);
            if (caps is null)
                continue;
            string[] Values(string name) => caps.Descendants().Where(x => x.Name.LocalName == name).Select(x => x.Value.Trim()).ToArray();
            if (!Values("DocumentFormat").Concat(Values("DocumentFormatExt")).Contains("image/jpeg"))
                continue;
            var dpis = new[] { "200", "300", "600" }.Intersect(Values("XResolution")).Intersect(Values("YResolution")).ToArray();
            var colors = Colors.Where(c => Values("ColorMode").Contains(c.Value)).Select(c => c.Key).ToArray();
            if (dpis.Length > 0 && colors.Length > 0)
                modes.Add(new(source, dpis, colors));
        }
        if (modes.Count == 0)
            throw new InvalidDataException();
        var uuid = Value(xml, "UUID") ?? root.Authority;
        var name = Value(xml, "MakeAndModel") ?? "Máy quét";
        return new("escl:" + uuid, $"{name} · eSCL ({root.Authority})", modes.ToArray());
    }

    internal async Task<object> Run(ScannerRequest request, CancellationToken ct, Func<object, Task> emit)
    {
        var device = await Describe(ct);
        if (
            device.Id != request.Id
            || !device.Modes!.Any(m => m.Source == request.Source && m.Dpis.Contains(request.Dpi) && m.Colors.Contains(request.Color))
        )
            throw new InternalAppException(400, "Máy hoặc chế độ đã thay đổi. Hãy tìm lại thiết bị.");
        bool glass = request.Source == "glass",
            duplex = request.Source == "duplex";
        var status = await Read("ScannerStatus", ct);
        if (Value(status, "State") is "Processing" or "Stopped")
            throw new InternalAppException(409, "Máy quét đang bận hoặc tạm dừng.");
        bool? feederReady = glass
            ? null
            : Value(status, "AdfState") switch
            {
                "ScannerAdfEmpty" => false,
                "ScannerAdfLoaded" => true,
                _ => null,
            };
        if (request.Action == "check")
            return new { feederReady };
        if (feederReady == false)
            throw new InternalAppException(409, "Khay ADF chưa có giấy.");
        string source = glass ? "Platen" : "Feeder";
        var settings = $"""
            <scan:ScanSettings xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <pwg:Version>2.0</pwg:Version><scan:Intent>Document</scan:Intent>
              <pwg:ScanRegions><pwg:ScanRegion><pwg:Height>3508</pwg:Height><pwg:Width>2480</pwg:Width>
              <pwg:XOffset>0</pwg:XOffset><pwg:YOffset>0</pwg:YOffset></pwg:ScanRegion></pwg:ScanRegions>
              <pwg:InputSource>{source}</pwg:InputSource><scan:InputSource>{source}</scan:InputSource>
              <pwg:DocumentFormat>image/jpeg</pwg:DocumentFormat><scan:ColorMode>{Colors[request.Color!]}</scan:ColorMode>
              <scan:XResolution>{request.Dpi}</scan:XResolution><scan:YResolution>{request.Dpi}</scan:YResolution>
              <scan:Duplex>{(duplex ? "true" : "false")}</scan:Duplex>
            </scan:ScanSettings>
            """;
        using var body = new StringContent(settings, Encoding.UTF8, "text/xml");
        using var created = await client.PostAsync(new Uri(root, "ScanJobs"), body, ct);
        if (created.StatusCode != HttpStatusCode.Created || created.Headers.Location is not Uri location)
            throw new InternalAppException(409, "Máy chưa nhận lệnh. Kiểm tra khay giấy, DPI và chế độ màu.");
        var job = new Uri(root, location);
        if (
            !new Uri(root, "ScanJobs/").IsBaseOf(job)
            || job.Query.Length != 0
            || job.Fragment.Length != 0
            || job.AbsolutePath.TrimEnd('/').Split('/').Length != 4
        )
            throw new InvalidDataException();
        int count = 0,
            limit = glass ? 1
            : duplex ? 100
            : 50;
        string? warning = null;
        try
        {
            var next = new Uri(job.AbsoluteUri.TrimEnd('/') + "/NextDocument");
            int busyRetries = 0;
            while (count < limit)
            {
                using var page = await client.GetAsync(next, HttpCompletionOption.ResponseHeadersRead, ct);
                if (page.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.NoContent)
                    break;
                if (page.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    if (++busyRetries > 20)
                        throw new HttpRequestException();
                    await Task.Delay(600, ct);
                    continue;
                }
                page.EnsureSuccessStatusCode();
                busyRetries = 0;
                await page.Content.LoadIntoBufferAsync(24 * 1024 * 1024, ct);
                var bytes = await page.Content.ReadAsByteArrayAsync(ct);
                using var data = SKData.CreateCopy(bytes);
                using var codec = SKCodec.Create(data);
                if (
                    codec is null
                    || codec.EncodedFormat != SKEncodedImageFormat.Jpeg
                    || (long)codec.Info.Width * codec.Info.Height > 40000000
                )
                    throw new InvalidDataException();
                await emit(PreparePage(bytes, codec.Info.Width, codec.Info.Height, int.Parse(request.Dpi!)));
                count++;
            }
            if (!glass && count == limit)
                warning = "Đã đạt giới hạn trang. Kiểm tra khay giấy.";
        }
        catch (Exception ex) when (count > 0 && ex is HttpRequestException or IOException or InvalidDataException)
        {
            warning = "Quét bị gián đoạn. Kiểm tra số trang trước khi lưu.";
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                using var closed = await client.DeleteAsync(job, cleanup.Token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        }
        if (count == 0)
            throw new InternalAppException(409, "Máy không trả về ảnh. Kiểm tra khay giấy.");
        if (duplex && count % 2 != 0)
            warning = "Thiếu mặt sau. Kiểm tra lại các trang trước khi lưu.";
        return new { done = true, warning };
    }

    private static object PreparePage(byte[] bytes, int width, int height, int dpi)
    {
        using var bitmap = SKBitmap.Decode(bytes, new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque))
            ?? throw new InvalidDataException();
        int w = bitmap.Width,
            h = bitmap.Height;
        if (w < 64 || h < 64)
            throw new InvalidDataException();
        // Normalise grayscale scans to RGB for the PDF writer.
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 88);
        var original = encoded.ToArray();
        var pixels = bitmap.GetPixelSpan();
        var bgr = new byte[3 * w * h];
        for (int i = 0, j = 0; j < bgr.Length; i += 4, j += 3)
            pixels.Slice(i, 3).CopyTo(bgr.AsSpan(j, 3));
        var (angle, _, blank) = PagePixels.Clean(bgr, w * 3, w, h, dpi);
        for (int i = 0, j = 0; j < bgr.Length; i += 4, j += 3)
            bgr.AsSpan(j, 3).CopyTo(pixels.Slice(i, 3));
        bitmap.NotifyPixelsChanged();
        using var rotated = angle == 0 ? null : new SKBitmap(w, h);
        if (rotated != null)
        {
            using var canvas = new SKCanvas(rotated);
            canvas.Clear(SKColors.White);
            canvas.RotateDegrees((float)-angle, w / 2f, h / 2f);
            canvas.DrawBitmap(bitmap, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        }
        using var cleaned = (rotated ?? bitmap).Encode(SKEncodedImageFormat.Jpeg, 85);
        return new
        {
            page = new
            {
                original,
                cleaned = cleaned.ToArray(),
                blank,
            },
        };
    }
}
