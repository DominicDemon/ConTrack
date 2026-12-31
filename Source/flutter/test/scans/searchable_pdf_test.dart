import 'dart:typed_data';
import 'package:dtc_digitizingcontract/services/scans/internal_api_client.dart';
import 'package:dtc_digitizingcontract/services/scans/searchable_pdf.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

Uint8List _page(int width, int height) => img.encodeJpg(
  img.Image(width: width, height: height)..clear(img.ColorRgb8(240, 240, 240)),
);

void main() {
  tearDown(() => SearchablePdf.send = null);

  test(
    'An A4 export lays every page on a white A4 sheet, all at one resolution',
    () {
      final ocr = prepareOcrPages(
        ScanDocument([_page(1200, 1600), _page(1600, 900)]),
      );
      expect(ocr.pages, hasLength(2));
      for (final page in ocr.pages) {
        final picture = img.decodeJpg(page)!;
        expect(picture.height, 1600); // the longest side of the pictures
        expect(picture.width / picture.height, closeTo(8.27 / 11.69, 0.002));
      }
      // 1600 pixels over the 11.69 inches of an A4 page.
      expect(ocr.dpi, 137);
      // The landscape page sits in the middle of its sheet, white above it.
      expect(
        img.decodeJpg(ocr.pages[1])!.getPixel(500, 10).r,
        greaterThan(250),
      );
    },
  );

  test('A "Vừa ảnh" export sends the pictures as they are', () {
    final pages = [_page(1000, 2000), _page(800, 1200)];
    final ocr = prepareOcrPages(
      ScanDocument(pages, pageSize: ScanPageSize.fit),
    );
    expect(identical(ocr.pages, pages), isTrue);
    expect(ocr.dpi, (2000 / 11.69).round());
  });

  test('OCR keeps mixed PNG and JPEG pages in order at a shared size', () {
    final png = img.encodePng(
      img.Image(width: 800, height: 1300)..clear(img.ColorRgb8(50, 50, 50)),
    );
    final output = prepareOcrPages(
      ScanDocument([png, _page(800, 600)], pageSize: ScanPageSize.letter),
    );
    expect(output.pages, hasLength(2));
    final first = img.decodeJpg(output.pages.first)!;
    final second = img.decodeJpg(output.pages.last)!;
    expect(first.height, 1300);
    expect(second.height, first.height);
    expect(first.getPixel(400, 600).r, lessThan(70));
    expect(second.getPixel(400, 600).r, greaterThan(220));
  });

  test(
    'Unreadable page stops preparation before sending a partial document',
    () {
      final input = ScanDocument([_page(90, 60), Uint8List(32)]);
      expect(() => prepareOcrPages(input), throwsFormatException);
    },
  );

  test('Local export does not send pages to the OCR server', () async {
    var calls = 0;
    SearchablePdf.send = (_) async {
      calls++;
      return Uint8List(0);
    };
    final exported = await SearchablePdf.build(ScanDocument([_page(600, 800)]));
    expect(calls, 0);
    expect(String.fromCharCodes(exported.bytes.take(5)), '%PDF-');
    expect(exported.withoutTextBecause, isNull);
  });

  test('The PDF read by the server is the export', () async {
    final fromServer = Uint8List.fromList('%PDF-1.5 text'.codeUnits);
    late OcrPages sent;
    SearchablePdf.send = (pages) async {
      sent = pages;
      return fromServer;
    };
    final exported = await SearchablePdf.build(
      ScanDocument([_page(600, 800)], useServerOcr: true),
    );
    expect(exported.bytes, fromServer);
    expect(exported.withoutTextBecause, isNull);
    expect(sent.pages, hasLength(1));
  });

  test(
    'A PDF with text larger than the server takes is made again of the compressed pictures, so the upload still goes',
    () async {
      SearchablePdf.send = (_) async =>
          Uint8List(ScanPdfBuilder.maxBytes + 1)..setAll(0, '%PDF-'.codeUnits);
      final exported = await SearchablePdf.build(
        ScanDocument([_page(600, 800)], useServerOcr: true),
      );
      expect(exported.bytes.length, lessThan(ScanPdfBuilder.maxBytes));
      expect(exported.withoutTextBecause, contains('20 MB'));
    },
  );

  test(
    'Without the server the PDF is still made, of the pictures, and says why',
    () async {
      SearchablePdf.send = (_) async => throw InternalApiException(
        statusCode: 503,
        message: 'Không tìm thấy Tesseract OCR trên máy chủ',
      );
      final exported = await SearchablePdf.build(
        ScanDocument([_page(600, 800)], useServerOcr: true),
      );
      expect(String.fromCharCodes(exported.bytes.take(5)), '%PDF-');
      expect(
        exported.withoutTextBecause,
        'Không tìm thấy Tesseract OCR trên máy chủ',
      );
    },
  );
}
