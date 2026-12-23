import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

void main() {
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
