import 'dart:ffi' as ffi;
import 'dart:math' as math;
import 'dart:typed_data';
import 'package:ffi/ffi.dart';
import 'package:image/image.dart' as img;
import 'package:opencv_dart/opencv_dart.dart' as cv;
import 'paper_detector.dart';
import 'book_crop.dart';
import 'printed_sheet.dart';
import 'scan_capture.dart';

// Score four-sided outlines before straightening the chosen page with OpenCV.

/// Finds the paper by its edges (it works on a white desk too, where brightness alone cannot tell paper from desk), else by
/// brightness. Corners as [detectPaper] gives them. Safe to call in an isolate.
List<double>? findPaper(GrayFrame frame) {
  return printedSheet(frame) ?? paperByLocalEdges(frame) ?? _outline(frame);
}

List<double>? _outline(GrayFrame frame) {
  final found = _candidate(frame);
  // The viewfinder may show a clipped contour as guidance, but should
  // never apply that unreliable crop to the photo after capture.
  if (found != null &&
      found.every((v) => v > .012 && v < .988) &&
      pageScore(found, frame.width, frame.height) > .14) {
    return found;
  }
  return visiblePageBand(frame);
}

List<double>? _candidate(GrayFrame frame) {
  try {
    return _byEdges(frame) ?? detectPaper(frame);
  } catch (_) {
    return detectPaper(frame);
  }
}

List<double>? _byEdges(GrayFrame frame) {
  final w = frame.width, h = frame.height;
  final src = cv.Mat.fromList(
    h,
    w,
    cv.MatType.CV_8UC1,
    frame.data.sublist(0, w * h),
  );
  final blurred = cv.gaussianBlur(src, (5, 5), 0);
  // Edge thresholds from the picture's own brightness, so dim and bright rooms both work.
  final median = _median(frame.data, w * h);
  final edges = cv.canny(
    blurred,
    math.max(10, 0.66 * median),
    math.min(255, 1.33 * median + 20),
  );
  final kernel = cv.getStructuringElement(cv.MORPH_RECT, (3, 3));
  final joined = cv.dilate(edges, kernel, iterations: 2);
  final (contours, hierarchy) = cv.findContours(
    joined,
    cv.RETR_LIST,
    cv.CHAIN_APPROX_SIMPLE,
  );
  final frameArea = (w * h).toDouble();
  List<double>? best;
  var bestScore = 0.0;
  for (var i = 0; i < contours.length; i++) {
    final contour = contours[i];
    final area = cv.contourArea(contour);
    if (area < frameArea * 0.1) continue;
    final outline = cv.approxPolyDP(
      contour,
      0.02 * cv.arcLength(contour, true),
      true,
    );
    if (outline.length == 4 && cv.isContourConvex(outline)) {
      // Copy coordinates before disposing the native outline.
      final candidate = orderPageCorners([
        for (var j = 0; j < 4; j++) ...[
          (outline[j].x + .5) / w,
          (outline[j].y + .5) / h,
        ],
      ]);
      final score = pageScore(candidate, w, h);
      if (score > bestScore) {
        bestScore = score;
        best = candidate;
      }
    }
    outline.dispose();
  }
  for (final m in [src, blurred, edges, kernel, joined]) {
    m.dispose();
  }
  contours.dispose();
  hierarchy.dispose();
  return best;
}

/// A convex contour already has its four points in perimeter order. Preserve
/// that order even when a tilted page has two corners on the same diagonal.
List<double> orderPageCorners(List<double> points) {
  var first = 0;
  for (var i = 2; i < 8; i += 2) {
    if (points[i] + points[i + 1] < points[first] + points[first + 1]) {
      first = i;
    }
  }
  final cross =
      (points[2] - points[0]) * (points[5] - points[1]) -
      (points[3] - points[1]) * (points[4] - points[0]);
  final direction = cross > 0 ? 2 : -2;
  return [
    for (var i = 0; i < 4; i++) ...[
      points[(first + i * direction) % 8],
      points[(first + i * direction) % 8 + 1],
    ],
  ];
}

/// Prefer a plausible page over a larger, narrow strip or a skewed corner
/// of a desk. Measure angles and lengths in pixels, not preview fractions.
double pageScore(List<double> c, int width, int height) {
  var twiceArea = 0.0, minSin = 1.0;
  final lengths = <double>[];
  for (var i = 0; i < 8; i += 2) {
    final j = (i + 2) % 8, k = (i + 4) % 8;
    twiceArea += c[i] * c[j + 1] - c[j] * c[i + 1];
    final dx = (c[j] - c[i]) * width, dy = (c[j + 1] - c[i + 1]) * height;
    final ex = (c[k] - c[j]) * width, ey = (c[k + 1] - c[j + 1]) * height;
    final length = math.sqrt(dx * dx + dy * dy);
    final product = length * math.sqrt(ex * ex + ey * ey);
    if (product == 0) return 0;
    lengths.add(length);
    minSin = math.min(minSin, (dx * ey - dy * ex) / product);
  }
  final area = twiceArea / 2;
  if (area < .10 || area >= .97 || minSin < .4) return 0;
  final a = lengths[0] + lengths[2], b = lengths[1] + lengths[3];
  final ratio = math.min(a, b) / math.max(a, b);
  return area * math.min(1.0, ratio / .5) * (.65 + .35 * minSin);
}

int _median(Uint8List data, int n) {
  final histogram = List<int>.filled(256, 0);
  for (var i = 0; i < n; i++) {
    histogram[data[i]]++;
  }
  var seen = 0;
  for (var v = 0; v < 256; v++) {
    seen += histogram[v];
    if (seen * 2 >= n) return v;
  }
  return 127;
}

// Homogeneous depth increments along the page's two axes. Use the same
// projective model for metric sizing and the software warp.
(double, double)? _perspectiveDepth(List<(double, double)> p) {
  final [a, b, c, d] = p;
  final dx1 = b.$1 - c.$1, dx2 = d.$1 - c.$1, dx3 = a.$1 - b.$1 + c.$1 - d.$1;
  final dy1 = b.$2 - c.$2, dy2 = d.$2 - c.$2, dy3 = a.$2 - b.$2 + c.$2 - d.$2;
  final det = dx1 * dy2 - dx2 * dy1;
  if (det.abs() < 1e-8) return null;
  final g = (dx3 * dy2 - dx2 * dy3) / det, h = (dx1 * dy3 - dx3 * dy1) / det;
  return (g, h);
}

/// Undo foreshortening as well as convergence. A homography receives the
/// target width and height: using the longest edges of a trapezoid there
/// would make a portrait page look wide when the camera leans forward.
/// Measure rays in original photo coordinates, before the bounding crop.
double? frontViewRatio(List<double> c, int width, int height, {int? focal35}) {
  if (c.length != 8 ||
      width < 2 ||
      height < 2 ||
      c.any((p) => !p.isFinite || p <= .005 || p >= .995)) {
    return null;
  }
  final p = [
    for (int i = 0; i < 8; i += 2)
      ((c[i] - .5) * (width - 1), (c[i + 1] - .5) * (height - 1)),
  ];
  final [a, b, _, d] = p;
  final depth = _perspectiveDepth(p);
  if (depth == null) return null;
  final (g, h) = depth;
  if (math.max(g.abs(), h.abs()) < .035 ||
      1 + g < .3 ||
      1 + h < .3 ||
      1 + g + h < .3) {
    return null;
  }
  // Up to a common scale, these are the two 3D sides of a rectangle:
  // (ux,uy,g*f) and (vx,vy,h*f). Use their orthogonality to infer f
  // only when both pairs of opposite edges visibly converge.
  final ux = (1 + g) * b.$1 - a.$1, uy = (1 + g) * b.$2 - a.$2;
  final vx = (1 + h) * d.$1 - a.$1, vy = (1 + h) * d.$2 - a.$2;
  final dot = ux * vx + uy * vy;
  final longest = math.max(width, height).toDouble();
  final diagonal = math.sqrt(width * width + height * height);
  // A typical phone main lens when JPEG metadata is absent and only
  // one vanishing point is finite. The metric ratio is then approximate.
  double f = longest * .82;
  if (focal35 != null && focal35 >= 12 && focal35 <= 120) {
    f = focal35 * diagonal / math.sqrt(36 * 36 + 24 * 24);
  } else if (g.abs() > .055 && h.abs() > .055) {
    final estimate = -dot / (g * h);
    if (estimate > 0) {
      final lens = math.sqrt(estimate);
      if (lens > longest * .49 && lens < longest * 1.55) f = lens;
    }
  }
  final u = math.sqrt(ux * ux + uy * uy + g * g * f * f);
  final v = math.sqrt(vx * vx + vy * vy + h * h * f * f);
  // With only one vanishing point, a skewed curl can look like a tilt.
  // Require perpendicular recovered sides before stretching the page.
  final tolerance = math.min(g.abs(), h.abs()) < .025 ? .025 : .085;
  if (u < 1 || v < 1 || (dot + g * h * f * f).abs() > tolerance * u * v) {
    return null;
  }
  return u / v;
}

/// Straightens the paper inside its corners into a flat page, with a true perspective correction (the far edge of a
/// sheet photographed at an angle is stretched back to its real size). The Dart fallback uses the same projective geometry.
img.Image warpToCorners(
  img.Image image,
  List<double> c, {
  double? targetRatio,
  int? maxSide,
}) {
  final w = image.width, h = image.height;
  final p = [
    for (var i = 0; i < 4; i++)
      (
        c[i * 2].clamp(0.0, 1.0) * (w - 1),
        c[i * 2 + 1].clamp(0.0, 1.0) * (h - 1),
      ),
  ];
  double length((double, double) a, (double, double) b) =>
      math.sqrt(math.pow(a.$1 - b.$1, 2) + math.pow(a.$2 - b.$2, 2));
  var width = math.max(
    16,
    math.max(length(p[0], p[1]), length(p[3], p[2])).round(),
  );
  var height = math.max(
    16,
    math.max(length(p[0], p[3]), length(p[1], p[2])).round(),
  );
  if (targetRatio != null && targetRatio.isFinite && targetRatio > 0) {
    final factor = targetRatio * height / width;
    // Reject extreme estimates. Preserve the better sampled dimension
    // and cap the destination before allocating a native image.
    if (factor >= .45 && factor <= 2.25) {
      if (factor > 1) {
        width = (height * targetRatio).round();
      } else {
        height = (width / targetRatio).round();
      }
    }
  }
  if (maxSide != null && math.max(width, height) > maxSide) {
    final scale = maxSide / math.max(width, height);
    width = math.max(2, (width * scale).round());
    height = math.max(2, (height * scale).round());
  }
  final rgb =
      image.numChannels == 3 &&
          !image.hasPalette &&
          image.format == img.Format.uint8
      ? image
      : image.convert(numChannels: 3, format: img.Format.uint8);
  final bytes = rgb.getBytes(order: img.ChannelOrder.rgb);
  final buffer = malloc<ffi.Uint8>(bytes.length);
  try {
    buffer.asTypedList(bytes.length).setAll(0, bytes);
    final src = cv.Mat.fromBuffer(h, w, cv.MatType.CV_8UC3, buffer.cast());
    final from = cv.VecPoint2f.fromList([
      for (final q in p) cv.Point2f(q.$1, q.$2),
    ]);
    final to = cv.VecPoint2f.fromList([
      cv.Point2f(0, 0),
      cv.Point2f(width - 1.0, 0),
      cv.Point2f(width - 1.0, height - 1.0),
      cv.Point2f(0, height - 1.0),
    ]);
    final matrix = cv.getPerspectiveTransform2f(from, to);
    final out = cv.warpPerspective(
      src,
      matrix,
      (width, height),
      flags: cv.INTER_LINEAR,
      borderMode: cv.BORDER_REPLICATE,
    );
    final data = Uint8List.fromList(out.data);
    for (final m in [src, matrix, out]) {
      m.dispose();
    }
    from.dispose();
    to.dispose();
    return img.Image.fromBytes(
      width: width,
      height: height,
      bytes: data.buffer,
      numChannels: 3,
      order: img.ChannelOrder.rgb,
    );
  } catch (_) {
    return _project(rgb, p, width, height);
  } finally {
    malloc.free(buffer);
  }
}

/// Project the unit square onto the four corners. Unlike interpolating
/// between opposite edges, this also preserves straight lines inside the page.
img.Image _project(
  img.Image rgb,
  List<(double, double)> p,
  int width,
  int height,
) {
  final [a, b, _, d] = p;
  final depth = _perspectiveDepth(p);
  if (depth == null) return rgb;
  final (g, h) = depth;
  if (1 + g <= 0 || 1 + h <= 0 || 1 + g + h <= 0) return rgb;
  final ax = (1 + g) * b.$1 - a.$1, bx = (1 + h) * d.$1 - a.$1;
  final ay = (1 + g) * b.$2 - a.$2, by = (1 + h) * d.$2 - a.$2;
  final w = rgb.width, rows = rgb.height;
  final bytes = rgb.getBytes(order: img.ChannelOrder.rgb);
  final out = Uint8List(width * height * 3);
  int k = 0;
  for (int y = 0; y < height; y++) {
    final v = y / (height - 1);
    for (int x = 0; x < width; x++) {
      final u = x / (width - 1), z = 1 + g * u + h * v;
      final sx = ((ax * u + bx * v + a.$1) / z).clamp(0.0, w - 1.0);
      final sy = ((ay * u + by * v + a.$2) / z).clamp(0.0, rows - 1.0);
      final x0 = sx.floor(), y0 = sy.floor(), fx = sx - x0, fy = sy - y0;
      final tl = 3 * (y0 * w + x0), tr = x0 == w - 1 ? tl : tl + 3;
      final down = y0 == rows - 1 ? 0 : 3 * w;
      for (int ch = 0; ch < 3; ch++) {
        final top = bytes[tl + ch] * (1 - fx) + bytes[tr + ch] * fx;
        final bottom =
            bytes[tl + down + ch] * (1 - fx) + bytes[tr + down + ch] * fx;
        out[k++] = (top * (1 - fy) + bottom * fy).round();
      }
    }
  }
  return img.Image.fromBytes(
    width: width,
    height: height,
    bytes: out.buffer,
    numChannels: 3,
    order: img.ChannelOrder.rgb,
  );
}

/// Evaluate the document in sensor coordinates, before rotating the overlay.
FrameInfo analyzeFrame(GrayFrame frame) {
  final candidate = _candidate(frame);
  if (candidate == null ||
      candidate.any((v) => v < .012 || v > .988) ||
      pageScore(candidate, frame.width, frame.height) <= .14) {
    return assessPage(
      frame,
      printedSheet(frame) ?? paperByLocalEdges(frame) ?? candidate,
    );
  }
  return assessPage(frame, candidate);
}

/// Use a second mask to separate warm backgrounds from white paper, without
/// changing the pixels used by the camera, editor or document export.
List<double>? findPhotoPaper((Uint8List, int, int, int) request) {
  final (rgba, w, h, turns) = request;
  final contrast = paperContrast(rgba, w, h);
  final gray = grayFromRgba(rgba, w, h);
  return findOrientedPaper((contrast, turns), detector: printedSheet) ??
      findOrientedPaper((gray, turns));
}

/// Detect on an upright thumbnail, then map the crop back to the original
/// coordinate system used by the editor and renderer.
List<double>? findOrientedPaper(
  (GrayFrame, int) request, {
  List<double>? Function(GrayFrame) detector = findPaper,
}) {
  var (frame, turns) = request;
  turns = turns % 4;
  if (turns == 0) return detector(frame);
  final w = frame.width, h = frame.height;
  final upright = Uint8List(w * h);
  for (int y = 0; y < h; y++) {
    for (int x = 0; x < w; x++) {
      final index = switch (turns) {
        1 => x * h + h - 1 - y,
        2 => (h - 1 - y) * w + w - 1 - x,
        _ => (w - 1 - x) * h + y,
      };
      upright[index] = frame.data[y * w + x];
    }
  }
  final corners = detector(
    GrayFrame(upright, turns.isOdd ? h : w, turns.isOdd ? w : h),
  );
  if (corners == null) return null;
  final result = <double>[];
  for (int i = 0; i < 4; i++) {
    final j = ((i + turns) % 4) * 2;
    var x = corners[j], y = corners[j + 1];
    for (int t = 0; t < turns; t++) {
      (x, y) = (y, 1 - x);
    }
    result
      ..add(x)
      ..add(y);
  }
  return result;
}
