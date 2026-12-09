import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;
import 'paper_cv.dart';

/// How a scanned page is cleaned up, as document scanner apps do.
enum ScanFilter { auto, enhance, grayscale, blackWhite, photo, original }

extension ScanFilterLabel on ScanFilter {
  String get label => switch (this) {
        ScanFilter.auto => 'Tự động',
        ScanFilter.enhance => 'Màu',
        ScanFilter.grayscale => 'Xám',
        ScanFilter.blackWhite => 'Đen trắng',
        ScanFilter.photo => 'Ảnh',
        ScanFilter.original => 'Không lọc',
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
  /// Brightness and contrast set by hand, from -1 to 1 (0 leaves the page as the filter made it).
  final double brightness, contrast;
  const ScanPageEdit(this.source, {this.corners, this.turns = 0, this.filter = ScanFilter.original, this.maxSide = 3508, this.quality = 88,
    this.brightness = 0, this.contrast = 0});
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
  image = applyScanFilter(image, edit.filter);
  if (edit.brightness != 0 || edit.contrast != 0) {
    image = img.adjustColor(image, brightness: 1 + edit.brightness * 0.5, contrast: 1 + edit.contrast * 0.6);
  }
  return img.encodeJpg(image, quality: edit.quality);
}

/// Whether a page has colour worth keeping (a stamp, a logo, a coloured form), else it is ink on paper.
bool isColorful(img.Image image) {
  final small = img.copyResize(image, width: math.min(200, image.width));
  var colored = 0, total = 0;
  for (final p in small) {
    total++;
    final r = p.r / 255, g = p.g / 255, b = p.b / 255;
    final high = math.max(r, math.max(g, b)), low = math.min(r, math.min(g, b));
    // Saturated and not too dark: dark pixels look coloured from noise alone.
    if (high > 0.25 && (high - low) / high > 0.35) colored++;
  }
  return total > 0 && colored / total > 0.015;
}

/// Several pages at once, for one isolate call.
List<Uint8List> renderScanPages(List<ScanPageEdit> edits) => edits.map(renderScanPage).toList();

double _clamp(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

/// The paper's brightness around each point, as a grey image of the page's size.
/// The page is cut into cells about 24 pixels wide, read on the page shrunk 4 times (6 x 6 spots a cell). Each cell takes
/// the spot brighter than three quarters of the others: between two lines of text there is always some paper, so a
/// paragraph no longer pulls the paper down as an average would and the ink keeps its contrast; a cell across the edge of
/// a shadow takes the shadow side when the shadow covers more than a quarter of it, so the edge does not leave a dark line.
/// The grid is smoothed and scaled back to full size.
img.Image paperBrightness(img.Image image) {
  const sub = 6; // shrunk pixels per cell side
  final cols = math.max(8, image.width ~/ 24);
  final rows = math.max(1, (image.height * cols / image.width).round());
  final small = img.copyResize(image, width: cols * sub, height: rows * sub, interpolation: img.Interpolation.average);
  final spots = List.generate(cols * rows, (_) => <double>[]);
  for (final p in small) {
    spots[(p.y ~/ sub) * cols + p.x ~/ sub].add(p.luminanceNormalized.toDouble());
  }
  var paper = [
    for (final cell in spots) (cell..sort())[(cell.length * 3) ~/ 4],
  ];
  // A filled box, a logo, a photo or the desk around an uncropped page covers whole cells, which alone would take it
  // for paper in a deep shadow and wash it out to grey or white, with a light ring inside its edge. A shadow on paper
  // is not deeper than half the page's light: the paper is never taken darker than that, so dark shapes stay dark.
  final light = (List.of(paper)..sort())[(paper.length * 9) ~/ 10];
  paper = [for (final v in paper) math.max(v, light * 0.5)];
  // Three channels: the caller reads luminanceNormalized, which on a one-channel image would count green and blue as 0.
  final grid = img.Image(width: cols, height: rows, numChannels: 3);
  for (final p in grid) {
    final v = (paper[p.y * cols + p.x] * 255).round();
    p
      ..r = v
      ..g = v
      ..b = v;
  }
  final smooth = img.gaussianBlur(grid, radius: 1);
  return img.copyResize(smooth, width: image.width, height: image.height, interpolation: img.Interpolation.linear);
}

/// Evens out the paper first (a shadow or a dim corner becomes white like the rest), then applies the filter:
/// Tăng nét keeps the colours and sharpens the contrast, Xám is grey, Đen trắng is black ink on white paper.
img.Image applyScanFilter(img.Image src, ScanFilter filter) {
  if (filter == ScanFilter.auto) filter = isColorful(src) ? ScanFilter.enhance : ScanFilter.blackWhite;
  if (filter == ScanFilter.original) return src;
  // A photo: only a little more contrast and colour, the paper is not evened out.
  if (filter == ScanFilter.photo) return img.adjustColor(src.clone(), contrast: 1.12, saturation: 1.1);
  final image = src.numChannels >= 3 && !src.hasPalette ? src.clone() : src.convert(numChannels: 3);
  final background = paperBrightness(image);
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
      case ScanFilter.auto:
      case ScanFilter.photo:
      case ScanFilter.original:
        break;
    }
  }
  return image;
}
