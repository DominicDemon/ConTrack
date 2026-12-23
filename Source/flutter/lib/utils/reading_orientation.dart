import 'dart:math' as math;
import 'dart:typed_data';
import 'paper_detector.dart';

/// Clockwise quarter turns to make a page of Latin text readable.
/// Abstain on sparse, conflicting or directionally symmetric evidence.
int readingTurns(GrayFrame frame) {
  final w = frame.width, h = frame.height, src = frame.data;
  if (w < 120 || h < 120 || src.length < w * h) return 0;
  // Work in tiles: the baseline can change slope across a curved book.
  final nx = math.max(1, (w / 235).round()),
      ny = math.max(1, (h / 235).round());
  var hVote = 0.0, vVote = 0.0, hSum = 0.0, vSum = 0.0;
  for (int by = 0; by < ny; by++) {
    for (int bx = 0; bx < nx; bx++) {
      final x0 = 4 + (bx * (w - 8) / nx).round(),
          x1 = 4 + ((bx + 1) * (w - 8) / nx).round();
      final y0 = 4 + (by * (h - 8) / ny).round(),
          y1 = 4 + ((by + 1) * (h - 8) / ny).round();
      // Local contrast avoids treating uneven lighting as a line of text.
      final xs = <int>[], ys = <int>[];
      for (int y = y0; y < y1; y++) {
        for (int x = x0; x < x1; x++) {
          final i = y * w + x;
          final light =
              src[i - 4] + src[i + 4] + src[i - w * 4] + src[i + w * 4];
          if (light < 240 || light - src[i] * 4 < math.max(36, light ~/ 12)) {
            continue;
          }
          xs.add(x - x0);
          ys.add(y - y0);
        }
      }
      final area = (x1 - x0) * (y1 - y0);
      if (xs.length < area * .02 || xs.length > area * .32) continue;
      final a = _profile(xs, ys, x1 - x0, y1 - y0);
      final b = _profile(ys, xs, y1 - y0, x1 - x0);
      final vertical = b.score > a.score;
      final best = vertical ? b : a;
      final ratio = best.score / (vertical ? a.score : b.score);
      // Ignore ruling, borders, photos and a single title. Each usable tile
      // needs several text bands and a clear preference for one axis.
      if (ratio < 1.2 ||
          best.lines < 5 ||
          best.score < 1.25 ||
          best.score > 4.5) {
        continue;
      }
      final weight = math.min(ratio - 1, 1.0) * xs.length;
      if (vertical) {
        vVote += best.sign * weight;
        vSum += weight;
      } else {
        hVote += best.sign * weight;
        hSum += weight;
      }
    }
  }
  if (math.max(vSum, hSum) < 900) return 0;
  if (vSum > hSum * 1.6 && vVote.abs() > vSum * .04) return vVote > 0 ? 1 : 3;
  if (hSum > vSum * 1.6 && hVote < -hSum * .04) return 2;
  return 0;
}

({double score, double sign, int lines}) _profile(
  List<int> xs,
  List<int> ys,
  int w,
  int h,
) {
  // Project the candidate ink onto slanted rows; the best baseline
  // concentrates it into the fewest bins. Fixed point slope in 1/64 steps.
  final bins = Int32List(h + w + 2), best = Int32List(bins.length);
  int top = 0;
  for (int slope = -38; slope <= 38; slope++) {
    bins.fillRange(0, bins.length, 0);
    for (int i = 0; i < xs.length; i++) {
      final y = ys[i] + ((w * 64 + (xs[i] * 2 - w + 1) * slope + 64) >> 7);
      bins[y]++;
    }
    int score = 0;
    for (int i = 0; i < bins.length; i++) {
      score += bins[i] * bins[i];
    }
    if (score > top) {
      top = score;
      best.setAll(0, bins);
    }
  }
  // Latin text typically ends sharply at the baseline. Ascenders and
  // accents spread the top edge. Compare the two gradients over 3 rows
  // without having to recognise, store or replace any of the actual text.
  int falling = 0, rising = 0, lines = 0;
  final threshold = xs.length / h * 1.25;
  for (int i = 3; i < best.length - 3; i++) {
    if (best[i] > threshold && best[i - 1] <= threshold) lines++;
    final diff =
        best[i - 3] +
        best[i - 2] +
        best[i - 1] -
        best[i + 1] -
        best[i + 2] -
        best[i + 3];
    if (diff > 0) {
      falling += diff * diff;
    } else {
      rising += diff * diff;
    }
  }
  return (
    score: top * h / (xs.length * xs.length),
    sign: (falling - rising) / math.max(1, falling + rising),
    lines: lines,
  );
}
