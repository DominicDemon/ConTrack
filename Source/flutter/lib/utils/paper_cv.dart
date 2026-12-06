import 'dart:ffi' as ffi;
import 'dart:math' as math;
import 'dart:typed_data';
import 'package:ffi/ffi.dart';
import 'package:image/image.dart' as img;
import 'package:opencv_dart/opencv_dart.dart' as cv;
import 'paper_detector.dart';

// The paper found and straightened with OpenCV, as scanner apps do: the edges of the picture, the largest four-sided
// outline among them, and a true perspective correction of what is inside it.

/// Finds the paper by its edges (it works on a white desk too, where brightness alone cannot tell paper from desk), else by
/// brightness. Corners as [detectPaper] gives them. Safe to call in an isolate.
List<double>? findPaper(GrayFrame frame) {
  try {
    return _byEdges(frame) ?? detectPaper(frame);
  } catch (_) {
    return detectPaper(frame);
  }
}

List<double>? _byEdges(GrayFrame frame) {
  final w = frame.width, h = frame.height;
  final src = cv.Mat.fromList(h, w, cv.MatType.CV_8UC1, frame.data.sublist(0, w * h));
  final blurred = cv.gaussianBlur(src, (5, 5), 0);
  // Edge thresholds from the picture's own brightness, so dim and bright rooms both work.
  final median = _median(frame.data, w * h);
  final edges = cv.canny(blurred, math.max(10, 0.66 * median), math.min(255, 1.33 * median + 20));
  final kernel = cv.getStructuringElement(cv.MORPH_RECT, (3, 3));
  final joined = cv.dilate(edges, kernel, iterations: 2);
  final (contours, hierarchy) = cv.findContours(joined, cv.RETR_LIST, cv.CHAIN_APPROX_SIMPLE);
  final frameArea = (w * h).toDouble();
  List<cv.Point>? best;
  var bestArea = 0.0;
  for (var i = 0; i < contours.length; i++) {
    final contour = contours[i];
    final area = cv.contourArea(contour);
    if (area < frameArea * 0.1) continue;
    final outline = cv.approxPolyDP(contour, 0.02 * cv.arcLength(contour, true), true);
    if (outline.length == 4 && cv.isContourConvex(outline)) {
      final quad = cv.contourArea(outline);
      // Not the picture's own border.
      if (quad > bestArea && quad < frameArea * 0.97) {
        bestArea = quad;
        best = [for (var j = 0; j < 4; j++) outline[j]];
      }
    }
    outline.dispose();
  }
  for (final m in [src, blurred, edges, kernel, joined]) { m.dispose(); }
  contours.dispose();
  hierarchy.dispose();
  if (best == null) return null;
  // Top left, top right, bottom right, bottom left; the outline sits on the dilated edge, half a pixel out.
  final points = [for (final p in best) [(p.x + 0.5) / w, (p.y + 0.5) / h]];
  List<double> pick(double Function(List<double>) score, bool max) =>
      points.reduce((a, b) => (max ? score(a) >= score(b) : score(a) <= score(b)) ? a : b);
  final ordered = [
    pick((p) => p[0] + p[1], false), pick((p) => p[1] - p[0], false),
    pick((p) => p[0] + p[1], true), pick((p) => p[1] - p[0], true),
  ];
  if (ordered.toSet().length < 4) return null;
  return [for (final p in ordered) ...p];
}

int _median(Uint8List data, int n) {
  final histogram = List<int>.filled(256, 0);
  for (var i = 0; i < n; i++) { histogram[data[i]]++; }
  var seen = 0;
  for (var v = 0; v < 256; v++) {
    seen += histogram[v];
    if (seen * 2 >= n) return v;
  }
  return 127;
}

/// Straightens the paper inside its corners into a flat page, with a true perspective correction (the far edge of a
/// sheet photographed at an angle is stretched back to its real size). Falls back to a simple stretch without OpenCV.
img.Image warpToCorners(img.Image image, List<double> c) {
  final w = image.width, h = image.height;
  final p = [for (var i = 0; i < 4; i++) (c[i * 2].clamp(0.0, 1.0) * (w - 1), c[i * 2 + 1].clamp(0.0, 1.0) * (h - 1))];
  double length((double, double) a, (double, double) b) => math.sqrt(math.pow(a.$1 - b.$1, 2) + math.pow(a.$2 - b.$2, 2));
  final width = math.max(16, math.max(length(p[0], p[1]), length(p[3], p[2])).round());
  final height = math.max(16, math.max(length(p[0], p[3]), length(p[1], p[2])).round());
  final rgb = image.numChannels == 3 && !image.hasPalette && image.format == img.Format.uint8
      ? image : image.convert(numChannels: 3, format: img.Format.uint8);
  final bytes = rgb.getBytes(order: img.ChannelOrder.rgb);
  final buffer = malloc<ffi.Uint8>(bytes.length);
  try {
    buffer.asTypedList(bytes.length).setAll(0, bytes);
    final src = cv.Mat.fromBuffer(h, w, cv.MatType.CV_8UC3, buffer.cast());
    final from = cv.VecPoint2f.fromList([for (final q in p) cv.Point2f(q.$1, q.$2)]);
    final to = cv.VecPoint2f.fromList([cv.Point2f(0, 0), cv.Point2f(width - 1.0, 0), cv.Point2f(width - 1.0, height - 1.0), cv.Point2f(0, height - 1.0)]);
    final matrix = cv.getPerspectiveTransform2f(from, to);
    final out = cv.warpPerspective(src, matrix, (width, height), flags: cv.INTER_LINEAR, borderMode: cv.BORDER_REPLICATE);
    final data = Uint8List.fromList(out.data);
    for (final m in [src, matrix, out]) { m.dispose(); }
    from.dispose();
    to.dispose();
    return img.Image.fromBytes(width: width, height: height, bytes: data.buffer, numChannels: 3, order: img.ChannelOrder.rgb);
  } catch (_) {
    return cropToCornersSimple(image, c);
  } finally {
    malloc.free(buffer);
  }
}

/// The simple stretch between the four corners (no perspective), when OpenCV is not available.
img.Image cropToCornersSimple(img.Image image, List<double> c) {
  final w = image.width - 1.0, h = image.height - 1.0;
  final p = [for (var i = 0; i < 4; i++) img.Point(c[i * 2].clamp(0.0, 1.0) * w, c[i * 2 + 1].clamp(0.0, 1.0) * h)];
  double length(img.Point a, img.Point b) => math.sqrt(math.pow(a.x - b.x, 2) + math.pow(a.y - b.y, 2));
  final width = math.max(16, ((length(p[0], p[1]) + length(p[3], p[2])) / 2).round());
  final height = math.max(16, ((length(p[0], p[3]) + length(p[1], p[2])) / 2).round());
  return img.copyRectify(image, topLeft: p[0], topRight: p[1], bottomRight: p[2], bottomLeft: p[3],
      interpolation: img.Interpolation.linear, toImage: img.Image(width: width, height: height, numChannels: 3));
}

/// What a camera frame shows: the paper's corners (or null) and how sharp it is.
class FrameInfo {
  final List<double>? corners;
  /// The variance of the Laplacian: low when the picture is blurred (the hand moved, or it is out of focus).
  final double sharpness;
  const FrameInfo(this.corners, this.sharpness);
}

/// Below this a frame of about 240 pixels is too blurred to take the page by itself.
const blurredBelow = 18.0;

/// The paper and the sharpness of a camera frame, in one isolate call.
FrameInfo analyzeFrame(GrayFrame frame) => FrameInfo(findPaper(frame), sharpnessOf(frame));

double sharpnessOf(GrayFrame frame) {
  try {
    final src = cv.Mat.fromList(frame.height, frame.width, cv.MatType.CV_8UC1, frame.data.sublist(0, frame.width * frame.height));
    final lap = cv.laplacian(src, cv.MatType.CV_64F);
    final (mean, stddev) = cv.meanStdDev(lap);
    final value = stddev.val1 * stddev.val1;
    src.dispose();
    lap.dispose();
    mean.dispose();
    stddev.dispose();
    return value;
  } catch (_) {
    return double.infinity;
  }
}
