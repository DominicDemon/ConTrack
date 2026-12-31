import 'package:dtc_digitizingcontract/utils/scan_alignment.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

img.Image lines({double tilt = 0, double bend = 0}) {
  final image = img.Image(width: 300, height: 400)
    ..clear(img.ColorRgb8(235, 235, 235));
  for (var x = 24; x < 270; x++) {
    if (x % 18 >= 14) continue;
    final t = x / 299;
    final d = (300 * (tilt * (t - .5) + bend * (4 * t * (1 - t) - .5))).round();
    for (var y = 40; y <= 360; y += 20) {
      for (var row = 0; row < 3; row++) {
        image.setPixelRgb(x, y + row + d, 30, 30, 30);
      }
    }
  }
  return image;
}

void main() {
  test('Very narrow crops do not have enough text for automatic alignment', () {
    for (final (w, h) in [(88, 1400), (1800, 100), (1, 32)]) {
      final image = img.Image(width: w, height: h);
      expect(alignText(image), same(image));
      final result = applyScanFilter(image, ScanFilter.align);
      expect((result.width, result.height), (w, h));
    }
  });

  test('Leave upright lines, blank paper and a single mark unwarped', () {
    final page = lines();
    expect(alignText(page), same(page));
    final blank = img.Image(width: 200, height: 320);
    expect(alignText(blank), same(blank));
    img.fillRect(
      blank,
      x1: 32,
      y1: 100,
      x2: 170,
      y2: 108,
      color: img.ColorRgb8(255, 255, 255),
    );
    expect(alignText(blank), same(blank));
  });
  test('Correct slight skew and arch without cutting marginal ink', () {
    final page = lines(tilt: .04, bend: -.03);
    page.setPixelRgb(0, 0, 245, 10, 20);
    page.setPixelRgb(299, 399, 10, 20, 245);
    final model = estimateTextAlignment(page);
    expect(model.slope, closeTo(.04, .01));
    expect(model.bow, closeTo(-.03, .01));
    final flat = alignText(page);
    expect(flat.height, greaterThan(page.height));
    expect(flat.any((p) => p.r - p.b > 170), isTrue);
    expect(flat.any((p) => p.b - p.r > 170), isTrue);
    expect(alignText(flat), same(flat));
  });
  test('The editor does not turn an already oriented page twice in Align', () {
    final sideways = img.copyRotate(lines(), angle: -90);
    final edited = renderScanPage(
      ScanPageEdit(
        img.encodeJpg(sideways),
        filter: ScanFilter.align,
        orientationResolved: true,
        turns: 1,
      ),
    );
    expect(img.decodeJpg(edited)!.width, 300);
  });
  test('Correct sideways text and apply manual turns last', () {
    final sideways = img.copyRotate(lines(), angle: -90);
    expect(estimateTextAlignment(sideways).sideways, isTrue);
    final corrected = applyScanFilter(sideways, ScanFilter.align);
    expect(corrected.width, 300);
    final edited = renderScanPage(
      ScanPageEdit(img.encodeJpg(sideways), filter: ScanFilter.align, turns: 1),
    );
    expect(img.decodeJpg(edited)!.width, 400);
  });
  test('Smooth a narrow cast shadow but preserve dark text within it', () {
    final page = img.Image(width: 360, height: 360)
      ..clear(img.ColorRgb8(235, 235, 235));
    img.fillRect(
      page,
      x1: 144,
      y1: 0,
      x2: 197,
      y2: 359,
      color: img.ColorRgb8(140, 140, 140),
    );
    img.fillRect(
      page,
      x1: 50,
      y1: 170,
      x2: 300,
      y2: 173,
      color: img.ColorRgb8(26, 26, 26),
    );
    final result = applyScanFilter(page, ScanFilter.enhance);
    expect(result.getPixel(171, 90).r, greaterThan(240));
    expect(result.getPixel(171, 171).r, lessThan(60));
  });
}
