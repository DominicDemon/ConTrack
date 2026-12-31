using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace ContractManagement.Tests.Infrastructure;

public sealed class TesseractSearchablePdfMakerTests
{
    private static TesseractSearchablePdfMaker Maker() => new(Options.Create(new ScanOcrOptions()));

    [Fact]
    public async Task RefusesNoPagesTooManyPagesABadResolutionAndFilesThatAreNotPictures()
    {
        var page = Page("A");
        await Assert.ThrowsAsync<ContractScanOcrException>(() => Maker().MakeAsync([], 200));
        await Assert.ThrowsAsync<ContractScanOcrException>(() =>
            Maker().MakeAsync(Enumerable.Repeat(page, IScanSearchablePdfMaker.MaxPages + 1).ToList(), 200)
        );
        await Assert.ThrowsAsync<ContractScanOcrException>(() => Maker().MakeAsync([page], 20));
        var notAPicture = await Assert.ThrowsAsync<ContractScanOcrException>(() => Maker().MakeAsync([page, "%PDF-1.4"u8.ToArray()], 200));
        Assert.True(notAPicture.IsClientError);
        Assert.Contains("Trang 2", notAPicture.Message);
    }

    [TesseractFact]
    public async Task ThePdfShowsEachPictureAtItsResolutionWithTheTextReadOverIt()
    {
        var pdf = await Maker().MakeAsync([Page("HOP DONG SO 0312345678"), Page("BIEN BAN BAN GIAO")], 200);

        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(2, document.NumberOfPages);
        var first = document.GetPage(1);
        // 1654 x 2339 pixels at 200 dpi is an A4 page: 595 x 842 points.
        Assert.InRange(first.Width, 590, 600);
        Assert.InRange(first.Height, 837, 847);
        Assert.Contains("0312345678", first.Text);
        Assert.Contains("BAN GIAO", document.GetPage(2).Text);
        Assert.NotEmpty(first.GetImages());
    }

    /// <summary>An A4 page at 200 dpi with one line of large black print, as the app sends it (JPEG).</summary>
    private static byte[] Page(string text)
    {
        using var bitmap = new SKBitmap(1654, 2339);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var font = new SKFont(SKTypeface.Default, 64);
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawText(text, 150, 400, font, ink);
        }
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 85).ToArray();
    }

    private sealed class TesseractFactAttribute : FactAttribute
    {
        public TesseractFactAttribute()
        {
            if (TesseractScanOcrEngine.ResolveExecutablePath(null) is null)
                Skip = "Requires Tesseract OCR installed.";
        }
    }
}
