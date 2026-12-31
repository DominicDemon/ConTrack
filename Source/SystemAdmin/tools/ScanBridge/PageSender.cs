using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;

/// <summary>
/// Sends each page to the web as soon as it is scanned, one JSON line per page: the untouched scan and the cleaned
/// one. The cleaning runs beside the feeder so the sheets are not held up.
/// </summary>
internal sealed class PageSender : IDisposable
{
    static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
    readonly BlockingCollection<byte[]> waiting = new(4);
    readonly Task worker;

    internal PageSender(int dpi) =>
        worker = Task.Run(() =>
        {
            Exception? failure = null;
            foreach (var raw in waiting.GetConsumingEnumerable())
            {
                // After a failure the rest is still taken off the queue, or the scanner thread would wait forever.
                if (failure != null)
                    continue;
                try
                {
                    SendPage(raw, dpi);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }
            if (failure != null)
                throw new InvalidOperationException("Không đọc được ảnh máy quét trả về. Hãy quét lại.", failure);
        });

    /// <summary>Pages taken from the scanner so far.</summary>
    internal int Count { get; private set; }

    internal void Add(Stream page)
    {
        using var copy = new MemoryStream();
        if (page.CanSeek)
            page.Position = 0;
        page.CopyTo(copy);
        waiting.Add(copy.ToArray());
        Count++;
    }

    /// <summary>Waits until every page is sent.</summary>
    internal void Finish()
    {
        waiting.CompleteAdding();
        worker.GetAwaiter().GetResult();
    }

    static void SendPage(byte[] raw, int dpi)
    {
        using var input = new MemoryStream(raw);
        using var scan = Image.FromStream(input);
        var original = Encode(scan);
        string? cleaned = null;
        bool blank = false;
        try
        {
            var result = PageCleaner.Clean(scan, dpi);
            using var image = result.Image;
            blank = result.Blank;
            cleaned = Encode(image);
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        {
            // The page is kept as it was scanned.
        }
        Send(
            new
            {
                page = new
                {
                    original,
                    cleaned,
                    blank,
                },
            }
        );
    }

    static string Encode(Image image)
    {
        // Always three colours: the PDF is written with RGB pages.
        using var rgb = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(rgb))
            g.DrawImage(image, 0, 0, image.Width, image.Height);
        using var output = new MemoryStream();
        using var quality = new EncoderParameters(1)
        {
            Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L) },
        };
        rgb.Save(output, Jpeg, quality);
        return Convert.ToBase64String(output.ToArray());
    }

    internal static void Send(object value)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value));
        Console.Out.Flush();
    }

    public void Dispose() => waiting.Dispose();
}
