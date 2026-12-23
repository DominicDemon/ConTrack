import 'dart:math' as math;
import 'dart:typed_data';
import 'paper_detector.dart';

/// On warm or brightly lit desks a white receipt may have the same luminance
/// as the wood. Use a second, colour-sensitive mask only for the still image.
GrayFrame paperContrast(Uint8List rgba, int w, int h) {
  final values = Uint8List(w * h);
  for (int i = 0; i < values.length; i++) {
    final r = rgba[4 * i], g = rgba[4 * i + 1], b = rgba[4 * i + 2];
    final low = math.min(r, math.min(g, b)), high = math.max(r, math.max(g, b));
    values[i] = math.max(0, low - ((high - low) ~/ 2));
  }
  return GrayFrame(values, w, h);
}

typedef _Line = ({double slope, double intercept, double strength});

/// Fit a side to the silhouette, ignoring cropped runs, curled corners,
/// small tabs and outliers. Coordinates are swapped for vertical sides.
_Line? _fit(List<int> edge, int extent, int radius) {
  final points = <int>[];
  int span = 0;
  for (int i = 0; i < edge.length; i++) {
    final value = edge[i];
    if (value < 0 || value >= extent) continue;
    span++;
    if (value > 1 && value < extent - 2) points.add(i);
  }
  if (points.length < math.max(20, span * .29)) return null;
  final step = math.max(1, points.length ~/ 30);
  double best = 0, slope = 0, offset = 0;
  for (int a = 0; a < points.length; a += step) {
    final i = points[a];
    for (int b = a + step; b < points.length; b += step) {
      final j = points[b];
      if (j - i < .21 * span) continue;
      final m = (edge[j] - edge[i]) / (j - i);
      if (m.abs() > 1.05) continue;
      final k = edge[i] - m * i;
      double score = 0;
      for (int n = 0; n < points.length; n += step) {
        final x = points[n], err = (edge[x] - m * x - k).abs();
        if (err <= radius) score += 1 - .45 * err / radius;
      }
      if (score > best) {
        best = score;
        slope = m;
        offset = k;
      }
    }
  }
  double sx = 0, sy = 0, sxx = 0, sxy = 0;
  int n = 0;
  for (final x in points) {
    final y = edge[x];
    if ((y - slope * x - offset).abs() > radius) continue;
    sx += x;
    sy += y;
    sxx += x * x;
    sxy += x * y;
    n++;
  }
  if (n < math.max(18, span * .27) || n < points.length * .43) return null;
  final m = (n * sxy - sx * sy) / (n * sxx - sx * sx);
  return (slope: m, intercept: (sy - m * sx) / n, strength: n / span);
}

/// When a curled corner touches another light object, verify each end
/// using the first sustained run of pixels on both slanted sides.
_Line _limitEnd(
  _Line edge,
  _Line left,
  _Line right,
  List<int> lo,
  List<int> hi,
  int width,
  int radius,
  bool top,
) {
  final h = lo.length;
  double adjust(_Line line, List<int> trace) {
    final predicted =
        (edge.intercept + edge.slope * line.intercept) /
        (1 - edge.slope * line.slope);
    final x = line.intercept + predicted * line.slope;
    if (x <= radius || x >= width - radius) return predicted;
    int run = 0;
    for (int i = 0; i < h; i++) {
      final y = top ? i : h - 1 - i;
      final expected = line.intercept + line.slope * y;
      if (trace[y] > 1 &&
          trace[y] < width - 2 &&
          (trace[y] - expected).abs() <= radius) {
        if (++run >= 4) {
          final tip = top ? y - 3 : y + 3;
          if ((predicted - tip).abs() < 2 * radius) return predicted;
          return (tip + (top ? -radius : radius)).toDouble();
        }
      } else {
        run = 0;
      }
    }
    return predicted;
  }

  final y1 = adjust(left, lo), y2 = adjust(right, hi);
  final x1 = left.intercept + y1 * left.slope,
      x2 = right.intercept + y2 * right.slope;
  if (x2 - x1 < .25 * width) return edge;
  final slope = (y2 - y1) / (x2 - x1);
  if (slope.abs() > .8) return edge;
  return (slope: slope, intercept: y1 - slope * x1, strength: edge.strength);
}

/// Find a printed sheet even if it isn't the largest light object or one
/// corner falls just outside the frame. Refuse missing or ambiguous sides.
List<double>? printedSheet(GrayFrame frame) {
  final w = frame.width, h = frame.height, src = frame.data;
  final size = w * h;
  if (w < 80 || h < 80 || src.length < size) return null;
  final mask = Uint8List(size), hist = Int32List(256);
  for (int y = 1; y < h - 1; y++) {
    for (int x = 1; x < w - 1; x++) {
      final i = y * w + x;
      final v =
          (src[i] * 2 + src[i - 1] + src[i + 1] + src[i - w] + src[i + w]) ~/ 6;
      mask[i] = v;
      hist[v]++;
    }
  }
  int white = 255, count = 0;
  while (white > 0 && (count += hist[white]) < size * .15) {
    white--;
  }
  if (white < 78) return null;
  final visited = Uint8List(size), queue = Int32List(size);
  final radius = (math.min(w, h) ~/ 80).clamp(2, 7);
  List<double>? best;
  double topScore = 0;
  int pass = 0;
  for (final ratio in [.90, .76, .61]) {
    final cutoff = (white * ratio).round();
    pass++;
    for (int i = w + 1; i < size - w; i++) {
      if (mask[i] < cutoff || visited[i] == pass) continue;
      int length = 1;
      queue[0] = i;
      visited[i] = pass;
      // The one-pixel outer rim is zero, so every queued pixel is interior.
      for (int j = 0; j < length; j++) {
        final v = queue[j];
        for (int d = 0; d < 4; d++) {
          final next =
              v +
              (d == 0
                  ? 1
                  : d == 1
                  ? -1
                  : d == 2
                  ? w
                  : -w);
          if (mask[next] < cutoff || visited[next] == pass) continue;
          visited[next] = pass;
          queue[length++] = next;
        }
      }
      if (length < size * .078 || length > size * .88) continue;
      final left = List.filled(h, w), right = List.filled(h, -1);
      final top = List.filled(w, h), bottom = List.filled(w, -1);
      for (int j = 0; j < length; j++) {
        final x = queue[j] % w, y = queue[j] ~/ w;
        left[y] = math.min(x, left[y]);
        right[y] = math.max(x, right[y]);
        top[x] = math.min(y, top[x]);
        bottom[x] = math.max(y, bottom[x]);
      }
      final l = _fit(left, w, radius), r = _fit(right, w, radius);
      if (l == null || r == null) continue;
      final upper = _fit(top, h, radius), lower = _fit(bottom, h, radius);
      if (upper == null || lower == null) continue;
      final t = _limitEnd(upper, l, r, left, right, w, radius, true);
      final b = _limitEnd(lower, l, r, left, right, w, radius, false);
      final support = l.strength + r.strength + t.strength + b.strength;
      if (support < 2.05) continue;
      final c = <double>[];
      bool valid = true;
      int clipped = 0;
      for (final (side, end) in [(l, t), (r, t), (r, b), (l, b)]) {
        final denominator = 1 - side.slope * end.slope;
        if (denominator < .28) {
          valid = false;
          break;
        }
        final x = (side.intercept + side.slope * end.intercept) / denominator;
        final y = end.slope * x + end.intercept;
        if (x < -.13 * w || x > 1.13 * w || y < -.13 * h || y > 1.13 * h) {
          valid = false;
          break;
        }
        if (x < 0 || x >= w || y < 0 || y >= h) clipped++;
        c
          ..add(((x + .5) / w).clamp(0.0, 1.0))
          ..add(((y + .5) / h).clamp(0.0, 1.0));
      }
      if (!valid || clipped > 1) continue;
      double area = 0;
      for (int j = 0; j < 8; j += 2) {
        final k = (j + 2) % 8, m = (j + 4) % 8;
        area += c[j] * c[k + 1] - c[k] * c[j + 1];
        final turn =
            (c[k] - c[j]) * (c[m + 1] - c[k + 1]) -
            (c[k + 1] - c[j + 1]) * (c[m] - c[k]);
        if (turn <= .028) valid = false;
      }
      area *= .5;
      if (!valid ||
          area < .105 ||
          area > .92 ||
          length / (size * area) < .49 ||
          length / (size * area) > 1.42) {
        continue;
      }
      final cx = (c[0] + c[2] + c[4] + c[6]) / 4,
          cy = (c[1] + c[3] + c[5] + c[7]) / 4;
      if ((cx - .5).abs() > .32 || (cy - .5).abs() > .32) continue;
      // Count dispersed dark strokes well inside the fitted quadrilateral.
      // A bright desk, window or unprinted strip should not trigger a crop.
      int textured = 0, ink = 0, paper = 0;
      for (int v = 0; v < 48; v++) {
        final f = .075 + .85 * v / 47;
        final x0 = c[0] + f * (c[6] - c[0]), x1 = c[2] + f * (c[4] - c[2]);
        final y0 = c[1] + f * (c[7] - c[1]), y1 = c[3] + f * (c[5] - c[3]);
        int row = 0;
        for (int u = 0; u < 48; u++) {
          final s = .06 + .88 * u / 47;
          final x = ((x0 + s * (x1 - x0)) * w).floor().clamp(2, w - 3);
          final y = ((y0 + s * (y1 - y0)) * h).floor().clamp(2, h - 3);
          final p = y * w + x;
          if (mask[p] >= cutoff) paper++;
          if (src[p] < cutoff &&
              src[p - 2] +
                      src[p + 2] +
                      src[p - 2 * w] +
                      src[p + 2 * w] -
                      4 * src[p] >
                  85) {
            row++;
          }
        }
        if (row >= 2) textured++;
        ink += row;
      }
      if (textured < 5 || ink < 23 || ink > 750 || paper < 1150) continue;
      final score =
          area *
          support *
          (1 - (cx - .5).abs() - (cy - .5).abs()) *
          (1 + math.min(20, textured) / 40);
      if (score > topScore) {
        best = c;
        topScore = score;
      }
    }
  }
  return best;
}

/// Find the four paper boundaries from *local* contrast. On a pale desk
/// with uneven light a single global threshold can join the whole sheet
/// to its surroundings or split the sheet across the shadow.
List<double>? paperByLocalEdges(GrayFrame frame) {
  final w = frame.width, h = frame.height, src = frame.data;
  if (w < 96 || h < 96 || src.length < w * h) return null;
  final radius = (math.min(w, h) ~/ 115).clamp(2, 5);
  _Line? side(bool vertical, bool fromStart) {
    final length = vertical ? h : w, extent = vertical ? w : h;
    final sign = fromStart ? 1 : -1, step = vertical ? 1 : w;
    final trace = List<int>.filled(length, -1);
    final far = radius * 2 + 1;
    for (int t = 0; t < length; t++) {
      final origin = vertical ? t * w : t;
      // A sustained step toward lighter paper. Ignore short dark text
      // strokes and table lines, which return to white on the far side.
      int best = 0, last = extent;
      for (int d = far; d < extent * .66 && d < last; d++) {
        final x = fromStart ? d : extent - 1 - d, j = origin + x * step;
        final delta = sign * (src[j + step] - src[j - step]);
        if (delta < 5) continue;
        final inside = src[j + sign * radius * step],
            outside = src[j - sign * radius * step];
        final inner = src[j + sign * far * step],
            outer = src[j - sign * far * step];
        final rise = math.min(inside, inner) - math.max(outside, outer);
        if (inside < 85 ||
            rise < 9 ||
            (inside - inner).abs() > 16 ||
            (outside - outer).abs() > 20 ||
            delta < rise * .30) {
          continue;
        }
        final score = math.min(48, rise) + math.min(48, delta);
        if (score > best) {
          if (best == 0) last = d + radius;
          best = score.toInt();
          trace[t] = x;
        }
      }
    }
    return _fit(trace, extent, radius);
  }

  final l = side(true, true), r = side(true, false);
  if (l == null || r == null) return null;
  final t = side(false, true), b = side(false, false);
  if (t == null || b == null) return null;
  final corners = <double>[];
  for (final (side, end) in [(l, t), (r, t), (r, b), (l, b)]) {
    final det = 1 - side.slope * end.slope;
    if (det < .32) return null;
    final x = (side.intercept + side.slope * end.intercept) / det;
    final y = end.slope * x + end.intercept;
    if (x < 2 * radius ||
        x > w - 2 * radius - 1 ||
        y < 2 * radius ||
        y > h - 2 * radius - 1) {
      return null;
    }
    corners
      ..add((x + .5) / w)
      ..add((y + .5) / h);
  }
  // Recheck the actual span of every side. A patch of text or a glare
  // boundary must not stand in for a missing edge.
  double area = 0;
  for (int i = 0; i < 8; i += 2) {
    final next = (i + 2) % 8, after = (i + 4) % 8;
    final dx = corners[next] - corners[i],
        dy = corners[next + 1] - corners[i + 1];
    if (dx * (corners[after + 1] - corners[next + 1]) -
            dy * (corners[after] - corners[next]) <
        .04) {
      return null;
    }
    area += corners[i] * dy - corners[i + 1] * dx;
    final offset = [w, -1, -w, 1][i ~/ 2] * 2 * radius;
    int hits = 0;
    for (int k = 0; k < 32; k++) {
      final u = (k + .5) / 32;
      final x = ((corners[i] + dx * u) * w).floor(),
          y = ((corners[i + 1] + dy * u) * h).floor();
      final j = y * w + x;
      if (src[j + offset] - src[j - offset] >= 8) hits++;
    }
    if (hits < 21) return null;
  }
  if (area < .22 || area > 1.84) return null;
  // A plain bright patch is insufficient. Check for fine print over
  // several rows within the proposed page.
  int rows = 0, ink = 0;
  for (int i = 0; i < 48; i++) {
    final v = .07 + .86 * i / 47;
    int count = 0;
    for (int j = 0; j < 48; j++) {
      final u = .07 + .86 * j / 47;
      double at(int k) =>
          (1 - v) * ((1 - u) * corners[k] + u * corners[k + 2]) +
          v * ((1 - u) * corners[k + 6] + u * corners[k + 4]);
      final n = (at(1) * h).floor() * w + (at(0) * w).floor();
      if (src[n - 2] +
              src[n + 2] +
              src[n - w * 2] +
              src[n + w * 2] -
              4 * src[n] >
          86) {
        count++;
      }
    }
    if (count >= 2) rows++;
    ink += count;
  }
  return rows >= 5 && ink >= 22 && ink < 750 ? corners : null;
}
