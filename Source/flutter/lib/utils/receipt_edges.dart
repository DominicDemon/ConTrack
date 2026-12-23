import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;

/// A cylindrical curl can leave a bowed band of desk inside a four-point
/// crop. Follow the transition from a warm desk into pale paper before white
/// balance removes that cue. Only trace from the very outside of the image.
img.Image flattenReceiptEdges(img.Image source) {
  final w = source.width, h = source.height;
  if (w < 150 || h < 160 || w > h * 2 || h > w * 3) return source;
  final rgb = source.getBytes(order: img.ChannelOrder.rgb);
  final depth = math.min(h * .17, w * .2).round();
  List<double>? trace(bool top) {
    final raw = List<int>.filled(w, 0);
    int found = 0, first = w, last = -1;
    final step = top ? 3 * w : -3 * w;
    for (int x = 0; x < w; x++) {
      final start = 3 * (x + (top ? 0 : h - 1) * w);
      int warm = 0, pale = 0;
      for (int y = 0; y < depth; y++) {
        final j = start + step * y;
        final r = rgb[j], g = rgb[j + 1], b = rgb[j + 2];
        if (r > 80 && r - b > 45 && r > g && g > b && g - b > 12) {
          warm++;
          pale = 0;
        } else if (r > 112 && g > 105 && b > 88 && r - b < 38) {
          if (++pale < 3 || (warm == 0 && y < depth ~/ 12)) continue;
          final distance = y - 2;
          if (distance >= 3 && warm >= distance * .66) {
            raw[x] = distance;
            found++;
            first = math.min(x, first);
            last = x;
          }
          break;
        } else {
          // Tolerate a narrow mixed-colour transition after JPEG decoding.
          if (r < 70 || y - warm > depth ~/ 9) break;
          pale = 0;
        }
      }
    }
    // Do not treat a logo, stamp, signature or a straight coloured header
    // as a curved border. Require a wide, continuous, varying band.
    if (found < w * .42 || found < (last - first) * .62) return null;
    final sorted = raw.where((v) => v > 0).toList()..sort();
    if (sorted[found * 9 ~/ 10] - sorted[found ~/ 10] < math.max(4, w * .012)) {
      return null;
    }
    // Bridge small gaps in the colour mask before resampling. Reject any
    // abrupt jumps instead of shifting adjacent columns independently.
    final radius = (w ~/ 65).clamp(4, 32);
    final line = List<double>.filled(w, 0);
    final window = <int>[];
    for (int x = 0; x < w; x++) {
      window.clear();
      for (
        int j = math.max(0, x - radius);
        j <= math.min(w - 1, x + radius);
        j++
      ) {
        window.add(raw[j]);
      }
      window.sort();
      line[x] = window[window.length ~/ 2].toDouble();
    }
    // A raised corner may touch a pale object before the desk starts.
    // Taper only short missing ends back to the original crop corner.
    if (first > 0 && first < w * .10) {
      for (int x = 0; x < first; x++) {
        line[x] = line[first] * x / first;
      }
    }
    if (last < w - 1 && last > w * .90) {
      for (int x = last + 1; x < w; x++) {
        line[x] = line[last] * (w - 1 - x) / (w - 1 - last);
      }
    }
    for (int x = 1; x < w; x++) {
      line[x] = math.min(line[x], line[x - 1] + .95);
    }
    for (int x = w - 2; x >= 0; x--) {
      line[x] = math.min(line[x], line[x + 1] + .95);
    }
    final result = List<double>.filled(w, 0);
    for (int x = 0; x < w; x++) {
      double sum = 0;
      for (int j = -radius; j <= radius; j++) {
        sum += line[(x + j).clamp(0, w - 1)];
      }
      result[x] = sum / (2 * radius + 1);
      if (raw[x] > 0 && result[x] - raw[x] > radius) return null;
      if (raw[x] == 0) {
        final start = 3 * (x + (top ? 0 : h - 1) * w);
        for (int y = 0; y < result[x] - 2; y++) {
          final k = start + step * y;
          if (rgb[k] < 60 && rgb[k + 1] < 60 && rgb[k + 2] < 60) return null;
        }
      }
    }
    return result;
  }

  final upper = trace(true), lower = trace(false);
  if (upper == null && lower == null) return source;
  final heights = [
    for (int x = 0; x < w; x++) h - (upper?[x] ?? 0) - (lower?[x] ?? 0),
  ]..sort();
  final height = heights[w ~/ 2].round();
  final out = Uint8List(w * height * 3);
  for (int x = 0; x < w; x++) {
    final top = upper?[x] ?? 0;
    final scale = (h - 1 - top - (lower?[x] ?? 0)) / (height - 1);
    for (int y = 0; y < height; y++) {
      final pos = (top + y * scale).clamp(0.0, h - 1.0);
      final j = pos.floor(), fraction = pos - j;
      final a = 3 * (j * w + x), b = j >= h - 1 ? a : a + 3 * w;
      final dest = 3 * (y * w + x);
      for (int c = 0; c < 3; c++) {
        out[dest + c] = (rgb[a + c] * (1 - fraction) + rgb[b + c] * fraction)
            .round();
      }
    }
  }
  return img.Image.fromBytes(
    width: w,
    height: height,
    bytes: out.buffer,
    numChannels: 3,
    order: img.ChannelOrder.rgb,
  );
}
