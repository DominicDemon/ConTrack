import 'package:flutter/foundation.dart';
import '../../utils/scan_pdf_builder.dart';
import '../session.dart';
import 'customer_scan_api.dart';
import 'internal_api_client.dart';

/// A PDF of a scan, and why its text could not be read when it is only the pictures.
class ExportedPdf {
  final Uint8List bytes;

  /// Null when the PDF has its text; otherwise what stopped the reading (no network, the server's OCR missing…).
  final String? withoutTextBecause;
  const ExportedPdf(this.bytes, [this.withoutTextBecause]);
}

/// The scan as a PDF whose text can be selected, copied and searched, as scanner apps export it: the server reads the
/// pages (Tesseract, Vietnamese and English) and lays the text invisibly over the pictures. Without the server the PDF
/// is still made, of the pictures alone, and says why.
class SearchablePdf {
  /// Answers the server instead of the signed-in user's API, for tests.
  @visibleForTesting
  static Future<Uint8List> Function(OcrPages pages)? send;

  /// Used to export a scan and to upload one, so it is never larger than the server takes ([ScanPdfBuilder.maxBytes]):
  /// a PDF with text that would be is made again of the pictures alone, compressed until it fits.
  static Future<ExportedPdf> build(ScanDocument document) async {
    final warning = ScanDocument.checkCount(0, document.pages.length);
    if (warning != null) throw FormatException(warning);
    // Saving a scan locally must never send its images to the server by default.
    if (!document.useServerOcr) {
      return ExportedPdf(await compute(buildDocumentPdf, document));
    }
    String reason;
    try {
      final pages = await compute(prepareOcrPages, document);
      final pdf = await (send ?? _send)(pages);
      if (pdf.length < 5 || String.fromCharCodes(pdf.take(5)) != '%PDF-') {
        throw const FormatException('Máy chủ không trả về PDF.');
      }
      if (pdf.length <= ScanPdfBuilder.maxBytes) return ExportedPdf(pdf);
      reason = 'PDF có chữ vượt ${ScanPdfBuilder.maxBytes ~/ (1024 * 1024)} MB';
    } catch (e) {
      reason = switch (e) {
        InternalApiException(:final message) => message,
        CustomerScanException(:final message) => message,
        _ => 'không kết nối được máy chủ',
      };
    }
    return ExportedPdf(await compute(buildDocumentPdf, document), reason);
  }

  /// What to tell the user when the PDF is only the pictures.
  static String noTextNotice(String reason) =>
      'Chưa đọc được chữ ($reason), PDF chỉ có ảnh các trang.';

  static Future<Uint8List> _send(OcrPages pages) {
    final session = SessionService.current;
    if (session == null) throw const FormatException('Chưa đăng nhập.');
    return session.isCustomer
        ? CustomerScanApi.instance.searchablePdf(pages.pages, pages.dpi)
        : InternalApiClient.instance.searchablePdf(pages.pages, pages.dpi);
  }
}
