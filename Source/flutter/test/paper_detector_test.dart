import 'dart:typed_data';
import 'package:flutter_test/flutter_test.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';

void main() {
  test(
    'Detect faint edges on all four sides, ignore smooth lighting gradients',
    () {
      final frame = GrayFrame(Uint8List(240 * 180), 240, 180);
      for (var i = 0; i < frame.data.length; i++) {
        final x = i % 240, y = i ~/ 240;
        frame.data[i] = x >= 28 && x < 212 && y >= 20 && y < 160 ? 236 : 220;
      }
      final corners = detectPaper(frame)!;
      expect(corners.first, closeTo(28 / 240, .02));
      expect(corners[5], closeTo(160 / 180, .02));
      for (var i = 0; i < frame.data.length; i++) {
        frame.data[i] = 210 + (i % 240) ~/ 10;
      }
      expect(detectPaper(frame), isNull);
    },
  );
  // A white sheet tilted a little on a dark desk, with dark lines of "text" on it.
  GrayFrame desk({bool sheet = true}) {
    const w = 160, h = 120;
    final data = Uint8List(w * h);
    bool inside(double x, double y) {
      // Corners (30,20) (130,28) (124,104) (24,96), clockwise.
      const c = [
        [30.0, 20.0],
        [130.0, 28.0],
        [124.0, 104.0],
        [24.0, 96.0],
      ];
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
        final paper = sheet && inside(x + 0.5, y + 0.5);
        data[y * w + x] = paper
            ? (y % 9 == 0 && x % 5 != 0 ? 40 : 225)
            : 60 + (x * 7 + y * 3) % 15;
      }
    }
    return GrayFrame(data, w, h);
  }

  test('finds the corners of a sheet on a dark desk', () {
    final c = detectPaper(desk())!;
    const expected = [
      30 / 160,
      20 / 120,
      130 / 160,
      28 / 120,
      124 / 160,
      104 / 120,
      24 / 160,
      96 / 120,
    ];
    for (var i = 0; i < 8; i++) {
      expect(
        (c[i] - expected[i]).abs(),
        lessThan(0.03),
        reason: 'value $i: ${c[i]} vs ${expected[i]}',
      );
    }
  });

  test(
    'finds nothing on an empty desk',
    () => expect(detectPaper(desk(sheet: false)), isNull),
  );
}
