import 'dart:typed_data';

import 'package:dtc_digitizingcontract/utils/paper_detector.dart';
import 'package:dtc_digitizingcontract/utils/scan_capture.dart';
import 'package:flutter_test/flutter_test.dart';

const corners = [.1, .1, .9, .1, .9, .9, .1, .9];

GrayFrame page({
  bool bottom = false,
  int light = 220,
  bool blank = false,
  int shift = 0,
}) {
  const width = 240, height = 180;
  final pixels = Uint8List(width * height);
  for (var y = 0; y < height; y++) {
    for (var x = 0; x < width; x++) {
      final px = x - shift;
      final desk = px < 24 || px >= 216 || y < 18 || y >= 162;
      final ink =
          !blank &&
          px > 43 &&
          px < 190 &&
          y % 8 < 2 &&
          (bottom ? y > 92 : y < 84);
      pixels[y * width + x] = desk
          ? (x + y) % 2 * 255
          : ink
          ? 22
          : light;
    }
  }
  return GrayFrame(pixels, width, height);
}

CaptureHint hold(CaptureGate gate, FrameInfo frame) {
  for (var i = 0; i < 7; i++) {
    gate.observe(frame);
  }
  return gate.observe(frame);
}

void main() {
  for (final peak in [235, 255]) {
    test(
      'Localized glare blocks automatic shutter at Y=$peak, but a white page passes',
      () {
        final frame = page(light: 200);
        for (var y = 72; y < 108; y++) {
          for (var x = 100; x < 140; x++) {
            frame.data[y * frame.width + x] = peak;
          }
        }
        final glare = assessPage(frame, corners);
        expect(glare.hint, CaptureHint.glare);
        final gate = CaptureGate();
        expect(hold(gate, glare), CaptureHint.glare);
        expect(gate.progress, 0);
        expect(
          hold(gate, assessPage(page(light: peak), corners)),
          CaptureHint.ready,
        );
      },
    );
  }

  test('Small reflections and a half-page shadow do not block capture', () {
    final frame = page(light: 255);
    for (var y = 0; y < frame.height; y++) {
      for (var x = 0; x < 120; x++) {
        final i = y * frame.width + x;
        if (frame.data[i] == 255) frame.data[i] = 150;
      }
    }
    frame.data[50 * frame.width + 50] = 255;
    expect(assessPage(frame, corners).hint, CaptureHint.steady);
  });

  final first = assessPage(page(), corners);
  final next = assessPage(page(bottom: true), corners);
  test('A sharp background cannot make a featureless page pass focus', () {
    expect(assessPage(page(blank: true), corners).hint, CaptureHint.blurred);
    expect(first.hint, CaptureHint.steady);
  });

  test('Reject missing, clipped, distant and dark pages before capture', () {
    expect(assessPage(page(), null).hint, CaptureHint.missing);
    expect(
      assessPage(page(), [.001, ...corners.skip(1)]).hint,
      CaptureHint.clipped,
    );
    expect(
      assessPage(page(), [.4, .4, .6, .4, .6, .6, .4, .6]).hint,
      CaptureHint.distant,
    );
    expect(assessPage(page(light: 54), corners).hint, CaptureHint.dark);
  });

  test(
    'Capture requires seven steady intervals and restarts after focus loss',
    () {
      final gate = CaptureGate();
      for (var i = 0; i < 7; i++) {
        expect(gate.observe(first), CaptureHint.steady);
      }
      expect(gate.observe(first), CaptureHint.ready);
      gate.observe(assessPage(page(blank: true), corners));
      expect(gate.progress, 0);
      expect(gate.observe(first), CaptureHint.steady);
    },
  );

  test(
    'An unchanged page stays blocked even after a temporary detection loss',
    () {
      final gate = CaptureGate()..remember(first.ink);
      expect(hold(gate, first), CaptureHint.duplicate);
      gate.observe(assessPage(page(), null));
      expect(hold(gate, first), CaptureHint.duplicate);
      expect(gate.progress, 0);
      expect(hold(gate, next), CaptureHint.ready);
    },
  );

  test('Moving the sheet and changing exposure does not create a new page', () {
    final gate = CaptureGate()..remember(first.ink);
    final moved = [
      for (var i = 0; i < 8; i++) corners[i] + (i.isEven ? 6 / 240 : 0),
    ];
    expect(
      hold(gate, assessPage(page(shift: 6, light: 165), moved)),
      CaptureHint.duplicate,
    );
  });

  test('A change inside the same form should allow a new automatic shot', () {
    final changed = page();
    for (var y = 40; y < 57; y++) {
      for (var x = 66; x < 125; x++) {
        changed.data[y * changed.width + x] = 220;
      }
    }
    final frame = assessPage(changed, corners);
    expect(similarPages(first.ink, frame.ink), isTrue);
    expect(hold(CaptureGate()..remember(first.ink), frame), CaptureHint.ready);
  });

  test('A turn in progress cannot accumulate stability across two pages', () {
    final gate = CaptureGate();
    for (var i = 0; i < 20; i++) {
      expect(gate.observe(i.isEven ? first : next), CaptureHint.steady);
    }
  });

  test('Deleting the last shot enables automatic retake', () {
    final gate = CaptureGate()..remember(first.ink);
    expect(hold(gate, first), CaptureHint.duplicate);
    gate.remember(null);
    expect(hold(gate, first), CaptureHint.ready);
  });

  test('Slow camera drift is compared against the start of the hold', () {
    final gate = CaptureGate();
    for (var i = 0; i < 10; i++) {
      final moving = [for (final x in corners) x + i * .008];
      expect(
        gate.observe(FrameInfo(moving, CaptureHint.steady, first.ink)),
        CaptureHint.steady,
      );
    }
  });
}
