import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

/// A photographed page: paper with a shadow over its right half, and a line of dark ink across it.
img.Image _shadowedPage() {
  final page = img.Image(width: 200, height: 120);
  for (final p in page) {
    final paper = p.x < 100 ? 235 : 130; // the right half is in shadow
    final ink = p.y >= 58 && p.y < 62 && p.x >= 20 && p.x < 180;
    final v = ink ? (p.x < 100 ? 40 : 20) : paper;
    p..r = v..g = v..b = v;
  }
  return page;
}

void main() {
  test('Black and white makes shadowed paper white and keeps the ink black', () {
    final result = applyScanFilter(_shadowedPage(), ScanFilter.blackWhite);
    // Paper in the light and in the shadow both come out white.
    expect(result.getPixel(50, 20).r, greaterThan(240));
    expect(result.getPixel(150, 20).r, greaterThan(240));
    // The ink stays black on both sides.
    expect(result.getPixel(50, 60).r, lessThan(30));
    expect(result.getPixel(150, 60).r, lessThan(30));
  });

  test('Original leaves the page as it is; enhance keeps colour', () {
    final page = _shadowedPage();
    expect(identical(applyScanFilter(page, ScanFilter.original), page), isTrue);
    final colour = img.Image(width: 64, height: 64);
    for (final p in colour) { p..r = 200..g = 60..b = 60; }
    final enhanced = applyScanFilter(colour, ScanFilter.enhance).getPixel(32, 32);
    expect(enhanced.r, greaterThan(enhanced.g)); // still red, not grey
  });

  test('A page is rotated a quarter turn and comes back as JPEG', () {
    final source = img.encodeJpg(_shadowedPage());
    final rotated = img.decodeJpg(renderScanPage(ScanPageEdit(source, turns: 1, filter: ScanFilter.grayscale)))!;
    expect(rotated.width, 120);
    expect(rotated.height, 200);
    final pages = renderScanPages([ScanPageEdit(source), ScanPageEdit(source, turns: 2)]);
    expect(pages, hasLength(2));
  });
}
