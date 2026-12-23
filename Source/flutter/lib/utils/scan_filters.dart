import 'dart:math' as math;
import 'dart:typed_data';
import 'package:image/image.dart' as img;
import 'paper_cv.dart';
import 'receipt_edges.dart';
import 'document_enhancement.dart';
import 'scan_quality.dart';
import 'scan_alignment.dart';

/// How a scanned page is cleaned up, as document scanner apps do.
enum ScanFilter {
  auto,
  soft,
  enhance,
  strong,
  grayscale,
  blackWhite,
  photo,
  original,
  align,
}

extension ScanFilterLabel on ScanFilter {
  String get label => switch (this) {
    ScanFilter.align => 'Tự căn',
    ScanFilter.auto => 'Tự động',
    ScanFilter.soft => 'Màu nhẹ',
    ScanFilter.enhance => 'Màu',
    ScanFilter.strong => 'Màu đậm',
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

  /// The editor already resolved the reading direction on capture or import.
  /// Standalone callers of the legacy Align filter can still ask it to rotate.
  final bool orientationResolved;
  final ScanFilter filter;
  final int maxSide;
  final int quality;

  /// Brightness and contrast set by hand, from -1 to 1 (0 leaves the page as the filter made it).
  final double brightness, contrast;
  const ScanPageEdit(
    this.source, {
    this.corners,
    this.turns = 0,
    this.orientationResolved = false,
    this.filter = ScanFilter.original,
    this.maxSide = 3508,
    this.quality = 88,
    this.brightness = 0,
    this.contrast = 0,
  });
}

/// Draws a page as JPEG. Decoding a 12 MP photo takes a while: call it with `compute(renderScanPage, edit)`.
Uint8List renderScanPage(ScanPageEdit edit) =>
    _finishPage(_preparePage(edit), edit, edit.filter);

({Uint8List bytes, PageQuality quality}) renderCheckedPreview(
  ScanPageEdit edit,
) {
  final image = _preparePage(edit);
  return (
    bytes: _finishPage(image, edit, edit.filter),
    quality: inspectPage(image),
  );
}

/// Decode and crop once for the whole preview strip.
Map<ScanFilter, Uint8List> renderFilterSamples(ScanPageEdit edit) {
  final image = _preparePage(edit);
  return {for (final f in ScanFilter.values) f: _finishPage(image, edit, f)};
}

img.Image _preparePage(ScanPageEdit edit) {
  final decoded = img.decodeImage(edit.source);
  if (decoded == null) {
    throw const FormatException('Không đọc được ảnh trang scan.');
  }
  var image = img.bakeOrientation(decoded);
  final corners = edit.corners;
  // Bound the native warp to the relevant part of the photo. Shrinking the
  // entire camera frame first wastes resolution when the page is far away.
  if (corners != null &&
      corners.length == 8 &&
      image.width > 1 &&
      image.height > 1) {
    final xs = [
      for (int i = 0; i < 8; i += 2)
        corners[i].clamp(0.0, 1.0) * (image.width - 1),
    ];
    final ys = [
      for (int i = 1; i < 8; i += 2)
        corners[i].clamp(0.0, 1.0) * (image.height - 1),
    ];
    final x = xs.reduce(math.min).floor(), y = ys.reduce(math.min).floor();
    final w = xs.reduce(math.max).ceil() - x + 1,
        h = ys.reduce(math.max).ceil() - y + 1;
    if (w > 1 && h > 1) {
      final ratio = frontViewRatio(
        corners,
        image.width,
        image.height,
        focal35: decoded.exif.exifIfd[0xa405]?.toInt(),
      );
      if (w < image.width || h < image.height) {
        image = img.copyCrop(image, x: x, y: y, width: w, height: h);
      }
      final local = <double>[
        for (int i = 0; i < 4; i++) ...[
          (xs[i] - x) / (w - 1),
          (ys[i] - y) / (h - 1),
        ],
      ];
      image = warpToCorners(
        _limitSide(image, edit.maxSide),
        local,
        targetRatio: ratio,
        maxSide: edit.maxSide,
      );
    }
  }
  return _limitSide(image, edit.maxSide);
}

img.Image _limitSide(img.Image image, int limit) {
  if (image.width > limit || image.height > limit) {
    return image.width >= image.height
        ? img.copyResize(
            image,
            width: limit,
            interpolation: img.Interpolation.average,
          )
        : img.copyResize(
            image,
            height: limit,
            interpolation: img.Interpolation.average,
          );
  }
  return image;
}

Uint8List _finishPage(img.Image source, ScanPageEdit edit, ScanFilter filter) {
  final alignOnly = filter == ScanFilter.align && edit.orientationResolved;
  final turns = edit.turns % 4;
  img.Image image;
  if (filter == ScanFilter.auto && edit.corners?.length == 8) {
    final upright = turns == 0
        ? source
        : img.copyRotate(source, angle: 90 * turns);
    image = enhanceDocument(flattenReceiptEdges(upright));
  } else {
    image = applyScanFilter(source, alignOnly ? ScanFilter.soft : filter);
    if (turns != 0) image = img.copyRotate(image, angle: 90 * turns);
  }
  // Orientation was resolved once at capture/import. Only straighten small
  // skew and curvature here, never undo a user's intentional quarter turn.
  if (filter == ScanFilter.auto || alignOnly) {
    image = alignText(image, allowQuarterTurn: false);
  }
  if (identical(source, image) &&
      (edit.brightness != 0 || edit.contrast != 0)) {
    image = source.clone();
  }
  if (edit.brightness != 0 || edit.contrast != 0) {
    image = img.adjustColor(
      image,
      brightness: 1 + edit.brightness * 0.5,
      contrast: 1 + edit.contrast * 0.6,
    );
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
  if (total > 0 && colored / total > 0.015) return true;

  // Thin blue pen strokes and small red stamps can disappear in a 200px
  // thumbnail. Look for neighbouring ink pixels at export resolution too.
  var previous = 0, pairs = 0;
  for (final p in image) {
    final r = p.rNormalized, g = p.gNormalized, b = p.bNormalized;
    final ink = b - math.max(r, g) > .10
        ? 1
        : r - math.max(g, b) > .12
        ? 2
        : 0;
    if (p.x > 0 && ink != 0 && ink == previous && ++pairs >= 8) return true;
    previous = ink;
  }
  return false;
}

/// Several pages at once, for one isolate call.
List<Uint8List> renderScanPages(List<ScanPageEdit> edits) =>
    edits.map(renderScanPage).toList();

double _clamp(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

/// The paper's brightness around each point, as a grey image of the page's size.
/// The page is cut into cells about 18 pixels wide, read on the page shrunk 4 times (6 x 6 spots a cell). Each cell takes
/// the spot brighter than three quarters of the others: between two lines of text there is always some paper, so a
/// paragraph no longer pulls the paper down as an average would and the ink keeps its contrast; a cell across the edge of
/// a shadow takes the shadow side when the shadow covers more than a quarter of it, so the edge does not leave a dark line.
/// The grid is smoothed and scaled back to full size.
img.Image paperBrightness(img.Image image) {
  const sub = 6; // shrunk pixels per cell side
  // Use smaller cells for abrupt cast shadows. Bound both grid dimensions
  // independently so a very narrow crop cannot allocate a huge bitmap.
  final cols = (image.width ~/ 18).clamp(1, 240);
  final rows = (image.height ~/ 18).clamp(1, 240);
  final small = img.copyResize(
    image,
    width: cols * sub,
    height: rows * sub,
    interpolation: img.Interpolation.average,
  );
  final spots = List.generate(cols * rows, (_) => <double>[]);
  for (final p in small) {
    spots[(p.y ~/ sub) * cols + p.x ~/ sub].add(
      p.luminanceNormalized.toDouble(),
    );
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
  final smooth = math.min(cols, rows) > 2
      ? img.gaussianBlur(grid, radius: 1)
      : grid;
  return img.copyResize(
    smooth,
    width: image.width,
    height: image.height,
    interpolation: img.Interpolation.linear,
  );
}

/// Evens out the paper first (a shadow or a dim corner becomes white like the rest), then applies the filter:
/// Tăng nét keeps the colours and sharpens the contrast, Xám is grey, Đen trắng is black ink on white paper.
img.Image applyScanFilter(img.Image src, ScanFilter filter) {
  if (filter == ScanFilter.align) {
    return applyScanFilter(alignText(src), ScanFilter.soft);
  }
  if (filter == ScanFilter.auto) return enhanceDocument(src);
  if (filter == ScanFilter.original) return src;
  // A photo: only a little more contrast and colour, the paper is not evened out.
  if (filter == ScanFilter.photo) {
    return img.adjustColor(src.clone(), contrast: 1.12, saturation: 1.1);
  }
  final image = src.numChannels >= 3 && !src.hasPalette
      ? src.clone()
      : src.convert(numChannels: 3);
  final background = paperBrightness(image);
  for (final p in image) {
    var paper = math.max(
      0.2,
      background.getPixel(p.x, p.y).luminanceNormalized.toDouble(),
    );
    // At a hard cast-shadow boundary the interpolated paper is too bright.
    // Only match nearby paper levels for neutral midtones, never dark ink,
    // coloured stamps, or the soft filter used for faint signatures.
    if (filter != ScanFilter.soft &&
        p.g > 255 * paper * .52 &&
        p.g < 255 * paper * .86 &&
        (p.r - p.g).abs() < 9 &&
        (p.b - p.g).abs() < 9) {
      final v = p.g / 255;
      double level(int x, int y) =>
          background
              .getPixel(
                x.clamp(0, image.width - 1),
                y.clamp(0, image.height - 1),
              )
              .g /
          255;
      final shadow = math.min(
        math.min(level(p.x - 24, p.y), level(p.x + 24, p.y)),
        math.min(level(p.x, p.y - 24), level(p.x, p.y + 24)),
      );
      if ((shadow - v).abs() < .05 && paper - shadow > .10) {
        paper = math.max(.2, shadow);
      }
    }
    switch (filter) {
      case ScanFilter.soft:
        // Keep faint, low-saturation pen marks instead of clipping the high tones.
        double gentle(num channel) =>
            _clamp(channel / 255 * (.22 + .78 / paper));
        p
          ..r = (gentle(p.r) * 255).round()
          ..g = (gentle(p.g) * 255).round()
          ..b = (gentle(p.b) * 255).round();
      case ScanFilter.strong:
        // Deepen ink on uneven paper, preserving channel differences in stamps.
        double strong(num channel) {
          final x = _clamp(channel / 255 / paper);
          return _clamp(x + 1.8 * x * (1 - x) * (x - .58));
        }
        p
          ..r = (strong(p.r) * 255).round()
          ..g = (strong(p.g) * 255).round()
          ..b = (strong(p.b) * 255).round();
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
      case ScanFilter.align:
      case ScanFilter.auto:
      case ScanFilter.photo:
      case ScanFilter.original:
        break;
    }
  }
  return image;
}
