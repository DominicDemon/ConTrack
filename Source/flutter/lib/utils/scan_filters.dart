import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;
import 'paper_cv.dart';

/// How a scanned page is cleaned up, as document scanner apps do.
enum ScanFilter { original, enhance, grayscale, blackWhite }

extension ScanFilterLabel on ScanFilter {
  String get label => switch (this) {
        ScanFilter.original => 'Gốc',
        ScanFilter.enhance => 'Màu',
        ScanFilter.grayscale => 'Xám',
        ScanFilter.blackWhite => 'Đen trắng',
      };
}

/// One page to draw: the photo as taken, the paper's four corners in it, quarter turns clockwise, the filter, and the output size.
class ScanPageEdit {
  final Uint8List source;
  /// The corners of the paper in the photo (upright as taken), top left, top right, bottom right, bottom left, each as x, y
  /// from 0 to 1. Null keeps the whole photo.
  final List<double>? corners;
  final int turns;
  final ScanFilter filter;
  final int maxSide;
  final int quality;
  const ScanPageEdit(this.source, {this.corners, this.turns = 0, this.filter = ScanFilter.original, this.maxSide = 3508, this.quality = 88});
}

/// Draws a page as JPEG. Decoding a 12 MP photo takes a while: call it with `compute(renderScanPage, edit)`.
Uint8List renderScanPage(ScanPageEdit edit) {
  final decoded = img.decodeImage(edit.source);
  if (decoded == null) throw const FormatException('Không đọc được ảnh trang scan.');
  var image = img.bakeOrientation(decoded);
  if (image.width > edit.maxSide || image.height > edit.maxSide) {
    image = image.width >= image.height
        ? img.copyResize(image, width: edit.maxSide, interpolation: img.Interpolation.average)
        : img.copyResize(image, height: edit.maxSide, interpolation: img.Interpolation.average);
  }
  final corners = edit.corners;
  if (corners != null && corners.length == 8) image = warpToCorners(image, corners);
  final turns = edit.turns % 4;
  if (turns != 0) image = img.copyRotate(image, angle: 90 * turns);
  return img.encodeJpg(applyScanFilter(image, edit.filter), quality: edit.quality);
}

/// Several pages at once, for one isolate call.
List<Uint8List> renderScanPages(List<ScanPageEdit> edits) => edits.map(renderScanPage).toList();

double _clamp(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

/// Evens out the paper first (a shadow or a dim corner becomes white like the rest), then applies the filter:
/// Tăng nét keeps the colours and sharpens the contrast, Xám is grey, Đen trắng is black ink on white paper.
img.Image applyScanFilter(img.Image src, ScanFilter filter) {
  if (filter == ScanFilter.original) return src;
  final image = src.numChannels >= 3 && !src.hasPalette ? src.clone() : src.convert(numChannels: 3);
  // The paper's brightness around each point: the page shrunk to a coarse grid, then smoothed back to full size.
  final grid = math.max(8, image.width ~/ 24);
  final small = img.copyResize(image, width: grid, interpolation: img.Interpolation.average);
  final background = img.copyResize(small, width: image.width, height: image.height, interpolation: img.Interpolation.linear);
  for (final p in image) {
    final paper = math.max(0.2, background.getPixel(p.x, p.y).luminanceNormalized.toDouble());
    switch (filter) {
      case ScanFilter.enhance:
        double tone(num c) => _clamp(((c / 255 / paper) - 0.5) * 1.25 + 0.55);
        p
          ..r = (tone(p.r) * 255).round()
          ..g = (tone(p.g) * 255).round()
          ..b = (tone(p.b) * 255).round();
      case ScanFilter.grayscale:
        final y = _clamp(((p.luminanceNormalized / paper) - 0.5) * 1.3 + 0.55);
        final v = (y * 255).round();
        p
          ..r = v
          ..g = v
          ..b = v;
      case ScanFilter.blackWhite:
        // A soft edge between ink and paper, so letters stay smooth instead of jagged.
        final y = _clamp(((p.luminanceNormalized / paper) - 0.62) / 0.2);
        final v = (y * 255).round();
        p
          ..r = v
          ..g = v
          ..b = v;
      case ScanFilter.original:
        break;
    }
  }
  return image;
}
