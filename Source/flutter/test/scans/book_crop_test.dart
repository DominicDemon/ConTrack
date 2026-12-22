import 'dart:typed_data';
import 'package:dtc_digitizingcontract/utils/book_crop.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';
import 'package:dtc_digitizingcontract/utils/paper_cv.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  GrayFrame fixture({
    bool lamp = false,
    bool text = true,
    bool border = false,
  }) {
    const w = 240, h = 520;
    final data = Uint8List(w * h);
    for (int y = 0; y < h; y++) {
      for (int x = 0; x < w; x++) {
        final onPage = y >= 88 && y < 433 && (!border || x < 229);
        final ink =
            text &&
            y > 114 &&
            y < 404 &&
            y % 10 < 2 &&
            x > 15 &&
            x < 208 &&
            x % 9 < 7;
        data[y * w + x] = onPage
            ? (ink ? 62 : 145)
            : (lamp && y < 88 ? 251 : 38);
      }
    }
    return GrayFrame(data, w, h);
  }

  for (final lamp in [true, false]) {
    test(
      'Close book keeps full text even when the upper area is brighter: $lamp',
      () {
        final c = visiblePageBand(fixture(lamp: lamp))!;
        expect(c[0], 0);
        expect(c[2], 1);
        expect(c[1], closeTo(88 / 520, .02));
        expect(c[5], closeTo(433 / 520, .02));
        expect(c[7], greaterThan(404 / 520));
      },
    );
  }
  test('Only trim a visible outer edge, keeping the clipped side', () {
    final c = visiblePageBand(fixture(border: true))!;
    expect(c[0], 0);
    expect(c[2], inInclusiveRange(.92, .96));
    expect(c[4], inInclusiveRange(.92, .96));
  });
  test(
    'Preserve the whole photo when a lamp or shadow is the only feature',
    () {
      final f = fixture(lamp: true, text: false);
      expect(visiblePageBand(f), isNull);
      expect(findPaper(f), isNull);
    },
  );
}
