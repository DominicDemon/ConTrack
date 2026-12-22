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
    final floor = math.max(52.0, whites[whites.length * 9 ~/ 10] * .43);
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
      if (x > 1 && y > 1 && x < w - 2 && y < h - 2) {
        final j = i + 1;
        final horizontal = math.min(data[j - 6], data[j + 6]);
        final vertical = math.min(data[j - w * 6], data[j + w * 6]);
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
      // A continuous tone curve preserves low-contrast type and pencil.
      final density = (ink - .018 + .46 * math.max(0.0, detail - .02)).clamp(
        0.0,
        1.0,
      );
      final gray = 255 * (1 - density) / (1 + 3.6 * density);
      final colorWeight = ((chroma - .045) / .12).clamp(0.0, 1.0);
      if (colorWeight == 0) {
        out[i] = out[i + 1] = out[i + 2] = gray.round();
      } else {
        for (int c = 0; c < 3; c++) {
          final channel = c == 0
              ? r
              : c == 1
              ? g
              : blue;
          final color = ((channel - .025) * 1.08).clamp(0.0, 1.0) * 255;
          out[i + c] = (gray + (color - gray) * colorWeight).round();
        }
      }
    }
  }
  return img.Image.fromBytes(
    width: w,
    height: h,
    bytes: out.buffer,
    numChannels: 3,
    order: img.ChannelOrder.rgb,
  );
}
