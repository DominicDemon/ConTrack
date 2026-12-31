using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

/// <summary>
/// What scanner makers' own apps do to a fed page: removes the vertical lines dust on the feeder glass draws, whitens
/// the dark strip outside the paper, straightens the page and evens out the paper colour. Only the picture changes;
/// the untouched scan is always sent beside it.
/// </summary>
internal static class PageCleaner
{
    /// <param name="Blank">Nothing is printed on the page (the empty back of a sheet).</param>
    internal sealed record Result(Bitmap Image, double Angle, int Streaks, bool Blank);

    const double MinAngle = 0.08;

    internal static Result Clean(Image source, int dpi)
    {
        int width = source.Width,
            height = source.Height;
        using var flat = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        flat.SetResolution(dpi, dpi);
        using (var g = Graphics.FromImage(flat))
            g.DrawImage(source, 0, 0, width, height);
        var pixels = Read(flat, out int stride);

        var (angle, streaks, blank) = PagePixels.Clean(pixels, stride, width, height, dpi);
        Write(flat, pixels);

        var result = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        result.SetResolution(dpi, dpi);
        using (var g = Graphics.FromImage(result))
        {
            g.Clear(Color.White);
            if (Math.Abs(angle) >= MinAngle)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(width / 2f, height / 2f);
                g.RotateTransform((float)-angle);
                g.TranslateTransform(-width / 2f, -height / 2f);
            }
            else
                angle = 0;
            g.DrawImage(flat, 0, 0, width, height);
        }
        return new(result, angle, streaks, blank);
    }

    static byte[] Read(Bitmap image, out int stride)
    {
        var data = image.LockBits(new(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        stride = data.Stride;
        var bytes = new byte[stride * image.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        image.UnlockBits(data);
        return bytes;
    }

    static void Write(Bitmap image, byte[] bytes)
    {
        var data = image.LockBits(new(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        image.UnlockBits(data);
    }
}
