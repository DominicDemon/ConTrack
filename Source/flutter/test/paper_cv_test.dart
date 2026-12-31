import 'dart:typed_data';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;
import 'package:dtc_digitizingcontract/utils/paper_cv.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';

void main() {
  // A white sheet on a light grey desk: brightness alone barely separates them, the edges do.
  GrayFrame sheet() {
    const w = 240, h = 180;
    final data = Uint8List(w * h);
    const c = [
      [45.0, 30.0],
      [195.0, 42.0],
      [186.0, 156.0],
      [36.0, 144.0],
    ];
    bool inside(double x, double y) {
      for (var i = 0; i < 4; i++) {
        final a = c[i], b = c[(i + 1) % 4];
        if ((b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0]) < 0) {
          return false;
        }
      }
      return true;
    }

    for (var y = 0; y < h; y++) {
      for (var x = 0; x < w; x++) {
        data[y * w + x] = inside(x + 0.5, y + 0.5) ? 235 : 185;
      }
    }
    return GrayFrame(data, w, h);
  }

  test('order keeps four different corners on a strongly tilted page', () {
    const tilted = [.45, .08, .83, .42, .51, .93, .08, .47];
    expect(orderPageCorners([.51, .93, .83, .42, .45, .08, .08, .47]), tilted);
    expect(pageScore(tilted, 240, 180), greaterThan(0));
  });

  test('a page outranks a larger very narrow desk edge', () {
    final page = pageScore([.3, .2, .7, .2, .7, .8, .3, .8], 240, 180);
    final strip = pageScore([.01, .3, .99, .3, .99, .58, .01, .58], 240, 180);
    expect(page, greaterThan(strip));
    expect(pageScore([0, 0, 1, 0, 1, 1, 0, 1], 240, 180), 0);
    expect(pageScore([.1, .2, .1, .2, .9, .8, .1, .8], 240, 180), 0);
  });

  test('finds the sheet by its edges', () {
    final c = findPaper(sheet())!;
    const expected = [
      45 / 240,
      30 / 180,
      195 / 240,
      42 / 180,
      186 / 240,
      156 / 180,
      36 / 240,
      144 / 180,
    ];
    for (var i = 0; i < 8; i++) {
      expect(
        (c[i] - expected[i]).abs(),
        lessThan(0.03),
        reason: 'value $i: ${c[i]} vs ${expected[i]}',
      );
    }
  });

  test('straightens a page with a perspective correction', () {
    final photo = img.Image(width: 400, height: 300, numChannels: 3);
    img.fill(photo, color: img.ColorRgb8(255, 0, 0));
    final page = warpToCorners(photo, const [
      0.1,
      0.1,
      0.9,
      0.1,
      0.9,
      0.9,
      0.1,
      0.9,
    ]);
    expect(page.width, closeTo(319, 2));
    expect(page.height, closeTo(239, 2));
    expect(page.getPixel(page.width ~/ 2, page.height ~/ 2).r, 255);
  });
}
