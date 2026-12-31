import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;

typedef DraftReceipt = ({String scope, String token});

/// Khổ trang của PDF: A4, Letter, hoặc vừa đúng ảnh từng trang.
enum ScanPageSize {
  a4('A4'),
  letter('Letter'),
  fit('Vừa ảnh');

  final String label;
  const ScanPageSize(this.label);
}

/// Một bản scan đã xem lại: các trang (JPEG), tên đặt cho tài liệu và khổ trang khi ghép PDF.
class ScanDocument {
  final List<Uint8List> pages;
  final String name;
  final ScanPageSize pageSize;
  final bool useServerOcr;
  final DraftReceipt? draftReceipt;
  static const maxPages = 60;

  static String? checkCount(int current, int adding) {
    if (current + adding <= maxPages) return null;
    final available = math.max(0, maxPages - current);
    return 'Mỗi bản scan tối đa $maxPages trang. Bạn có thể thêm $available trang. Hãy tách phần còn lại thành PDF khác.';
  }

  const ScanDocument(
    this.pages, {
    this.name = '',
    this.pageSize = ScanPageSize.a4,
    this.useServerOcr = false,
    this.draftReceipt,
  });

  /// Tên dùng làm tên tệp: bỏ các ký tự không hợp lệ.
  String get fileName {
    final safe = name
        .trim()
        .replaceAll(RegExp(r'[\\/:*?"<>|]+'), '-')
        .replaceAll(RegExp(r'\s+'), ' ');
    return safe.isEmpty ? 'ban-scan' : safe;
  }
}

/// Ghép ảnh các trang bản scan thành một PDF (mặc định A4): server nhận đúng một file và tối đa 20 MB.
class ScanPdfBuilder {
  /// Giới hạn của server cho bản scan đã ký.
  static const int maxBytes = 20 * 1024 * 1024;

  /// Cạnh dài tối đa và chất lượng JPEG của từng lượt. Lượt đầu giữ khoảng 300 DPI
  /// trên khổ A4 (3508 px) để OCR đọc tốt; các lượt sau chỉ dùng khi PDF quá lớn.
  static const List<(int, int)> passes = [(3508, 85), (2480, 75), (1754, 65)];

  /// Giải mã ảnh 12 MP tốn vài trăm ms mỗi trang: gọi qua `compute(buildScanPdf, pages)`.
  static Future<Uint8List> build(
    List<Uint8List> pages, {
    int maxBytes = ScanPdfBuilder.maxBytes,
    ScanPageSize pageSize = ScanPageSize.a4,
  }) async {
    if (pages.isEmpty) {
      throw ArgumentError('Chưa có trang nào để tạo PDF.');
    }

    for (final (maxSide, quality) in passes) {
      final document = pw.Document(compress: true);
      for (final page in pages) {
        final image = pw.MemoryImage(
          toJpeg(page, maxSide: maxSide, quality: quality),
        );
        final format = switch (pageSize) {
          ScanPageSize.a4 => PdfPageFormat.a4,
          ScanPageSize.letter => PdfPageFormat.letter,
          // The page as large as the picture, its long side as long as an A4 page.
          ScanPageSize.fit => () {
            final w = (image.width ?? 1).toDouble(),
                h = (image.height ?? 1).toDouble();
            final scale = PdfPageFormat.a4.height / (w > h ? w : h);
            return PdfPageFormat(w * scale, h * scale);
          }(),
        };
        document.addPage(
          pw.Page(
            pageFormat: format,
            margin: pw.EdgeInsets.zero,
            build: (_) =>
                pw.Center(child: pw.Image(image, fit: pw.BoxFit.contain)),
          ),
        );
      }

      final pdf = await document.save();
      if (pdf.length <= maxBytes) return pdf;
    }

    throw ScanTooLargeException(maxBytes);
  }

  /// Xoay ảnh theo EXIF (ảnh chụp điện thoại thường nằm ngang), thu nhỏ và nén JPEG.
  static Uint8List toJpeg(
    Uint8List bytes, {
    required int maxSide,
    required int quality,
  }) {
    final decoded = img.decodeImage(bytes);
    if (decoded == null) {
      throw const FormatException('Không đọc được ảnh trang scan.');
    }

    var image = img.bakeOrientation(decoded);
    if (image.width > maxSide || image.height > maxSide) {
      image = image.width >= image.height
          ? img.copyResize(image, width: maxSide)
          : img.copyResize(image, height: maxSide);
    }
    return img.encodeJpg(image, quality: quality);
  }
}

/// The pages as the server's OCR takes them to make a PDF with selectable text: JPEGs all at one resolution, [dpi],
/// which sets the size of the PDF pages.
class OcrPages {
  final List<Uint8List> pages;
  final int dpi;
  const OcrPages(this.pages, this.dpi);
}

/// Lays each page on its paper as [ScanPdfBuilder] does — centred on a white A4 or Letter page, or the picture alone
/// for "Vừa ảnh" — so the PDF the server makes has the same pages. Call it with `compute(prepareOcrPages, document)`.
OcrPages prepareOcrPages(ScanDocument document) {
  if (document.pages.isEmpty) {
    throw ArgumentError('Chưa có trang nào để tạo PDF.');
  }
  // Inches of the paper's long side and its width over its height.
  final (longInches, aspect) = switch (document.pageSize) {
    ScanPageSize.a4 => (11.69, 8.27 / 11.69),
    ScanPageSize.letter => (11.0, 8.5 / 11.0),
    ScanPageSize.fit => (11.69, 0.0),
  };
  // Read dimensions before allocating any output sheets. Keeping every
  // decoded page alive at once exhausts memory on long contracts.
  var longest = 1;
  for (final page in document.pages) {
    final info = img.findDecoderForData(page)?.startDecode(page);
    if (info == null) {
      throw const FormatException('Không đọc được ảnh trang scan.');
    }
    longest = math.max(longest, math.max(info.width, info.height));
  }
  if (document.pageSize == ScanPageSize.fit) {
    return OcrPages(
      document.pages,
      (longest / longInches).round().clamp(72, 600),
    );
  }
  final height = longest.clamp(1000, 3508);
  final width = (height * aspect).round();
  final pages = <Uint8List>[];
  for (final page in document.pages) {
    final decoded = img.decodeImage(page);
    if (decoded == null) {
      throw const FormatException('Không đọc được ảnh trang scan.');
    }
    final picture = img.bakeOrientation(decoded);
    final scale = math.min(width / picture.width, height / picture.height);
    final fitted = img.copyResize(
      picture,
      width: math.max(1, (picture.width * scale).round()),
      height: math.max(1, (picture.height * scale).round()),
      interpolation: img.Interpolation.average,
    );
    final paper = img.Image(width: width, height: height, numChannels: 3)
      ..clear(img.ColorRgb8(255, 255, 255));
    img.compositeImage(
      paper,
      fitted,
      dstX: (width - fitted.width) ~/ 2,
      dstY: (height - fitted.height) ~/ 2,
    );
    pages.add(img.encodeJpg(paper, quality: 85));
  }
  return OcrPages(pages, (height / longInches).round().clamp(72, 600));
}

/// Top-level so it can run in an isolate with `compute`.
Future<Uint8List> buildScanPdf(List<Uint8List> pages) =>
    ScanPdfBuilder.build(pages);

/// Một bản scan đã xem lại thành PDF, theo khổ trang đã chọn; gọi qua `compute(buildDocumentPdf, document)`.
Future<Uint8List> buildDocumentPdf(ScanDocument document) =>
    ScanPdfBuilder.build(document.pages, pageSize: document.pageSize);

class ScanTooLargeException implements Exception {
  final int maxBytes;
  const ScanTooLargeException(this.maxBytes);

  @override
  String toString() =>
      'Bản scan vượt quá ${maxBytes ~/ (1024 * 1024)} MB kể cả khi đã nén. Hãy bớt số trang.';
}
