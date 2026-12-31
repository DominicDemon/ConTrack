using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Internal.Scans;
using Microsoft.Extensions.Options;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

/// <summary>
/// The scan's pages through Tesseract's own PDF output: one Tesseract process for the whole document, reading the pages
/// in order from a list file. The pictures go into the PDF as they are (a JPEG is not encoded again) and the text it
/// reads is laid over them in an invisible font, so the PDF looks like the photos and its words can be selected.
/// </summary>
public sealed class TesseractSearchablePdfMaker : IScanSearchablePdfMaker
{
    // A document is many pages of OCR: two at a time across all requests, so the ones reading keywords still get cores.
    private readonly SemaphoreSlim _gate = new(2, 2);
    private readonly ScanOcrOptions _options;

    public TesseractSearchablePdfMaker(IOptions<ScanOcrOptions> options) => _options = options.Value;

    public async Task<byte[]> MakeAsync(IReadOnlyList<byte[]> pages, int dpi, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Count == 0)
            throw Client("Chưa có trang nào để tạo PDF.");
        if (pages.Count > IScanSearchablePdfMaker.MaxPages)
            throw Client($"Mỗi PDF tối đa {IScanSearchablePdfMaker.MaxPages} trang.");
        if (dpi is < 72 or > 600)
            throw Client("Độ phân giải trang không hợp lệ.");
        var extensions = new string[pages.Count];
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i] is not { Length: > 0 } page || page.Length > IScanSearchablePdfMaker.MaxPageBytes)
                throw Client($"Trang {i + 1} trống hoặc quá {IScanSearchablePdfMaker.MaxPageBytes / (1024 * 1024)} MB.");
            extensions[i] = ScanFileKinds.Detect(page) switch
            {
                ScanFileKind.Jpeg => ".jpg",
                ScanFileKind.Png => ".png",
                _ => throw Client($"Trang {i + 1} không phải ảnh JPEG hoặc PNG."),
            };
        }
        var executable = TesseractScanOcrEngine.ResolveExecutablePath(_options.ExecutablePath)
            ?? throw new ContractScanOcrException(
                ContractScanOcrErrorCodes.EngineUnavailable,
                "Không tìm thấy Tesseract OCR trên máy chủ, chưa tạo được PDF có chữ."
            );

        await _gate.WaitAsync(cancellationToken);
        var root = Path.Combine(Path.GetTempPath(), $"contract-scan-pdf-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var list = new StringBuilder();
            for (var i = 0; i < pages.Count; i++)
            {
                var path = Path.Combine(root, $"page-{i + 1:D3}{extensions[i]}");
                await System.IO.File.WriteAllBytesAsync(path, pages[i], cancellationToken);
                list.AppendLine(path);
            }
            var listPath = Path.Combine(root, "pages.txt");
            await System.IO.File.WriteAllTextAsync(listPath, list.ToString(), new UTF8Encoding(false), cancellationToken);
            var outputBase = Path.Combine(root, "scan");

            using var process = new Process { StartInfo = StartInfo(executable, listPath, outputBase, dpi) };
            try
            {
                if (!process.Start())
                    throw Unavailable();
            }
            catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException or IOException)
            {
                throw Unavailable();
            }
            // Both streams only carry progress notes ("Page 1 : ..."); read them so the process never blocks on a full pipe.
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var notes = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds((long)_options.PageTimeoutSeconds * pages.Count + 15));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                if (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    throw new ContractScanOcrException(
                        ContractScanOcrErrorCodes.Timeout,
                        "Đọc chữ trên các trang quá lâu, chưa tạo được PDF có chữ."
                    );
                throw;
            }
            await Task.WhenAll(output, notes).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            var pdfPath = outputBase + ".pdf";
            if (process.ExitCode != 0 || !System.IO.File.Exists(pdfPath))
                throw new ContractScanOcrException(
                    ContractScanOcrErrorCodes.EngineFailed,
                    $"Tesseract không tạo được PDF. Hãy kiểm tra dữ liệu ngôn ngữ '{_options.Languages}'."
                );
            return await System.IO.File.ReadAllBytesAsync(pdfPath, CancellationToken.None);
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Temporary cleanup is best effort and cannot change the PDF.
            }
            _gate.Release();
        }
    }

    private ProcessStartInfo StartInfo(string executable, string listPath, string outputBase, int dpi)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.Environment["OMP_THREAD_LIMIT"] = Math.Max(1, Environment.ProcessorCount / 2).ToString(CultureInfo.InvariantCulture);
        info.ArgumentList.Add(listPath);
        info.ArgumentList.Add(outputBase);
        info.ArgumentList.Add("-l");
        info.ArgumentList.Add(ScanOcrOptions.IsValidLanguages(_options.Languages) ? _options.Languages : "vie+eng");
        // The text layer follows the page's own layout (columns, tables), so the automatic segmentation, not the
        // one-column mode the keyword reader uses to keep a label beside its value.
        info.ArgumentList.Add("--psm");
        info.ArgumentList.Add("3");
        // The size of each PDF page is its picture's size at this resolution.
        info.ArgumentList.Add("--dpi");
        info.ArgumentList.Add(dpi.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(_options.TessdataPath))
        {
            info.ArgumentList.Add("--tessdata-dir");
            info.ArgumentList.Add(_options.TessdataPath.Trim().Trim('"'));
        }
        info.ArgumentList.Add("pdf");
        return info;
    }

    private static ContractScanOcrException Client(string message) =>
        new(ContractScanOcrErrorCodes.UnsupportedFile, message, isClientError: true);

    private static ContractScanOcrException Unavailable() =>
        new(ContractScanOcrErrorCodes.EngineUnavailable, "Không thể khởi động Tesseract OCR.");

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // The temporary folder is removed anyway.
        }
    }
}
