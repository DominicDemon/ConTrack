using System.Globalization;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Application.Features.Internal.Scans;
using Microsoft.AspNetCore.Mvc;

namespace ContractManagement.API.Internal;

/// <summary>
/// The app's scanner exports a scan as a PDF whose text can be selected and searched: it posts the pages it has already
/// cropped and filtered, and gets the PDF back. Nothing is stored. Employees and customers each reach it with their own
/// session (and CSRF token) under /api/internal/scans and /api/customer/scans.
/// </summary>
public static class SearchablePdfEndpoint
{
    private const long MaxRequestBytes = 120L * 1024 * 1024;

    /// <summary>Form: the pages in order as "pages" files, and "dpi", the pictures' pixels per inch.</summary>
    public static RouteHandlerBuilder MapSearchablePdf(this RouteGroupBuilder group, string pattern) =>
        group
            .MapPost(pattern, async (HttpContext context, IScanSearchablePdfMaker maker, CancellationToken ct) =>
            {
                if (!context.Request.HasFormContentType)
                    throw new ArgumentException("Hãy gửi các trang bản scan.");
                var form = await context.Request.ReadFormAsync(ct);
                var files = form.Files.GetFiles("pages");
                if (files.Count == 0)
                    throw new ArgumentException("Chưa có trang nào để tạo PDF.");
                if (files.Count > IScanSearchablePdfMaker.MaxPages)
                    throw new ArgumentException($"Mỗi PDF tối đa {IScanSearchablePdfMaker.MaxPages} trang.");
                if (!int.TryParse(form["dpi"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var dpi))
                    throw new ArgumentException("Thiếu độ phân giải trang.");
                var pages = new List<byte[]>(files.Count);
                foreach (var file in files)
                {
                    if (file.Length is 0 or > IScanSearchablePdfMaker.MaxPageBytes)
                        throw new ArgumentException(
                            $"Mỗi trang phải có nội dung và không quá {IScanSearchablePdfMaker.MaxPageBytes / (1024 * 1024)} MB."
                        );
                    using var content = new MemoryStream((int)file.Length);
                    await file.CopyToAsync(content, ct);
                    pages.Add(content.ToArray());
                }
                try
                {
                    var pdf = await maker.MakeAsync(pages, dpi, ct);
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.File(pdf, "application/pdf", "ban-scan.pdf");
                }
                catch (ContractScanOcrException e)
                {
                    throw new InternalAppException(e.IsClientError ? 400 : 503, e.Message, e.FailureCode);
                }
            })
            // The route group's filter checks the CSRF token itself.
            .DisableAntiforgery()
            .WithMetadata(
                new RequestSizeLimitAttribute(MaxRequestBytes),
                new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxRequestBytes }
            );
}
