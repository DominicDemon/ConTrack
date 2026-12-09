import 'dart:typed_data';
import 'package:dtc_digitizingcontract/services/scans/internal_api_client.dart';
import 'package:dtc_digitizingcontract/services/scans/searchable_pdf.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

Uint8List _page(int width, int height) => img.encodeJpg(img.Image(width: width, height: height)..clear(img.ColorRgb8(240, 240, 240)));

void main() {
  tearDown(() => SearchablePdf.send = null);

  test('An A4 export lays every page on a white A4 sheet, all at one resolution', () {
    final ocr = prepareOcrPages(ScanDocument([_page(1200, 1600), _page(1600, 900)]));
    expect(ocr.pages, hasLength(2));
    for (final page in ocr.pages) {
      final picture = img.decodeJpg(page)!;
      expect(picture.height, 1600); // the longest side of the pictures
      expect(picture.width / picture.height, closeTo(8.27 / 11.69, 0.002));
    }
    // 1600 pixels over the 11.69 inches of an A4 page.
    expect(ocr.dpi, 137);
    // The landscape page sits in the middle of its sheet, white above it.
    expect(img.decodeJpg(ocr.pages[1])!.getPixel(500, 10).r, greaterThan(250));
  });

  test('A "Vừa ảnh" export sends the pictures as they are', () {
    final pages = [_page(1000, 2000), _page(800, 1200)];
    final ocr = prepareOcrPages(ScanDocument(pages, pageSize: ScanPageSize.fit));
    expect(identical(ocr.pages, pages), isTrue);
    expect(ocr.dpi, (2000 / 11.69).round());
  });

  test('The PDF read by the server is the export', () async {
    final fromServer = Uint8List.fromList('%PDF-1.5 text'.codeUnits);
    late OcrPages sent;
    SearchablePdf.send = (pages) async { sent = pages; return fromServer; };
    final exported = await SearchablePdf.build(ScanDocument([_page(600, 800)]));
    expect(exported.bytes, fromServer);
    expect(exported.withoutTextBecause, isNull);
    expect(sent.pages, hasLength(1));
  });

  test('A PDF with text larger than the server takes is made again of the compressed pictures, so the upload still goes', () async {
    SearchablePdf.send = (_) async => Uint8List(ScanPdfBuilder.maxBytes + 1)..setAll(0, '%PDF-'.codeUnits);
    final exported = await SearchablePdf.build(ScanDocument([_page(600, 800)]));
    expect(exported.bytes.length, lessThan(ScanPdfBuilder.maxBytes));
    expect(exported.withoutTextBecause, contains('20 MB'));
  });

  test('Without the server the PDF is still made, of the pictures, and says why', () async {
    SearchablePdf.send = (_) async => throw InternalApiException(statusCode: 503, message: 'Không tìm thấy Tesseract OCR trên máy chủ');
    final exported = await SearchablePdf.build(ScanDocument([_page(600, 800)]));
    expect(String.fromCharCodes(exported.bytes.take(5)), '%PDF-');
    expect(exported.withoutTextBecause, 'Không tìm thấy Tesseract OCR trên máy chủ');
  });
}
