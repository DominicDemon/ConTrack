import 'dart:math' as math;
import 'dart:typed_data';

import 'paper_detector.dart';

/// The scanner locks portrait-up. AVFoundation typically delivers a portrait
/// buffer already. Other cameras can send a landscape sensor image instead.
int previewTurns(int width, int height, int sensorTurns) {
  if (height >= width) return 0;
  return sensorTurns % 4;
}

/// Convert only the samples used by the detector. Do not interpret padding
/// at the end of a row, or the blue channel of BGRA, as paper brightness.
GrayFrame? sampleCameraFrame(
  Uint8List bytes,
  int width,
  int height,
  int stride, {
  required bool bgra,
}) {
  final channels = bgra ? 4 : 1;
  if (width < 16 ||
      height < 16 ||
      stride < width * channels ||
      bytes.length < (height - 1) * stride + width * channels) {
    return null;
  }
  final step = math.max(1, math.min(width, height) ~/ 220);
  final w = width ~/ step, h = height ~/ step;
  final small = Uint8List(w * h);
  for (int y = 0; y < h; y++) {
    final row = (y * step + step ~/ 2) * stride;
    for (int x = 0; x < w; x++) {
      final i = row + (x * step + step ~/ 2) * channels;
      small[y * w + x] = bgra
          ? (29 * bytes[i] + 150 * bytes[i + 1] + 77 * bytes[i + 2] + 128) >> 8
          : bytes[i];
    }
  }
  return GrayFrame(small, w, h);
}
