namespace ContractManagement.Application.Features.Internal.Scans;

/// <summary>
/// Joins the photographed pages of a scan into a PDF whose text can be selected, copied and searched, as scanner apps
/// export it: each page shows its picture unchanged, with the text read by OCR laid invisibly over the words.
/// </summary>
public interface IScanSearchablePdfMaker
{
    /// <summary>Pages accepted in one PDF.</summary>
    const int MaxPages = 60;

    /// <summary>Largest picture of one page.</summary>
    const long MaxPageBytes = 12L * 1024 * 1024;

    /// <param name="pages">The pages in order, each a JPEG or PNG.</param>
    /// <param name="dpi">Pixels per inch of the pictures, which sets the size of the PDF pages (72 to 600).</param>
    Task<byte[]> MakeAsync(IReadOnlyList<byte[]> pages, int dpi, CancellationToken cancellationToken = default);
}
