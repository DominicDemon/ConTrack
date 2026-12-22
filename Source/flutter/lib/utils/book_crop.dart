import 'dart:math' as math;
import 'paper_detector.dart';

/// A close-up page can touch both sides of the photo. Otsu can then return
/// the lamp above the book, or connect a keyboard to the paper. Only trim
/// across the page when two long margins surround a textured middle.
List<double>? visiblePageBand(GrayFrame frame) {
  final w = frame.width, h = frame.height, data = frame.data;
  if (h < 1.2 * w || w < 100 || h < 180 || data.length < w * h) return null;
  const n = 32;
  final radius = (w ~/ 120).clamp(2, 7);
  final xs = List.generate(n, (i) => (w * (.08 + .84 * (i + .5) / n)).floor());
  final range = math.min(h ~/ 3, w);
  final lower = h - 1 - range;
  // Do not treat a uniform desk, a white rectangle or a shadow as text.
  var marked = 0;
  for (final x in xs) {
    int runs = 0, last = -10;
    for (int y = range; y < lower; y++) {
      final j = y * w + x;
      if (y - last > radius &&
          math.max(
                    math.min(data[j - radius], data[j + radius]),
                    math.min(data[j - radius * w], data[j + radius * w]),
                  ) -
                  data[j] >=
              14) {
        runs++;
        last = y;
      }
    }
    if (runs >= 5) marked++;
  }
  if (marked < n ~/ 3) return null;

  (double, double)? edge(int sign) {
    var best = 0.0;
    double? center;
    double slope = 0;
    final maxDelta = (w * .12).round();
    // Fit a near-horizontal line. Samples on the page must be relatively
    // flat for a few pixels beyond the transition; ignore individual letters.
    for (int delta = -maxDelta; delta <= maxDelta; delta += radius) {
      final offsets = [for (final x in xs) (delta * (x / w - .5)).round()];
      final minY = math.max(4 * radius, delta.abs() ~/ 2 + 2 * radius);
      for (int d = minY; d < range; d++) {
        final y = sign == 1 ? d : h - 1 - d;
        final step = sign * radius * w;
        var hits = 0;
        double sum = 0;
        for (int i = 0; i < n; i++) {
          final k = (y + offsets[i]) * w + xs[i];
          final inside = data[k + step], outside = data[k - step];
          final diff = (inside - outside).abs();
          if (inside < 68 ||
              diff < 16 ||
              (data[k + step * 3] - inside).abs() > math.max(12, diff * .42)) {
            continue;
          }
          hits++;
          sum += math.min(diff, 65);
        }
        if (hits >= n * .52 && sum > best) {
          best = sum;
          center = y.toDouble();
          slope = delta.toDouble();
        }
      }
    }
    if (center == null) return null;
    // Crop just inside the boundary, never at the first line of print.
    final y = center + sign * radius;
    return ((y - slope * .5) / h, (y + slope * .5) / h);
  }

  final top = edge(1), bottom = edge(-1);
  if (top == null || bottom == null) return null;
  if (math.min(bottom.$1 - top.$1, bottom.$2 - top.$2) < .46) return null;
  // A cut-off side has no reliable line. Keep it instead of guessing at
  // the margin. On the other side, fit only the narrow outer strip.
  (double, double) side(int sign) {
    final start = sign == 1 ? top.$1 : top.$2;
    final end = sign == 1 ? bottom.$1 : bottom.$2;
    final strip = (w * .10).floor();
    final limit = (w * .04).round();
    final fallback = sign == 1 ? 0.0 : 1.0;
    var best = 0;
    var a = fallback, b = fallback;
    for (int left = radius; left < strip; left++) {
      for (int right = radius; right < strip; right++) {
        if ((left - right).abs() > limit) continue;
        int score = 0, count = 0;
        for (int i = 0; i < n; i++) {
          final t = (i + .5) / n;
          final y = ((start + (end - start) * t) * h).floor();
          final d = (left + (right - left) * t).round();
          final x = sign == 1 ? d : w - 1 - d;
          final j = y * w + x, k = sign * radius;
          final inside = data[j + k];
          final delta = (inside - data[j - k]).abs();
          if (delta < 24 ||
              inside < 64 ||
              (inside - data[j + k * 2]).abs() > 14) {
            continue;
          }
          count++;
          score += math.min(65, delta);
        }
        if (count >= n * .6 && score > best) {
          best = score;
          a = fallback + sign * (left + radius) / w;
          b = fallback + sign * (right + radius) / w;
        }
      }
    }
    return (a, b);
  }

  final left = side(1), right = side(-1);
  return [
    left.$1,
    top.$1,
    right.$1,
    top.$2,
    right.$2,
    bottom.$2,
    left.$2,
    bottom.$1,
  ];
}
