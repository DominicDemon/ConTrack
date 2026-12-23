import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

// Sparse, faded marks can have less than 10% chroma after camera JPEG.
img.Image _faintRing({bool gray = false, bool warm = false}) {
  final page = img.Image(width: 420, height: 320);
  img.fill(
    page,
    color: warm ? img.ColorRgb8(240, 222, 195) : img.ColorRgb8(232, 232, 232),
  );
  final ink = gray
      ? img.ColorRgb8(155, 155, 155)
      : img.ColorRgb8(175, 155, 156);
  for (final radius in [56, 57, 68, 69, 70]) {
    img.drawCircle(page, x: 245, y: 168, radius: radius, color: ink);
  }
  // A black stroke crossing the stamp, on the same paper.
  img.drawLine(
    page,
    x1: 142,
    y1: 166,
    x2: 360,
    y2: 166,
    color: img.ColorRgb8(25, 25, 25),
    thickness: 5,
  );
  if (warm) {
    for (final p in page) {
      if (p.g == 222) continue;
      p
        ..r = (p.r * 240 / 232).round()
        ..g = (p.g * 222 / 232).round()
        ..b = (p.b * 195 / 232).round();
    }
  }
  return page;
}

int _redPixels(img.Image page) {
  var count = 0;
  for (final p in page) {
    if (p.r - p.g >= 20 && p.r - p.b >= 16) count++;
  }
  return count;
}

void main() {
  for (final warm in [false, true]) {
    test(
      'Auto keeps faint red rings in preview and PDF input, warm light: $warm',
      () {
        final bytes = img.encodeJpg(_faintRing(warm: warm), quality: 89);
        final edit = ScanPageEdit(
          bytes,
          filter: ScanFilter.auto,
          corners: const [0, 0, 1, 0, 1, 1, 0, 1],
          orientationResolved: true,
        );
        final preview = img.decodeJpg(renderCheckedPreview(edit).bytes)!;
        final export = renderScanPage(edit);
        final pdfPage = img.decodeJpg(
          ScanPdfBuilder.toJpeg(export, maxSide: 3508, quality: 85),
        )!;
        for (final image in [preview, pdfPage]) {
          expect(_redPixels(image), greaterThan(700));
          final line = image.getPixel(245, 165);
          expect(line.g, lessThan(50));
          expect((line.r - line.g).abs(), lessThan(10));
          expect(image.getPixel(150, 50).g, greaterThan(240));
        }
      },
    );
  }

  test(
    'Auto leaves grey marks neutral under warm light and on white paper',
    () {
      for (final warm in [true, false]) {
        final page = _faintRing(gray: true, warm: warm);
        final result = applyScanFilter(page, ScanFilter.auto);
        expect(_redPixels(result), 0);
        expect(result.getPixel(245, 100).g, lessThan(100));
      }
    },
  );

  test('Auto does not amplify an isolated warm pixel into red ink', () {
    final page = _faintRing(gray: true);
    page.setPixelRgb(70, 80, 182, 162, 162);
    final p = applyScanFilter(page, ScanFilter.auto).getPixel(70, 80);
    expect((p.r - p.g).abs(), lessThan(12));
  });

  for (final blue in [true, false]) {
    test(
      'Auto preserves a tiny ${blue ? "blue signature" : "red stamp"} through JPEG export',
      () {
        final page = img.Image(width: 600, height: 840);
        img.fill(page, color: img.ColorRgb8(232, 232, 232));
        for (var x = 414; x < 464; x++) {
          for (var y = 735; y < 741; y++) {
            page.setPixelRgb(x, y, blue ? 30 : 190, 40, blue ? 175 : 30);
          }
        }
        final result = img.decodeJpg(
          renderScanPage(
            ScanPageEdit(img.encodeJpg(page), filter: ScanFilter.auto),
          ),
        )!;
        final p = result.getPixel(436, 738);
        expect(blue ? p.b - p.r : p.r - p.b, greaterThan(65));
        final bw = applyScanFilter(
          page,
          ScanFilter.blackWhite,
        ).getPixel(436, 738);
        expect(bw.r, bw.b);
      },
    );
  }

  test('Scattered single-pixel colour noise does not change the filter', () {
    final page = img.Image(width: 400, height: 400);
    img.fill(page, color: img.ColorRgb8(225, 225, 225));
    for (var x = 20; x < 380; x += 10) {
      page.setPixelRgb(x, 125, 170, 40, 40);
    }
    expect(isColorful(page), isFalse);
  });
}
