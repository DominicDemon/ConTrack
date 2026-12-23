import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;

/// Estimate the unprinted paper in each tile. Keep all three channels so a
/// yellow lamp does not turn a document into a "colour photo".
class _Paper {
  final int cols, rows;
  final Float64List rgb;
  _Paper(this.cols, this.rows) : rgb = Float64List(cols * rows * 3);

  factory _Paper.measure(Uint8List data, int w, int h) {
    final side = (math.max(w, h) ~/ 95).clamp(12, 40);
    final grid = _Paper(math.max(1, w ~/ side), math.max(1, h ~/ side));
    final samples = List<int>.filled(64, 0);
    final whites = <int>[];
    for (int y = 0; y < grid.rows; y++) {
      for (int x = 0; x < grid.cols; x++) {
        // Sample the paper between strokes, without averaging the ink into it.
        for (int i = 0; i < 64; i++) {
          final sx = ((16 * x + 2 * (i % 8) + 1) * w) ~/ (16 * grid.cols);
          final sy = ((16 * y + 2 * (i ~/ 8) + 1) * h) ~/ (16 * grid.rows);
          final j = (sy * w + sx) * 3;
          final l = (data[j] + 2 * data[j + 1] + data[j + 2]) ~/ 4;
          samples[i] =
              (l << 24) | (data[j] << 16) | (data[j + 1] << 8) | data[j + 2];
        }
        samples.sort();
        final k = (y * grid.cols + x) * 3;
        for (int i = 44; i < 56; i++) {
          final p = samples[i];
          grid.rgb[k] += (p >> 16) & 255;
          grid.rgb[k + 1] += (p >> 8) & 255;
          grid.rgb[k + 2] += p & 255;
        }
        for (int c = 0; c < 3; c++) {
          grid.rgb[k + c] /= 12;
        }
        whites.add(samples[50] >> 24);
      }
    }
    whites.sort();
    // Bound the correction inside solid lettering, stamps and dark logos.
    // A small bright lamp outside the sheet must not set the minimum
    // illumination for the whole page.
    final floor = math.max(44.0, whites[whites.length * 3 ~/ 4] * .37);
    for (int k = 0; k < grid.rgb.length; k += 3) {
      // A dark tile is not a reliable estimate of the local illuminant.
      // Use neutral paper here so black ink does not acquire a colour cast.
      if (grid.rgb[k + 1] < floor) {
        grid.rgb[k] = grid.rgb[k + 1] = grid.rgb[k + 2] = floor;
        continue;
      }
      final g = grid.rgb[k + 1];
      grid.rgb[k] = grid.rgb[k].clamp(g * .78, g * 1.20);
      grid.rgb[k + 2] = grid.rgb[k + 2].clamp(g * .72, g * 1.22);
    }
    return grid;
  }

  // Interpolate between tile centres, rather than the top-left corners.
  void line(int y, int h, Float64List out) {
    final pos = ((y + .5) * rows / h - .5).clamp(0.0, rows - 1.0);
    final row = pos.floor(), mix = pos - row;
    final a = row * cols * 3, b = math.min(row + 1, rows - 1) * cols * 3;
    for (int i = 0; i < out.length; i++) {
      out[i] = rgb[a + i] + (rgb[b + i] - rgb[a + i]) * mix;
    }
  }
}

/// Normalize illumination, then reinforce narrow strokes without hard
/// thresholding. This is shared by the preview, PDF and OCR input.
img.Image enhanceDocument(img.Image input) {
  final src =
      input.numChannels == 3 &&
          input.format == img.Format.uint8 &&
          !input.hasPalette
      ? input
      : input.convert(numChannels: 3, format: img.Format.uint8);
  final w = src.width, h = src.height;
  final data = src.getBytes(order: img.ChannelOrder.rgb);
  final out = Uint8List(w * h * 3);
  final grid = _Paper.measure(data, w, h);
  final row = Float64List(grid.cols * 3);
  final column = Int32List(w), mix = Float64List(w);
  for (int x = 0; x < w; x++) {
    final u = ((x + .5) * grid.cols / w - .5).clamp(0.0, grid.cols - 1.0);
    column[x] = u.floor() * 3;
    mix[x] = u - u.floor();
  }
  for (int y = 0; y < h; y++) {
    grid.line(y, h, row);
    for (int x = 0; x < w; x++) {
      final i = (y * w + x) * 3;
      final a = column[x], b = math.min(a + 3, row.length - 3), t = mix[x];
      final pr = row[a] + (row[b] - row[a]) * t;
      final pg = row[a + 1] + (row[b + 1] - row[a + 1]) * t;
      final pb = row[a + 2] + (row[b + 2] - row[a + 2]) * t;
      final r = data[i] / pr, g = data[i + 1] / pg, blue = data[i + 2] / pb;
      final lum = (r + 2 * g + blue) * .25;
      final chroma =
          math.max(r, math.max(g, blue)) - math.min(r, math.min(g, blue));
      // Account for one-sided light changes at the edge of a phone shadow.
      // A dark stroke has lighter paper on BOTH sides, unlike a cast shadow.
      double detail = 0;
      if (x > 0 && y > 0 && x < w - 1 && y < h - 1) {
        final j = i + 1;
        // Near a crop boundary use the closest symmetric pair available.
        final dx = x == 1 || x == w - 2 ? 3 : 6;
        final dy = (y == 1 || y == h - 2 ? 3 : 6) * w;
        final horizontal = math.min(data[j - dx], data[j + dx]);
        final vertical = math.min(data[j - dy], data[j + dy]);
        detail = ((math.max(horizontal, vertical) - data[j]) / pg).clamp(
          0.0,
          .25,
        );
      }
      var ink = 1 - lum;
      if (ink > .06 && ink < .54 && detail < .04 && chroma < .09) {
        final cell = (y * grid.rows ~/ h) * grid.cols + (x * grid.cols ~/ w);
        final left = cell % grid.cols == 0 ? cell : cell - 1;
        final right = (cell + 1) % grid.cols == 0 ? cell : cell + 1;
        final top = cell < grid.cols ? cell : cell - grid.cols;
        final bottom = cell + grid.cols >= grid.rows * grid.cols
            ? cell
            : cell + grid.cols;
        final paper = grid.rgb;
        final near = math.min(
          math.min(paper[left * 3 + 1], paper[right * 3 + 1]),
          math.min(paper[top * 3 + 1], paper[bottom * 3 + 1]),
        );
        if (pg - near > 12 && (data[i + 1] - near).abs() < 10) {
          ink *= detail / .04;
        }
      }
      // Reinforce connected strokes while isolating sensor grain. A
      // neutral pixel must already contain some ink: don't grow black
      // halos into the white gap between a letter and its accent.
      var support = 0.0;
      if (ink > .015 &&
          ink < .65 &&
          chroma < .12 &&
          x > 0 &&
          x < w - 1 &&
          y > 0 &&
          y < h - 1) {
        final j = i + 1;
        final up = j - w * 3, down = j + w * 3;
        final horizontal = math.max(data[j - 3], data[j + 3]);
        final vertical = math.max(data[up], data[down]);
        final diag1 = math.max(data[up - 3], data[down + 3]);
        final diag2 = math.max(data[up + 3], data[down - 3]);
        final adjacent = math.min(
          math.min(horizontal, vertical),
          math.min(diag1, diag2),
        );
        support = ((1 - adjacent / pg - .035) * 7).clamp(0.0, 1.0);
        // Two close strokes can fall inside the wider two-pixel sample.
        // Check the immediate gap too, but only for connected ink.
        final across = math.max(
          math.min(data[up], data[down]),
          math.min(data[j - 3], data[j + 3]),
        );
        detail = math.max(
          detail,
          support * ((across - data[j]) / pg).clamp(0.0, .25),
        );
      }
      final weak = (1 - ink * 6).clamp(0.0, 1.0) * (1 - support);
      final density =
          ((ink - .018 - .040 * weak + .40 * math.max(0.0, detail - .02)) *
                  (1 + .55 * support))
              .clamp(0.0, 1.0);
      final gray = 255 * (1 - density) / (1 + 4.25 * density);
      var colorWeight = ((chroma - .045) / .12).clamp(0.0, 1.0);
      var saturation = 0.0;
      // Faded red strokes can be almost neutral after JPEG and resizing.
      // Require a red excess both in the source and relative to local paper.
      // Preserve neutral text crossing the mark, including black signatures.
      if (chroma < .25 &&
          lum > .15 &&
          lum < .98 &&
          data[i] - math.max(data[i + 1], data[i + 2]) >= 5) {
        final red = r - (g + blue) * .5;
        if (red > .016 &&
            r > g &&
            r > blue &&
            _hasRedNeighbours(data, w, h, x, y, pr, pg, pb)) {
          final confidence = ((red - .016) / .03).clamp(0.0, 1.0);
          colorWeight = math.max(colorWeight, confidence);
          // Expand existing channel differences, fading back to the normal
          // colour path for saturated ink. Never assign a replacement hue.
          saturation = confidence * ((.25 - chroma) * 9).clamp(0.0, 1.45);
        }
      }
      if (colorWeight == 0) {
        out[i] = out[i + 1] = out[i + 2] = gray.round();
      } else {
        for (int c = 0; c < 3; c++) {
          final channel = c == 0
              ? r
              : c == 1
              ? g
              : blue;
          final color =
              ((channel - .025) * 1.08 + saturation * (channel - r)).clamp(
                0.0,
                1.0,
              ) *
              255;
          out[i + c] = (gray + (color - gray) * colorWeight).round();
        }
      }
    }
  }
  _refinePrint(out, w, h);
  return img.Image.fromBytes(
    width: w,
    height: h,
    bytes: out.buffer,
    numChannels: 3,
    order: img.ChannelOrder.rgb,
  );
}

// Require neighbouring stroke pixels, including diagonal arcs. Use the
// centre's paper estimate so yellow illumination alone does not qualify.
bool _hasRedNeighbours(
  Uint8List data,
  int w,
  int h,
  int x,
  int y,
  double pr,
  double pg,
  double pb,
) {
  var count = 0;
  for (var row = math.max(0, y - 1); row <= math.min(h - 1, y + 1); row++) {
    for (var col = math.max(0, x - 1); col <= math.min(w - 1, x + 1); col++) {
      if (row == y && col == x) continue;
      final j = (row * w + col) * 3;
      final red = data[j] / pr;
      if (red > .15 &&
          red - math.max(data[j + 1] / pg, data[j + 2] / pb) > .03 &&
          ++count >= 2) {
        return true;
      }
    }
  }
  return false;
}

/// Separate the soft edges of print from grey grain left after white balance.
/// sum(ink²) / sum(ink) estimates the local stroke density without including
/// blank paper in the average. Use a sliding box so even a full-resolution
/// export needs only a few rows of scratch space.
void _refinePrint(Uint8List rgb, int w, int h) {
  final radius = (math.max(w, h) ~/ 140).clamp(6, 20);
  final span = radius * 2 + 1;
  final history = Uint8List(w * span);
  final sums = Int32List(w), squares = Int32List(w);
  for (int y = -radius; y < h; y++) {
    final next = y + radius;
    final slot = (next % span) * w;
    for (int x = 0; x < w; x++) {
      final old = history[slot + x];
      final ink = next < h ? 255 - rgb[(next * w + x) * 3 + 1] : 0;
      history[slot + x] = ink;
      sums[x] += ink - old;
      squares[x] += ink * ink - old * old;
    }
    if (y < 0) continue;
    final center = y % span * w;
    final above = (y + span - 1) % span * w;
    final below = (y + 1) % span * w;
    int sum = 0, square = 0;
    for (int x = -radius; x < w; x++) {
      final left = x - radius - 1, right = x + radius;
      if (right < w) {
        sum += sums[right];
        square += squares[right];
      }
      if (left >= 0) {
        sum -= sums[left];
        square -= squares[left];
      }
      if (x < 0 || sum == 0) continue;
      final i = (y * w + x) * 3;
      final g = rgb[i + 1];
      if (g == 255 || g == 0) continue;
      // Keep colour in ballpoint ink, stamps and highlights.
      final tint = math.max((rgb[i] - g).abs(), (rgb[i + 2] - g).abs());
      if (tint >= 16) continue;
      final stroke = (square / sum).clamp(95.0, 225.0);
      // Average part of the edge before the tone curve. Keep clean white
      // gaps open, even with a black stroke on either side of them.
      final original = 255 - g;
      var ink = original.toDouble();
      int support = 0;
      if (x > 0 && x + 1 < w && y > 0 && y + 1 < h) {
        final l = history[center + x - 1], r = history[center + x + 1];
        final u = history[above + x], d = history[below + x];
        // A small dark dot may be the only mark in a neighbourhood.
        // Smooth soft grey edges more than the centre of a printed dot.
        final smoothing = .36 - .26 * ((original - 120) / 68).clamp(0.0, 1.0);
        ink += ((l + r + u + d) * .25 - ink) * smoothing;
        // A faint pencil line beside bold print can be lighter than the
        // local threshold. Look for continuity through the centre pixel.
        support = math.max(
          math.max(math.min(l, r), math.min(u, d)),
          math.max(
            math.min(history[above + x - 1], history[below + x + 1]),
            math.min(history[above + x + 1], history[below + x - 1]),
          ),
        );
      }
      final amount = ((ink - .33 * stroke) / (.79 * stroke)).clamp(0.0, 1.0);
      final connected = math.min(original, support);
      final floor = connected * ((connected - 12) / 28).clamp(0.0, 1.0);
      final target = math.max(floor, 255 * amount * amount * (3 - 2 * amount));
      final delta = ((original - target) * .77 * (1 - tint / 16)).round();
      for (int c = 0; c < 3; c++) {
        rgb[i + c] = (rgb[i + c] + delta).clamp(0, 255);
      }
    }
  }
}
