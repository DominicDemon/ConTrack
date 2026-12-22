import 'dart:typed_data';
import 'package:dtc_digitizingcontract/utils/scan_capture.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

void main() {
  test(
    'Boost fine strokes without filling the paper gap under a diacritic',
    () {
      final src = img.Image(width: 100, height: 130);
      img.fill(src, color: img.ColorRgb8(205, 190, 173));
      for (int x = 30; x < 60; x++) {
        src.setPixelRgb(x, 60, 154, 143, 130);
        src.setPixelRgb(x, 62, 154, 143, 130);
      }
      src.setPixelRgb(70, 92, 197, 182, 166);
      final clean = applyScanFilter(src, ScanFilter.auto);
      expect(clean.getPixel(40, 60).g, lessThan(65));
      expect(clean.getPixel(40, 61).g, greaterThan(240));
      expect(clean.getPixel(40, 62).g, lessThan(65));
      expect(clean.getPixel(70, 92).g, greaterThan(230));
    },
  );
  test(
    'Auto neutralizes warm paper and increases faint stroke contrast on both sides of a shadow',
    () {
      final page = img.Image(width: 480, height: 640);
      for (final p in page) {
        final light = p.x < 240 ? 1.0 : .54;
        final ink = p.y % 24 < 2 && p.x > 20 && p.x < 460;
        final factor = light * (ink ? 0.78 : 1.0);
        p
          ..r = (240 * factor).round()
          ..g = (222 * factor).round()
          ..b = (193 * factor).round();
      }
      final out = applyScanFilter(page, ScanFilter.auto);
      for (final x in [80, 370]) {
        final p = out.getPixel(x, 205);
        expect(p.g, greaterThan(245));
        expect((p.r - p.b).abs(), lessThan(6));
        expect(out.getPixel(x, 192).g, lessThan(110));
      }
      for (int x = 220; x <= 260; x++) {
        expect(out.getPixel(x, 205).g, greaterThan(205), reason: 'edge x=$x');
      }
      expect(page.getPixel(80, 205).b, 193);
    },
  );
  test(
    'Auto retains faint handwriting and black boxes, including in a narrow crop',
    () {
      final image = img.Image(width: 140, height: 160);
      img.fill(image, color: img.ColorRgb8(230, 230, 230));
      for (final p in image) {
        if (p.y == 40) {
          p
            ..r = 215
            ..g = 215
            ..b = 215;
        }
        if (p.y > 70 && p.y < 130 && p.x > 30 && p.x < 90) {
          p
            ..r = 26
            ..g = 26
            ..b = 26;
        }
      }
      final result = applyScanFilter(image, ScanFilter.auto);
      expect(result.getPixel(64, 40).g, lessThan(211));
      expect(result.getPixel(56, 90).g, lessThan(40));
      expect(
        applyScanFilter(
          img.Image(width: 1, height: 500),
          ScanFilter.auto,
        ).height,
        500,
      );
    },
  );
  test(
    'Crop uses pixels from the original photo before reducing resolution',
    () {
      final image = img.Image(width: 800, height: 1000);
      final bytes = renderScanPage(
        ScanPageEdit(
          img.encodePng(image),
          maxSide: 480,
          corners: [.25, .25, .75, .25, .75, .75, .25, .75],
        ),
      );
      final doc = img.decodeJpg(bytes)!;
      expect(doc.height, inInclusiveRange(470, 480));
      expect(doc.width, greaterThan(360));
    },
  );
  test('Focus check sees a soft page even when the outside desk is sharp', () {
    const stride = 688, w = 640, h = 480;
    final y = Uint8List(stride * h);
    const corners = [.1, .1, .9, .1, .9, .9, .1, .9];
    for (final soft in [false, true]) {
      for (int row = 0; row < h; row++) {
        for (int x = 0; x < w; x++) {
          final t = row % 28;
          y[row * stride + x] = x < 64 || x >= 576
              ? (x % 2) * 255
              : soft
              ? 80 + 10 * (t - 14).abs()
              : t < 7
              ? 40
              : 222;
        }
      }
      expect(defocusedText(y, w, h, stride, corners), soft);
    }
  });

  test('Auto separates grey specks from continuous ink on the same row', () {
    final page = img.Image(width: 120, height: 144);
    img.fill(page, color: img.ColorRgb8(230, 230, 230));
    for (int x = 24; x <= 70; x++) {
      page.setPixelRgb(x, 60, 190, 190, 190);
    }
    page.setPixelRgb(74, 60, 215, 215, 215);
    final clean = applyScanFilter(page, ScanFilter.auto);
    expect(clean.getPixel(36, 60).g, lessThan(52));
    expect(clean.getPixel(74, 60).g, greaterThan(230));
    expect(clean.getPixel(36, 61).g, 255);
  });

  test(
    'Auto keeps faint pen strokes near bold lettering and detached dots',
    () {
      final page = img.Image(width: 120, height: 144);
      img.fill(page, color: img.ColorRgb8(230, 230, 230));
      for (int x = 20; x <= 88; x++) {
        page.setPixelRgb(x, 66, 30, 30, 30);
        page.setPixelRgb(x, 70, 215, 215, 215);
      }
      page.setPixelRgb(50, 63, 120, 120, 120);
      final clean = applyScanFilter(page, ScanFilter.auto);
      expect(clean.getPixel(50, 63).g, lessThan(100));
      expect(clean.getPixel(50, 64).g, greaterThan(245));
      expect(clean.getPixel(50, 66).g, lessThan(30));
      expect(clean.getPixel(50, 69).g, greaterThan(245));
      expect(clean.getPixel(50, 70).g, lessThan(205));
    },
  );

  test('Local contrast is consistent across rows and near page boundaries', () {
    final page = img.Image(width: 120, height: 192);
    img.fill(page, color: img.ColorRgb8(230, 230, 230));
    for (final y in [1, 45, 96, 142, 190]) {
      for (int x = 20; x <= 88; x++) {
        page.setPixelRgb(x, y, 194, 194, 194);
      }
    }
    final clean = applyScanFilter(page, ScanFilter.auto);
    for (final y in [1, 45, 142, 190]) {
      expect(clean.getPixel(50, y).g, clean.getPixel(50, 96).g);
    }
  });
}
