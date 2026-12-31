import 'dart:math' as math;
import 'dart:typed_data';

import 'package:image/image.dart' as img;

enum PageWarning {
  dark('Thiếu sáng', 'Tăng ánh sáng rồi chụp lại để thấy rõ chữ.'),
  blank('Ít chữ', 'Trang gần như trống. Kiểm tra lại chữ ký hoặc nét mờ.'),
  blur(
    'Có thể mờ',
    'Phóng to kiểm tra chữ nhỏ. Nếu mờ, giữ chắc máy và chụp lại.',
  ),
  glare('Có vùng lóa', 'Kiểm tra vùng sáng trắng. Thử đổi góc chiếu sáng.'),
  edge('Sát mép', 'Chữ sát mép ảnh. Kiểm tra lại khung cắt.');

  final String label, advice;
  const PageWarning(this.label, this.advice);
}

class PageQuality {
  final PageWarning? warning;
  final Uint16List strokes;
  const PageQuality(this.warning, this.strokes);

  // Compare small regions, not just overall line density. A changed field
  // on a preprinted form should be enough to keep both pages.
  bool resembles(PageQuality other) {
    if (strokes.length != other.strokes.length) return false;
    var mismatch = 0, total = 0;
    for (var i = 0; i < strokes.length; i++) {
      final a = strokes[i], b = other.strokes[i];
      final delta = (a - b).abs();
      if (delta > 12 && delta * 2 > math.max(a, b)) return false;
      mismatch += delta;
      total += a + b;
    }
    return total >= 180 && mismatch * 25 <= total;
  }
}

/// Inspect the cropped pixels before filters can hide blur or change exposure.
/// A warning is advisory, including for blank backs and signature-only pages.
PageQuality inspectPage(img.Image image) {
  final small = math.max(image.width, image.height) <= 512
      ? image
      : img.copyResize(
          image,
          width: image.width >= image.height ? 512 : null,
          height: image.height > image.width ? 512 : null,
          interpolation: img.Interpolation.average,
        );
  final w = small.width, h = small.height;
  final gray = Uint8List(w * h);
  final strokes = Uint16List(32 * 32);
  final bright = Uint32List(100),
      light = Uint32List(100),
      count = Uint32List(100);
  var total = 0;
  for (final p in small) {
    final i = (p.y * 10 ~/ h) * 10 + p.x * 10 ~/ w;
    final v = (p.luminanceNormalized * 255).round().clamp(0, 255);
    gray[p.y * w + p.x] = v;
    total += v;
    count[i]++;
    light[i] += v;
    if (v >= 250) bright[i]++;
  }
  PageQuality result(PageWarning? warning) => PageQuality(warning, strokes);
  if (total < 82 * w * h) return result(PageWarning.dark);
  var ink = 0, sharp = 0, edge = 0, softEdges = 0;
  for (var y = 2; y < h - 2; y++) {
    for (var x = 2; x < w - 2; x++) {
      final i = y * w + x, v = gray[i];
      final close =
          gray[i - 1] + gray[i + 1] + gray[i - w] + gray[i + w] - 4 * v;
      final wide =
          gray[i - 2] + gray[i + 2] + gray[i - 2 * w] + gray[i + 2 * w] - 4 * v;
      // Defocus can erase the two-pixel contour while a line is still
      // visible at the scale of a character.
      if (y >= 6 &&
          y < h - 6 &&
          x >= 6 &&
          x < w - 6 &&
          math.max(
                    gray[i - 6 * w] + gray[i + 6 * w],
                    gray[i - 6] + gray[i + 6],
                  ) -
                  2 * v >
              32) {
        softEdges++;
      }
      if (wide < 36 && close < 36) continue;
      strokes[(y * 32 ~/ h) * 32 + x * 32 ~/ w]++;
      ink++;
      if (close > 50 && close * 2 >= wide) sharp++;
      if (x < w * .016 || x >= w * .984 || y < h * .016 || y >= h * .984) {
        edge++;
      }
    }
  }
  for (var i = 11; i < 89; i++) {
    if (i % 10 == 0 ||
        i % 10 == 9 ||
        count[i] < 25 ||
        bright[i] < .85 * count[i]) {
      continue;
    }
    var darker = 0;
    for (final j in [
      i - 11,
      i - 10,
      i - 9,
      i - 1,
      i + 1,
      i + 9,
      i + 10,
      i + 11,
    ]) {
      if (light[j] < 222 * count[j] && bright[j] < count[j] * .18) darker++;
    }
    if (darker >= 5) return result(PageWarning.glare);
  }
  if (ink < math.max(12, w * h * .0005)) {
    return result(
      softEdges > w * h * .005 ? PageWarning.blur : PageWarning.blank,
    );
  }
  if (sharp < ink * .085) return result(PageWarning.blur);
  if (edge > math.max(12, ink * .01)) return result(PageWarning.edge);
  return result(null);
}
