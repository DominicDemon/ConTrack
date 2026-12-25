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

    const double MaxAngle = 6, MinAngle = 0.08;

    internal static Result Clean(Image source, int dpi)
    {
        int width = source.Width, height = source.Height;
        using var flat = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        flat.SetResolution(dpi, dpi);
        using (var g = Graphics.FromImage(flat)) g.DrawImage(source, 0, 0, width, height);
        var pixels = Read(flat, out int stride);

        // The dust lines are exactly vertical only before the page is straightened.
        int streaks = RemoveStreaks(pixels, stride, width, height, dpi);
        WhitenPaper(pixels, stride, width, height);
        WhitenOutside(pixels, stride, width, height, dpi);
        bool blank = IsBlank(pixels, stride, width, height);
        double angle = blank ? 0 : Skew(pixels, stride, width, height, dpi);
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
            else angle = 0;
            g.DrawImage(flat, 0, 0, width, height);
        }
        return new(result, angle, streaks, blank);
    }

    static int Light(byte[] p, int i) => (p[i] * 29 + p[i + 1] * 150 + p[i + 2] * 77) >> 8;

    /// <summary>
    /// A dust line is a thin column darker than the paper on both sides, down most of the page and out to its top or
    /// bottom edge. A table border or a frame stops before the edge of the paper, so it is kept.
    /// </summary>
    static int RemoveStreaks(byte[] p, int stride, int width, int height, int dpi)
    {
        int gap = Math.Max(3, dpi / 50), edge = Math.Max(8, height * 3 / 100);
        var streak = new bool[width];
        for (int x = gap; x < width - gap; x++)
        {
            int valid = 0, dips = 0, top = 0, topDips = 0, bottom = 0, bottomDips = 0;
            for (int y = 0; y < height; y += 2)
            {
                int row = y * stride;
                int beside = Math.Min(Light(p, row + (x - gap) * 3), Light(p, row + (x + gap) * 3));
                if (beside < 170) continue;
                bool dip = beside - Light(p, row + x * 3) > 9;
                valid++; if (dip) dips++;
                if (y < edge) { top++; if (dip) topDips++; }
                else if (y >= height - edge) { bottom++; if (dip) bottomDips++; }
            }
            streak[x] = valid > height / 6 && dips > valid * 0.6
                && (top > 0 && topDips > top * 0.6 || bottom > 0 && bottomDips > bottom * 0.6);
        }

        int found = 0;
        for (int x = gap; x < width - gap; x++)
        {
            if (!streak[x]) continue;
            int from = x, to = x;
            while (to + 1 < width - gap && streak[to + 1]) to++;
            x = to;
            if (to - from + 1 > gap * 2) continue; // Too wide for dust.
            found++;
            int left = Math.Max(0, from - 2), right = Math.Min(width - 1, to + 2);
            // How dark the line itself is in each column, on bare paper. Anything clearly darker is ink under it.
            var level = new int[right - left + 1];
            for (int c = left + 1; c < right; c++)
            {
                var values = new List<int>();
                for (int y = 0; y < height; y += 2)
                    if (Math.Min(Light(p, y * stride + left * 3), Light(p, y * stride + right * 3)) >= 170) values.Add(Light(p, y * stride + c * 3));
                values.Sort();
                level[c - left] = values.Count == 0 ? 255 : values[values.Count / 5];
            }
            for (int y = 0; y < height; y++)
            {
                int a = y * stride + left * 3, b = y * stride + right * 3, beside = Math.Min(Light(p, a), Light(p, b));
                for (int c = left + 1; c < right; c++)
                {
                    int i = y * stride + c * 3;
                    int light = Light(p, i);
                    // A letter or a table line crossing here stays.
                    if (light >= beside || light < level[c - left] - 14) continue;
                    for (int k = 0; k < 3; k++) p[i + k] = (byte)(p[a + k] + (p[b + k] - p[a + k]) * (c - left) / (right - left));
                }
            }
        }
        return found;
    }

    /// <summary>Scales each colour so the paper is white; ink, stamps and signatures keep their colour.</summary>
    static void WhitenPaper(byte[] p, int stride, int width, int height)
    {
        var counts = new int[3][] { new int[256], new int[256], new int[256] };
        int light = 0, total = 0;
        for (int y = 0; y < height; y += 3)
            for (int x = 0; x < width; x += 3)
            {
                int i = y * stride + x * 3;
                total++;
                if (Light(p, i) < 180) continue;
                light++;
                for (int k = 0; k < 3; k++) counts[k][p[i + k]]++;
            }
        if (light < total * 0.4) return; // A photo or a dark cover: no paper to measure.
        var map = new byte[3][];
        for (int k = 0; k < 3; k++)
        {
            int paper = Math.Max(180, Array.IndexOf(counts[k], counts[k].Max()) - 4);
            map[k] = Enumerable.Range(0, 256).Select(v => (byte)Math.Min(255, v * 255 / paper)).ToArray();
        }
        for (int y = 0; y < height; y++)
            for (int x = 0, i = y * stride; x < width; x++, i += 3)
                for (int k = 0; k < 3; k++) p[i + k] = map[k][p[i + k]];
    }

    /// <summary>The scanner's dark background showing past the paper, along any of the four sides.</summary>
    static void WhitenOutside(byte[] p, int stride, int width, int height, int dpi)
    {
        int pad = Math.Max(2, dpi / 40);
        Side(height, width, (line, depth) => line * stride + depth * 3);
        Side(height, width, (line, depth) => line * stride + (width - 1 - depth) * 3);
        Side(width, height, (line, depth) => depth * stride + line * 3);
        Side(width, height, (line, depth) => (height - 1 - depth) * stride + line * 3);

        void Side(int lines, int depths, Func<int, int, int> at)
        {
            int limit = depths * 12 / 100;
            var run = new int[lines];
            for (int line = 0; line < lines; line++)
            {
                int depth = 0;
                while (depth < limit && Light(p, at(line, depth)) < 110) depth++;
                run[line] = depth;
            }
            // A few dark lines are print that runs to the edge, not the scanner's background.
            if (run.Count(depth => depth > 0) < lines * 0.15) return;
            for (int line = 0; line < lines; line++)
            {
                if (run[line] == 0) continue;
                int end = Math.Min(depths, run[line] + pad);
                for (int depth = 0; depth < end; depth++) p.AsSpan(at(line, depth), 3).Fill(255);
            }
        }
    }

    static bool IsBlank(byte[] p, int stride, int width, int height)
    {
        int mx = width / 14, my = height / 25, ink = 0, total = 0;
        for (int y = my; y < height - my; y++)
            for (int x = mx; x < width - mx; x++) { total++; if (Light(p, y * stride + x * 3) < 160) ink++; }
        return ink < total * 0.00005;
    }

    /// <summary>The angle at which the lines of print fall into the sharpest rows, in degrees, clockwise.</summary>
    static double Skew(byte[] p, int stride, int width, int height, int dpi)
    {
        int step = Math.Max(1, dpi / 100), w = width / step, h = height / step;
        int mx = w / 20, my = h / 40;
        var points = new List<(int X, int Y)>();
        for (int y = my; y < h - my; y++)
            for (int x = mx; x < w - mx; x++)
                if (Light(p, y * step * stride + x * step * 3) < 140) points.Add((x - w / 2, y));
        if (points.Count < 300) return 0;
        int margin = w;
        var rows = new int[h + 2 * margin];

        double Score(double degrees)
        {
            Array.Clear(rows);
            double sin = Math.Sin(degrees * Math.PI / 180), cos = Math.Cos(degrees * Math.PI / 180);
            foreach (var (x, y) in points) rows[(int)(y * cos - x * sin) + margin]++;
            double sum = 0;
            for (int i = 1; i < rows.Length; i++) { double d = rows[i] - rows[i - 1]; sum += d * d; }
            return sum;
        }

        double best = 0, score = Score(0), straight = score;
        for (double a = -MaxAngle; a <= MaxAngle; a += 0.2) Try(a);
        double middle = best;
        for (double a = middle - 0.2; a <= middle + 0.2; a += 0.04) Try(a);
        // No clear answer (a drawing, a few words): the page is left as it was fed.
        return score > straight * 1.03 && Math.Abs(best) < MaxAngle - 0.3 ? best : 0;

        void Try(double angle) { double s = Score(angle); if (s > score) { score = s; best = angle; } }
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
