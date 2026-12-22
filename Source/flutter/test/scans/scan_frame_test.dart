import 'dart:typed_data';
import 'package:dtc_digitizingcontract/utils/scan_frame.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('Portrait buffer from iOS must not rotate twice', () {
    expect(previewTurns(1080, 1920, 1), 0);
    expect(previewTurns(1920, 1080, 1), 1);
    expect(previewTurns(1920, 1080, 3), 3);
  });
  test('Y plane reads the same corner even when iPhone rows are padded', () {
    const w = 1080, h = 1920, stride = 1088;
    final y = Uint8List(stride * h);
    for (int row = 0; row < h; row++) {
      y.fillRange(row * stride, row * stride + w, 201);
      if (row < h ~/ 2) y.fillRange(row * stride, row * stride + w ~/ 2, 48);
    }
    final frame = sampleCameraFrame(y, w, h, stride, bgra: false)!;
    expect(frame.height, greaterThan(frame.width));
    expect(frame.data.first, 48);
    expect(frame.data[frame.width - 1], 201);
    expect(frame.data.last, 201);
    expect(frame.data.contains(0), false);
  });
  test('BGRA conversion ignores alpha and row padding', () {
    final bytes = Uint8List(80 * 20);
    for (int row = 0; row < 20; row++) {
      for (int x = 0; x < 16; x++) {
        bytes[row * 80 + x * 4 + 2] = 255;
      }
    }
    final frame = sampleCameraFrame(bytes, 16, 20, 80, bgra: true)!;
    expect(frame.data, everyElement(77));
  });
  test(
    'Incomplete camera buffer is skipped instead of stopping the stream',
    () {
      expect(
        sampleCameraFrame(Uint8List(16), 640, 480, 640, bgra: false),
        isNull,
      );
      expect(
        sampleCameraFrame(Uint8List(640 * 480), 640, 480, 640, bgra: true),
        isNull,
      );
    },
  );
}
