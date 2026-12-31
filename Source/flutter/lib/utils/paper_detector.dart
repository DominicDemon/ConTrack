import 'dart:typed_data';

/// A small grey picture: one byte of brightness (0–255) per pixel, row by row.
class GrayFrame {
  final Uint8List data;
  final int width, height;
  const GrayFrame(this.data, this.width, this.height);
}

/// Finds a sheet of paper in a small grey picture: the paper is the largest bright area that stands out from a darker
/// background (a desk, a table). Returns its corners as top left, top right, bottom right, bottom left, each x, y from 0
/// to 1, or null when no sheet stands out clearly. Fast enough for camera frames about 160 pixels wide.
List<double>? detectPaper(GrayFrame frame) {
  final w = frame.width, h = frame.height, n = w * h;
  if (w < 16 || h < 16 || frame.data.length < n) return null;
  final src = frame.data;

  // A light blur, so print and paper grain do not break the paper apart.
  final gray = Uint8List(n);
  for (var y = 0; y < h; y++) {
    final y0 = y > 0 ? y - 1 : y, y1 = y < h - 1 ? y + 1 : y;
    for (var x = 0; x < w; x++) {
      final x0 = x > 0 ? x - 1 : x, x1 = x < w - 1 ? x + 1 : x;
      gray[y * w + x] =
          (src[y0 * w + x0] +
              src[y0 * w + x] +
              src[y0 * w + x1] +
              src[y * w + x0] +
              src[y * w + x] +
              src[y * w + x1] +
              src[y1 * w + x0] +
              src[y1 * w + x] +
              src[y1 * w + x1]) ~/
          9;
    }
  }

  // Otsu: the brightness that best splits the picture into a dark and a bright part.
  final histogram = List<int>.filled(256, 0);
  for (var i = 0; i < n; i++) {
    histogram[gray[i]]++;
  }
  var sum = 0.0;
  for (var i = 0; i < 256; i++) {
    sum += i * histogram[i];
  }
  var sumDark = 0.0, dark = 0, best = 0.0, threshold = 127;
  for (var t = 0; t < 256; t++) {
    dark += histogram[t];
    if (dark == 0) continue;
    final bright = n - dark;
    if (bright == 0) break;
    sumDark += t * histogram[t];
    final meanDark = sumDark / dark, meanBright = (sum - sumDark) / bright;
    final between =
        dark * bright * (meanDark - meanBright) * (meanDark - meanBright);
    if (between > best) {
      best = between;
      threshold = t;
    }
  }
  // Too little contrast between paper and background to tell them apart.
  final meanAll = sum / n;
  var spread = 0.0;
  for (var i = 0; i < 256; i++) {
    spread += histogram[i] * (i - meanAll) * (i - meanAll);
  }
  // White paper on a light desk may have only 12–20 levels of
  // contrast. In that range require support on all four sides below.
  final lowContrast = spread / n < 120;
  if (spread / n < 25) return null;

  // The largest connected bright area.
  final labels = Int32List(n);
  final stack = Int32List(n);
  var bestLabel = 0, bestSize = 0, label = 0;
  for (var start = 0; start < n; start++) {
    if (labels[start] != 0 || gray[start] <= threshold) continue;
    label++;
    var size = 0, top = 0;
    stack[top++] = start;
    labels[start] = label;
    while (top > 0) {
      final p = stack[--top];
      size++;
      final x = p % w, y = p ~/ w;
      if (x > 0) {
        final q = p - 1;
        if (labels[q] == 0 && gray[q] > threshold) {
          labels[q] = label;
          stack[top++] = q;
        }
      }
      if (x < w - 1) {
        final q = p + 1;
        if (labels[q] == 0 && gray[q] > threshold) {
          labels[q] = label;
          stack[top++] = q;
        }
      }
      if (y > 0) {
        final q = p - w;
        if (labels[q] == 0 && gray[q] > threshold) {
          labels[q] = label;
          stack[top++] = q;
        }
      }
      if (y < h - 1) {
        final q = p + w;
        if (labels[q] == 0 && gray[q] > threshold) {
          labels[q] = label;
          stack[top++] = q;
        }
      }
    }
    if (size > bestSize) {
      bestSize = size;
      bestLabel = label;
    }
  }
  if (bestSize < n * 0.08 || bestSize > n * 0.985) return null;

  // Its corners: the points furthest towards each corner of the picture.
  var tl = -1, tr = -1, br = -1, bl = -1;
  var tlv = 1 << 30, trv = -(1 << 30), brv = -(1 << 30), blv = -(1 << 30);
  for (var p = 0; p < n; p++) {
    if (labels[p] != bestLabel) continue;
    final x = p % w, y = p ~/ w;
    if (x + y < tlv) {
      tlv = x + y;
      tl = p;
    }
    if (x + y > brv) {
      brv = x + y;
      br = p;
    }
    if (x - y > trv) {
      trv = x - y;
      tr = p;
    }
    if (y - x > blv) {
      blv = y - x;
      bl = p;
    }
  }
  final points = [
    tl,
    tr,
    br,
    bl,
  ].map((p) => [(p % w + 0.5) / w, (p ~/ w + 0.5) / h]).toList();

  // A sheet: a convex four-sided shape that the bright area mostly fills.
  double cross(List<double> o, List<double> a, List<double> b) =>
      (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
  for (var i = 0; i < 4; i++) {
    if (cross(points[i], points[(i + 1) % 4], points[(i + 2) % 4]) <= 0) {
      return null;
    }
  }
  var area = 0.0;
  for (var i = 0; i < 4; i++) {
    final a = points[i], b = points[(i + 1) % 4];
    area += a[0] * b[1] - b[0] * a[1];
  }
  area = area.abs() / 2;
  final filled = bestSize / n;
  if (area < 0.08 || filled / area < 0.55) return null;
  if (lowContrast) {
    if (filled / area < .82) return null;
    for (var i = 0; i < 4; i++) {
      final a = points[i], b = points[(i + 1) % 4];
      final dx = (b[0] - a[0]) * w, dy = (b[1] - a[1]) * h;
      final size = dx.abs() > dy.abs() ? dx.abs() : dy.abs();
      if (size < 12) return null;
      var hits = 0;
      for (var j = 1; j < 10; j++) {
        final x = (a[0] * w + dx * j / 10).floor();
        final y = (a[1] * h + dy * j / 10).floor();
        if (x < 4 || y < 4 || x >= w - 4 || y >= h - 4) continue;
        final delta = (4 * dx / size).round() * w - (4 * dy / size).round();
        if (gray[y * w + x + delta] - gray[y * w + x - delta] >= 10) hits++;
      }
      if (hits < 6) return null;
    }
  }
  return [for (final p in points) ...p];
}

/// A grey picture from RGBA pixels (as a decoded image gives them).
GrayFrame grayFromRgba(Uint8List rgba, int width, int height) {
  final out = Uint8List(width * height);
  for (var i = 0, j = 0; i < out.length; i++, j += 4) {
    out[i] = (rgba[j] * 77 + rgba[j + 1] * 150 + rgba[j + 2] * 29) >> 8;
  }
  return GrayFrame(out, width, height);
}
