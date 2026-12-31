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
    p
      ..r = v
      ..g = v
      ..b = v;
  }
  return page;
}

void main() {
  test(
    'Black and white makes shadowed paper white and keeps the ink black',
    () {
      final result = applyScanFilter(_shadowedPage(), ScanFilter.blackWhite);
      // Paper in the light and in the shadow both come out white.
      expect(result.getPixel(50, 20).r, greaterThan(240));
      expect(result.getPixel(150, 20).r, greaterThan(240));
      // The ink stays black on both sides.
      expect(result.getPixel(50, 60).r, lessThan(30));
      expect(result.getPixel(150, 60).r, lessThan(30));
    },
  );

  test(
    'Dense text does not pull the paper estimate down, so the ink stays dark and the shadow is still removed',
    () {
      // A paragraph of grey print wider and taller than the paper window (lines of 4 px ink, 8 px paper), the right half in shadow.
      final page = img.Image(width: 240, height: 240);
      for (final p in page) {
        final shadow = p.x >= 120;
        final ink =
            p.y >= 40 && p.y < 200 && p.x >= 20 && p.x < 220 && p.y % 12 < 4;
        final v = ink ? (shadow ? 50 : 90) : (shadow ? 130 : 235);
        p
          ..r = v
          ..g = v
          ..b = v;
      }
      final grey = applyScanFilter(page, ScanFilter.grayscale);
      expect(
        grey.getPixel(60, 120).r,
        lessThan(120),
      ); // ink inside the block, in the light
      expect(
        grey.getPixel(180, 120).r,
        lessThan(120),
      ); // ink inside the block, in the shadow
      expect(
        grey.getPixel(60, 128).r,
        greaterThan(225),
      ); // paper between the lines (rows 124-131)
      expect(
        grey.getPixel(180, 20).r,
        greaterThan(225),
      ); // paper in the shadow, above the block
    },
  );

  test(
    'A filled box larger than the paper window stays dark instead of being washed out to grey',
    () {
      final page = img.Image(width: 400, height: 400);
      for (final p in page) {
        final box = p.x >= 100 && p.x < 300 && p.y >= 120 && p.y < 280;
        final v = box ? 25 : 230;
        p
          ..r = v
          ..g = v
          ..b = v;
      }
      for (final filter in [
        ScanFilter.blackWhite,
        ScanFilter.grayscale,
        ScanFilter.enhance,
      ]) {
        final result = applyScanFilter(page, filter);
        expect(
          result.getPixel(200, 200).r,
          lessThan(60),
          reason: '${filter.name}: middle of the box',
        );
        expect(
          result.getPixel(105, 125).r,
          lessThan(60),
          reason: '${filter.name}: inside the corner, no light ring',
        );
        expect(
          result.getPixel(40, 40).r,
          greaterThan(225),
          reason: '${filter.name}: paper',
        );
      }
    },
  );

  test(
    'The sharp edge of a shadow does not leave a dark line on the paper',
    () {
      final result = applyScanFilter(_shadowedPage(), ScanFilter.blackWhite);
      for (var x = 80; x < 120; x++) {
        expect(result.getPixel(x, 20).r, greaterThan(200), reason: 'x=$x');
      }
    },
  );

  test('Original leaves the page as it is; enhance keeps colour', () {
    final page = _shadowedPage();
    expect(identical(applyScanFilter(page, ScanFilter.original), page), isTrue);
    final colour = img.Image(width: 64, height: 64);
    for (final p in colour) {
      p
        ..r = 200
        ..g = 60
        ..b = 60;
    }
    final enhanced = applyScanFilter(
      colour,
      ScanFilter.enhance,
    ).getPixel(32, 32);
    expect(enhanced.r, greaterThan(enhanced.g)); // still red, not grey
  });

  test('A page is rotated a quarter turn and comes back as JPEG', () {
    final source = img.encodeJpg(_shadowedPage());
    final rotated = img.decodeJpg(
      renderScanPage(
        ScanPageEdit(source, turns: 1, filter: ScanFilter.grayscale),
      ),
    )!;
    expect(rotated.width, 120);
    expect(rotated.height, 200);
    final pages = renderScanPages([
      ScanPageEdit(source),
      ScanPageEdit(source, turns: 2),
    ]);
    expect(pages, hasLength(2));
  });
}
