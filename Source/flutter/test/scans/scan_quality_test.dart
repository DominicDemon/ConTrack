import 'dart:typed_data';

import 'package:dtc_digitizingcontract/utils/scan_quality.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:dtc_digitizingcontract/services/scans/searchable_pdf.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

img.Image sheet({
  int light = 210,
  bool blank = false,
  bool edge = false,
  bool changed = false,
}) {
  final image = img.Image(width: 320, height: 400);
  for (final p in image) {
    final text =
        !blank &&
        p.x > (edge ? 0 : 30) &&
        p.x < 280 &&
        p.y > 30 &&
        p.y < 370 &&
        p.y % 20 < 3 &&
        p.x % 17 < 12;
    final v = text && !(changed && p.x < 105 && p.y < 78) ? 30 : light;
    p
      ..r = v
      ..g = v
      ..b = v;
  }
  return image;
}

void main() {
  test('Allow exactly 60 pages, including previous sessions', () {
    expect(ScanDocument.checkCount(59, 1), isNull);
    expect(ScanDocument.checkCount(59, 2), contains('thêm 1 trang'));
    expect(ScanDocument.checkCount(60, 1), isNotNull);
  });
  test('Reject an oversized scan before encoding or sending it', () async {
    await expectLater(
      SearchablePdf.build(
        ScanDocument(List.filled(61, Uint8List(0)), useServerOcr: true),
      ),
      throwsFormatException,
    );
  });
  test('Sharp pages and uniformly white backgrounds need no warning', () {
    expect(inspectPage(sheet()).warning, isNull);
    expect(inspectPage(sheet(light: 255)).warning, isNull);
  });
  test('Distinguish darkness, blank paper, blur and a tight crop', () {
    expect(inspectPage(sheet(light: 65)).warning, PageWarning.dark);
    expect(inspectPage(sheet(blank: true)).warning, PageWarning.blank);
    expect(
      inspectPage(img.gaussianBlur(sheet(), radius: 5)).warning,
      PageWarning.blur,
    );
    expect(inspectPage(sheet(edge: true)).warning, PageWarning.edge);
  });
  test('Flag a localized white reflection on dim paper', () {
    final glare = sheet();
    img.fillRect(
      glare,
      x1: 127,
      y1: 159,
      x2: 161,
      y2: 201,
      color: img.ColorRgb8(255, 255, 255),
    );
    expect(inspectPage(glare).warning, PageWarning.glare);
  });
  test('Distinguish repeated shots and a changed field of a form', () {
    final first = inspectPage(sheet());
    expect(first.resembles(inspectPage(sheet(light: 190))), isTrue);
    expect(first.resembles(inspectPage(sheet(changed: true))), isFalse);
    expect(
      inspectPage(
        sheet(blank: true),
      ).resembles(inspectPage(sheet(blank: true))),
      isFalse,
    );
  });
}
