import 'dart:math' as math;
import 'dart:typed_data';

import 'package:image/image.dart' as img;

/// Model small, consistent offsets of printed lines across the page.
/// Slope and bow are fractions of the width of the upright sheet.
class TextAlignment {
  final bool sideways;
  final double slope, bow;
  const TextAlignment({this.sideways = false, this.slope = 0, this.bow = 0});

  double offset(double x) => slope * (x - .5) + bow * (4 * x * (1 - x) - .5);
}

TextAlignment estimateTextAlignment(
  img.Image input, {
  bool allowQuarterTurn = true,
}) {
  final longSide = math.max(input.width, input.height);
  if (math.min(input.width, input.height) < 80 ||
      math.min(input.width, input.height) * 6 < longSide) {
    return const TextAlignment();
  }
  final sample = longSide <= 420
      ? input
      : img.copyResize(
          input,
          width: input.width >= input.height ? 420 : null,
          height: input.height > input.width ? 420 : null,
          interpolation: img.Interpolation.average,
        );
  final w = sample.width, h = sample.height;
  final pixels = Uint8List(w * h);
  for (final p in sample) {
    pixels[p.y * w + p.x] = (p.luminanceNormalized * 255).round().clamp(0, 255);
  }
  final rows = List.filled(h, 0), cols = List.filled(w, 0);
  final points = <(int, int)>[];
  for (var y = h ~/ 20; y < h - h ~/ 20; y++) {
    for (var x = w ~/ 20; x < w - w ~/ 20; x++) {
      final i = y * w + x;
      if (pixels[i - 3] +
              pixels[i + 3] +
              pixels[i - 3 * w] +
              pixels[i + 3 * w] -
              4 * pixels[i] <
          100) {
        continue;
      }
      points.add((x, y));
      rows[y]++;
      cols[x]++;
    }
  }
  if (points.length < math.max(140, w * h * .004) ||
      points.length > w * h * .26) {
    return const TextAlignment();
  }
  double concentration(List<int> bins) =>
      bins.fold<int>(0, (s, v) => s + v * v) *
      bins.length /
      (points.length * points.length);
  int lines(List<int> bins, int across) {
    var runs = 0, active = false;
    for (final v in bins) {
      if (v > across * .16 && !active) runs++;
      active = v > across * .16;
    }
    return runs;
  }

  final horizontal = concentration(rows), vertical = concentration(cols);
  // Rows alone cannot distinguish 90 from 270 degrees. Use a clockwise
  // turn for landscape pages only, and always respect user rotation after it.
  final turn =
      allowQuarterTurn &&
      w > h &&
      vertical > 2.1 &&
      vertical > horizontal * 1.65 &&
      lines(cols, h) >= 5;
  final width = turn ? h : w, height = turn ? w : h;
  final upright = TextAlignment(sideways: turn);
  final columns = List.generate(width, (_) => <int>[]);
  for (final (x, y) in points) {
    if (turn) {
      columns[h - 1 - y].add(x);
    } else {
      columns[x].add(y);
    }
  }

  // Maximize the concentration of ink into rows. Require several distinct
  // lines and an improvement over the original to avoid bending stamps.
  // Bound every tested shift, including the strongest curl at an edge.
  final pad = (width * .14).ceil() + 2;
  final bins = Int32List(height + pad * 2);
  var best = upright, bestScore = 0;
  int score(TextAlignment model) {
    bins.fillRange(0, bins.length, 0);
    for (var x = 0; x < width; x++) {
      final shift = pad - (width * model.offset(x / (width - 1))).round();
      for (final y in columns[x]) {
        bins[y + shift]++;
      }
    }
    return bins.fold<int>(0, (s, v) => s + v * v);
  }

  final baseline = score(upright);
  bestScore = baseline;
  // A curled receipt can have a much larger arch than a flat contract.
  // Search coarsely first, then refine only around the strongest alignment.
  void search(int slope, int bow, int range, int step) {
    for (int t = slope - range; t <= slope + range; t += step) {
      for (int b = bow - range; b <= bow + range; b += step) {
        if (t.abs() > 14 || b.abs() > 14) continue;
        final trial = TextAlignment(
          sideways: turn,
          slope: t * .01,
          bow: b * .01,
        );
        final strength = score(trial);
        if (strength > bestScore) {
          best = trial;
          bestScore = strength;
        }
      }
    }
  }

  search(0, 0, 12, 3);
  search((best.slope * 100).round(), (best.bow * 100).round(), 2, 1);
  if (bestScore < baseline * 1.22) return upright;
  score(best);
  if (lines(bins, width) < 5) return upright;
  return best;
}

img.Image alignText(img.Image source, {bool allowQuarterTurn = true}) {
  final model = estimateTextAlignment(
    source,
    allowQuarterTurn: allowQuarterTurn,
  );
  final page = model.sideways ? img.copyRotate(source, angle: 90) : source;
  if (model.slope == 0 && model.bow == 0) return page;
  final w = page.width, h = page.height;
  final offsets = List<double>.generate(
    w,
    (x) => w * model.offset(x / (w - 1)),
  );
  final top = offsets.reduce(math.max).ceil(),
      bottom = (-offsets.reduce(math.min)).ceil();
  // Expand onto white paper instead of clipping marginal notes or signatures.
  final result = img.Image(width: w, height: h + top + bottom)
    ..clear(img.ColorRgb8(255, 255, 255));
  for (var x = 0; x < w; x++) {
    final shift = top - offsets[x], start = shift.floor(), mix = shift - start;
    for (var y = 0; y < h; y++) {
      final a = page.getPixel(x, y), b = y == 0 ? a : page.getPixel(x, y - 1);
      result.setPixelRgb(
        x,
        y + start,
        a.r + (b.r - a.r) * mix,
        a.g + (b.g - a.g) * mix,
        a.b + (b.b - a.b) * mix,
      );
    }
    if (mix > 0) result.setPixel(x, h + start, page.getPixel(x, h - 1));
  }
  return result;
}
