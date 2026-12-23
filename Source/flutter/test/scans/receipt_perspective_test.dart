import 'dart:typed_data';
import 'package:dtc_digitizingcontract/utils/receipt_edges.dart';
import 'dart:math' as math;
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';
import 'package:dtc_digitizingcontract/utils/paper_cv.dart';
import 'package:dtc_digitizingcontract/utils/printed_sheet.dart';
import 'package:dtc_digitizingcontract/utils/scan_alignment.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

/// A page on a warm desk below a larger pale keyboard, with a vanishing
/// point above the top edge. The line of ink at u=.68 must become vertical.
img.Image receiptFixture({
  bool clipped = false,
  bool curl = false,
  bool print = true,
  double tilt = .065,
}) {
  const w = 360, h = 640;
  final page = img.Image(width: w, height: h);
  for (final p in page) {
    final x = p.x, y = p.y;
    final row = y - tilt * x;
    final t = (row - 160) / 270;
    final left = 69 - 60 * t, right = 301 + (clipped ? 82 : 46) * t;
    final u = (x - left) / (right - left);
    if (t >= 0 && t <= 1 && u >= 0 && u <= 1) {
      final v = t * (clipped ? 374 : 338) / (right - left);
      final curve = curl ? .102 * 4 * u * (1 - u) : 0;
      final line = (v - curve) * 15;
      final text =
          u > .06 &&
          u < .94 &&
          line > .7 &&
          line < 13 &&
          line % 1 < .19 &&
          (u * 33) % 1 < .78;
      final ink =
          print && (text || ((u - .68).abs() < .006 && v > .03 && v < .95));
      final value = ink ? 25 : 230 + ((t - .5) * 12).round();
      p
        ..r = value
        ..g = value
        ..b = value - 4;
    } else if (row < 142) {
      final k = (x % 36 < 3 || y % 29 < 2) ? 105 : 233;
      p
        ..r = k
        ..g = k
        ..b = k;
    } else {
      final grain = (7 * math.sin(y * .4 + x * .08)).round();
      p
        ..r = 193 + grain
        ..g = 139 + grain
        ..b = 91 + grain;
    }
  }
  return page;
}

void main() {
  for (final clipped in [true, false]) {
    for (final tilt in [.065, -.11]) {
      test(
        'Rectify printed receipt beside a keyboard, clipped=$clipped tilt=$tilt',
        () {
          final src = receiptFixture(clipped: clipped, tilt: tilt);
          final rgba = src.getBytes(order: img.ChannelOrder.rgba);
          final c = findPhotoPaper((rgba, 360, 640, 0));
          expect(c, isNotNull);
          final right = clipped ? 383 : 347;
          final expected = [
            69 / 360,
            (160 + tilt * 69) / 640,
            301 / 360,
            (160 + tilt * 301) / 640,
            math.min(1.0, right / 360),
            (430 + tilt * right) / 640,
            9 / 360,
            (430 + tilt * 9) / 640,
          ];
          for (int i = 0; i < 8; i++) {
            expect(c![i], closeTo(expected[i], .02), reason: 'corner $i in $c');
          }
          final result = img.decodeJpg(
            renderScanPage(
              ScanPageEdit(
                img.encodePng(src),
                filter: ScanFilter.auto,
                corners: c,
              ),
            ),
          )!;
          expect(result.height, inInclusiveRange(251, 340));
          expect(result.width, greaterThan(325));
        },
      );
    }
  }
  test(
    'Perspective preserves a straight line throughout the page including the middle',
    () {
      final src = receiptFixture(tilt: 0);
      final page = warpToCorners(src, [
        69 / 359,
        160 / 639,
        301 / 359,
        160 / 639,
        347 / 359,
        430 / 639,
        9 / 359,
        430 / 639,
      ]);
      for (final part in [.1, .3, .5, .7, .9]) {
        final x = (page.width * .68).round(), y = (page.height * part).round();
        final column = [
          for (int j = x - 2; j <= x + 2; j++) page.getPixel(j, y).g,
        ];
        expect(column.reduce(math.min), lessThan(100), reason: 'line at $part');
      }
    },
  );
  test(
    'No printed pattern means the extra detector cannot crop a bright shape',
    () {
      final src = receiptFixture(print: false);
      expect(
        printedSheet(
          grayFromRgba(src.getBytes(order: img.ChannelOrder.rgba), 360, 640),
        ),
        isNull,
      );
      expect(printedSheet(GrayFrame(Uint8List(8), 360, 640)), isNull);
    },
  );
  test(
    'Deskew stronger residual curvature only when multiple text lines support it',
    () {
      final src = img.Image(width: 320, height: 400)
        ..clear(img.ColorRgb8(240, 240, 240));
      for (int x = 14; x < 305; x++) {
        if (x % 11 > 8) continue;
        final u = x / 319;
        final offset = (320 * (.09 * (u - .5) + .10 * (4 * u * (1 - u) - .5)))
            .round();
        for (int y = 45; y < 360; y += 22) {
          for (int j = 0; j < 3; j++) {
            src.setPixelRgb(x, y + j + offset, 25, 25, 25);
          }
        }
      }
      final model = estimateTextAlignment(src, allowQuarterTurn: false);
      expect(model.slope, closeTo(.09, .015));
      expect(model.bow, closeTo(.10, .015));
    },
  );
  test(
    'The keyboard attached to the tip of the receipt is not its top edge',
    () {
      final page = receiptFixture(clipped: true, curl: true);
      img.fillRect(
        page,
        x1: 68,
        y1: 135,
        x2: 79,
        y2: 174,
        color: img.ColorRgb8(220, 216, 210),
      );
      final c = findPhotoPaper((
        page.getBytes(order: img.ChannelOrder.rgba),
        360,
        640,
        0,
      ));
      expect(c, isNotNull);
      expect(c![1], inInclusiveRange(.21, .29));
      expect(c[3], inInclusiveRange(.24, .31));
      expect(c[4], closeTo(1, .025));
      expect(c[7], closeTo(.67, .04));
    },
  );
  test('Keep a signature and straight coloured header unchanged', () {
    final src = img.Image(width: 320, height: 400)
      ..clear(img.ColorRgb8(239, 239, 239));
    img.fillRect(
      src,
      x1: 0,
      y1: 0,
      x2: 319,
      y2: 25,
      color: img.ColorRgb8(203, 138, 65),
    );
    img.fillRect(
      src,
      x1: 30,
      y1: 374,
      x2: 71,
      y2: 399,
      color: img.ColorRgb8(174, 62, 40),
    );
    expect(flattenReceiptEdges(src), same(src));
  });
  test(
    'Small gaps in a curved paper boundary must not split lines of print',
    () {
      final src = img.Image(width: 320, height: 400)
        ..clear(img.ColorRgb8(235, 235, 225));
      for (int x = 0; x < 320; x++) {
        final u = x / 319;
        final start = (9 + 28 * 4 * u * (1 - u)).round();
        for (int y = 0; y < start; y++) {
          src.setPixelRgb(x, y, 180, 125, 70);
        }
        if (x % 17 == 0) src.setPixelRgb(x, 2, 78, 65, 48);
        final y = start + ((400 - start) * .25).round();
        for (int j = 0; j < 4; j++) {
          src.setPixelRgb(x, y + j, 16, 16, 16);
        }
      }
      final clean = flattenReceiptEdges(src);
      expect(clean.height, lessThan(390));
      for (int x = 8; x < 312; x++) {
        final y = (clean.height * .25).round();
        expect(
          [
            for (int j = -2; j <= 3; j++) clean.getPixel(x, y + j).g,
          ].reduce(math.min),
          lessThan(100),
          reason: 'column $x',
        );
      }
    },
  );

  test(
    'Colour mask and grey detector agree on the crop regardless of phone rotation',
    () {
      final photo = receiptFixture(clipped: true, curl: true);
      img.fillRect(
        photo,
        x1: 68,
        y1: 135,
        x2: 79,
        y2: 174,
        color: img.ColorRgb8(220, 216, 210),
      );
      List<double>? first;
      for (int t = 0; t < 4; t++) {
        final rotated = img.copyRotate(photo, angle: 90 * t);
        final c = findPhotoPaper((
          rotated.getBytes(order: img.ChannelOrder.rgba),
          rotated.width,
          rotated.height,
          (4 - t) % 4,
        ))!;
        first ??= c;
        for (int j = 0; j < 4; j++) {
          final index = (j + t) % 4 * 2;
          var x = c[index], y = c[index + 1];
          for (int k = 0; k < t; k++) {
            (x, y) = (y, 1 - x);
          }
          expect(x, closeTo(first[j * 2], .001));
          expect(y, closeTo(first[j * 2 + 1], .001));
        }
      }
    },
  );
}
