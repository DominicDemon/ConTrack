import 'dart:typed_data';
import 'dart:math' as math;

import 'paper_detector.dart';

enum CaptureHint {
  missing,
  clipped,
  distant,
  dark,
  glare,
  blurred,
  duplicate,
  steady,
  ready,
}

class FrameInfo {
  final List<double>? corners;
  final CaptureHint hint;

  // Spatial distribution of ink inside the quadrilateral, independent of the desk.
  final List<double> ink;
  const FrameInfo(this.corners, this.hint, [this.ink = const []]);
}

/// Sample the interior of the page on a regular grid. Each sample uses the
/// original sensor pixels for focus, so interpolation cannot sharpen a blur.
FrameInfo assessPage(GrayFrame frame, List<double>? c) {
  if (c == null) return const FrameInfo(null, CaptureHint.missing);
  if (c.any((p) => p < .012 || p > .988)) {
    return FrameInfo(c, CaptureHint.clipped);
  }
  var twiceArea = 0.0;
  for (var i = 0; i < 8; i += 2) {
    final next = (i + 2) % 8;
    twiceArea += c[i] * c[next + 1] - c[i + 1] * c[next];
  }
  if (twiceArea.abs() < .40 || frame.width < 5 || frame.height < 5) {
    return FrameInfo(c, CaptureHint.distant);
  }

  const cells = 12, step = 8, side = cells * step;
  final ink = List.filled(cells * cells, 0.0);
  final fine = List.filled(24 * 24, 0.0);
  final highlights = List.filled(cells * cells, 0);
  final peaks = List.filled(cells * cells, 0);
  var peak = 0;
  final w = frame.width, h = frame.height, data = frame.data;
  var light = 0, energy = 0;
  for (var row = 0; row < side; row++) {
    final v = .055 + .89 * (row + .5) / side;
    final leftX = c[0] + v * (c[6] - c[0]);
    final leftY = c[1] + v * (c[7] - c[1]);
    final dx = c[2] + v * (c[4] - c[2]) - leftX;
    final dy = c[3] + v * (c[5] - c[3]) - leftY;
    for (var col = 0; col < side; col++) {
      final u = .055 + .89 * (col + .5) / side;
      final x = ((leftX + u * dx) * w).floor().clamp(1, w - 2);
      final y = ((leftY + u * dy) * h).floor().clamp(1, h - 2);
      final i = y * w + x;
      final pixel = data[i];
      final lap =
          4 * pixel - data[i - 1] - data[i + 1] - data[i - w] - data[i + w];
      light += pixel;
      energy += lap * lap;
      // Count dark strokes relative to their neighbours, ignoring weak noise.
      final cell = (row ~/ step) * cells + col ~/ step;
      if (lap < -24) {
        ink[cell] += 1;
        fine[(row ~/ 4) * 24 + col ~/ 4] += 1;
      }
      if (pixel >= 250) highlights[cell]++;
      peaks[cell] = math.max(peaks[cell], pixel);
      peak = math.max(peak, pixel);
    }
  }
  const count = side * side;
  if (light < 72 * count) return FrameInfo(c, CaptureHint.dark);
  // Some cameras use limited-range YUV where white clips at 235.
  // Only flag a local cluster surrounded by darker paper. A uniformly
  // white page and a broad shadow boundary must not block the shutter.
  if (peak >= 234) {
    final clipped = peak >= 250 ? 250 : 234;
    var bright = 0;
    for (var i = 0; i < peaks.length; i++) {
      if (peaks[i] >= clipped) bright++;
    }
    if (bright < cells * cells ~/ 3) {
      bool hot(int i) => clipped == 250
          ? highlights[i] >= 32
          : peaks[i] >= clipped && ink[i] <= 1;
      for (var y = 1; y < cells - 2; y++) {
        for (var x = 1; x < cells - 2; x++) {
          final i = y * cells + x;
          if (!hot(i) ||
              !hot(i + 1) ||
              !hot(i + cells) ||
              !hot(i + cells + 1)) {
            continue;
          }
          var darker = 0;
          for (final dy in [-3, 0, 3]) {
            for (final dx in [-3, 0, 3]) {
              if (x + dx < 0 ||
                  y + dy < 0 ||
                  x + dx >= cells ||
                  y + dy >= cells) {
                continue;
              }
              if (peaks[i + dy * cells + dx] <= clipped - 20) darker++;
            }
          }
          if (darker >= 4) return FrameInfo(c, CaptureHint.glare);
        }
      }
    }
  }
  if (energy < 18 * count) return FrameInfo(c, CaptureHint.blurred);
  return FrameInfo(c, CaptureHint.steady, [...ink, ...fine]);
}

/// Compare page layouts, allowing the camera's exposure and distance to vary.
bool similarPages(List<double> a, List<double> b) {
  if (a.isEmpty || a.length != b.length) return false;
  var aa = 0.0, bb = 0.0, ab = 0.0;
  for (var i = 0; i < math.min(144, a.length); i++) {
    aa += a[i] * a[i];
    bb += b[i] * b[i];
    ab += a[i] * b[i];
  }
  if (aa == 0 || bb == 0) return aa == bb;
  return ab >= .78 * math.sqrt(aa * bb);
}

/// Stability tolerates hand movement. Duplicate detection also checks
/// small areas for newly filled fields, signatures and changed text.
bool sameCapturedPage(List<double> a, List<double> b) {
  if (!similarPages(a, b)) return false;
  if (a.length <= 144) return true;
  var changed = 0, amount = 0.0, difference = 0.0;
  for (var i = 144; i < a.length; i++) {
    final delta = (a[i] - b[i]).abs();
    if (delta >= 4 && ++changed >= 4) return false;
    amount += a[i] + b[i];
    difference += delta;
  }
  return difference <= .16 * amount;
}

/// Only the automatic shutter uses this gate. Manual capture remains available
/// for forms with nearly identical layouts or pages with very little text.
class CaptureGate {
  static const _required = 7;
  FrameInfo? _anchor;
  List<double>? _last;
  int _stable = 0;

  double get progress => _stable / _required;

  void resetStability() {
    _anchor = null;
    _stable = 0;
  }

  void remember(List<double>? ink) {
    _last = ink;
    resetStability();
  }

  CaptureHint observe(FrameInfo frame) {
    if (frame.hint != CaptureHint.steady || frame.corners == null) {
      resetStability();
      return frame.hint;
    }
    if (_last != null && sameCapturedPage(_last!, frame.ink)) {
      resetStability();
      return CaptureHint.duplicate;
    }
    final anchor = _anchor;
    if (anchor == null ||
        !_stableCorners(anchor.corners!, frame.corners!) ||
        !similarPages(anchor.ink, frame.ink)) {
      _anchor = frame;
      _stable = 0;
    } else if (_stable < _required) {
      _stable++;
    }
    return _stable == _required ? CaptureHint.ready : CaptureHint.steady;
  }

  bool _stableCorners(List<double> a, List<double> b) {
    for (var i = 0; i < 8; i += 2) {
      final dx = a[i] - b[i], dy = a[i + 1] - b[i + 1];
      if (dx * dx + dy * dy >= .025 * .025) return false;
    }
    return true;
  }
}

/// The preview used for finding corners is too small to measure focus on
/// fine print. Compare short and long gradients inside the detected sheet
/// using the native Y plane. Skip inconclusive frames with too few edges.
bool defocusedText(
  Uint8List data,
  int width,
  int height,
  int stride,
  List<double> c,
) {
  if (width < 360 ||
      height < 360 ||
      stride < width ||
      data.length < (height - 1) * stride + width ||
      c.length != 8) {
    return false;
  }
  int edges = 0, crisp = 0;
  for (int row = 0; row < 88; row++) {
    final v = .09 + .82 * (row + .5) / 88;
    final left = c[0] + v * (c[6] - c[0]), top = c[1] + v * (c[7] - c[1]);
    final dx = c[2] + v * (c[4] - c[2]) - left,
        dy = c[3] + v * (c[5] - c[3]) - top;
    for (int col = 0; col < 88; col++) {
      final u = .09 + .82 * (col + .5) / 88;
      final x = ((left + u * dx) * width).floor().clamp(4, width - 5);
      final y = ((top + u * dy) * height).floor().clamp(4, height - 5);
      final i = y * stride + x;
      final across = (data[i - 4] - data[i + 4]).abs();
      final down = (data[i - stride * 4] - data[i + stride * 4]).abs();
      final wide = math.max(across, down);
      if (wide < 32) continue;
      edges++;
      final d = across > down ? 1 : stride;
      final fine = (data[i - d] - data[i + d]).abs();
      if (fine >= 22 && fine * 2 >= wide) crisp++;
    }
  }
  return edges >= 64 && crisp * 10 < edges;
}
