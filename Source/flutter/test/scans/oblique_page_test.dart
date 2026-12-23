import 'package:dtc_digitizingcontract/pages/scans/document_camera_page.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';
import 'package:dtc_digitizingcontract/utils/printed_sheet.dart';
import 'dart:math' as math;
import 'package:dtc_digitizingcontract/utils/paper_cv.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

// Project a flat 210 x 297 sheet through a pinhole camera. The expected
// corners come from the camera pose, independent of the detector.
({img.Image image, List<double> corners}) angledPage(
  double pitch,
  double yaw, {
  double roll = 0,
  bool pale = false,
  int scale = 1,
  img.Image? content,
}) {
  final w = 360 * scale, h = 510 * scale;
  final f = h * .82;
  final a = pitch * math.pi / 180,
      b = yaw * math.pi / 180,
      c = roll * math.pi / 180;
  final ax = math.cos(b), az = -math.sin(b);
  final bx = -math.sin(a) * math.sin(b),
      by = math.cos(a),
      bz = -math.sin(a) * math.cos(b);
  final co = math.cos(c), si = math.sin(c);
  const depth = 435.0;
  final corners = <double>[];
  for (final (x, y) in [
    (-105, -148.5),
    (105, -148.5),
    (105, 148.5),
    (-105, 148.5),
  ]) {
    final X = ax * x + bx * y, Y = by * y, z = depth + az * x + bz * y;
    corners.addAll([
      .5 + f * (co * X - si * Y) / z / w,
      .5 + f * (si * X + co * Y) / z / h,
    ]);
  }
  final image = img.Image(width: w, height: h);
  for (final p in image) {
    final dx = (p.x + .5 - w / 2) / f, dy = (p.y + .5 - h / 2) / f;
    final s = co * dx + si * dy, t = co * dy - si * dx;
    final k = t / by, j = (s - bx * k) / ax;
    final z = depth / (1 - az * j - bz * k);
    final u = .5 + z * j / 210, v = .5 + z * k / 297;
    final light = pale ? (28 * dy + 11 * dx).round() : 0;
    if (z > 0 && u >= 0 && v >= 0 && u < 1 && v < 1) {
      if (content != null) {
        final sample = content.getPixel(
          (u * content.width).floor(),
          (v * content.height).floor(),
        );
        p
          ..r = sample.r + light
          ..g = sample.g + light
          ..b = sample.b + light;
        continue;
      }
      final rule = (u - .35).abs() < .009 || (v - .46).abs() < .007;
      final text =
          v > .08 && v < .91 && (v * 21) % 1 < .24 && (u * 31) % 1 < .72;
      final ink = u > .08 && u < .92 && v > .05 && v < .95 && (text || rule);
      final value = (ink ? 30 : 227) + light;
      p
        ..r = value
        ..g = value
        ..b = value;
    } else {
      final value = (pale ? 211 : 77) + light;
      p
        ..r = value
        ..g = value
        ..b = value;
    }
  }
  return (image: image, corners: corners);
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test('The camera thumbnail has the same front view as the editor', () async {
    final src = angledPage(28, 0, scale: 2).image;
    final bytes = img.encodeJpg(src, quality: 95);
    img.Image? thumb;
    final shot = await inspectNewPhoto(
      bytes,
      thumbnail: (data) => thumb = img.decodeJpg(data),
    );
    expect(shot.corners, isNotNull);
    expect(thumb, isNotNull);
    final edit = ScanPageEdit(
      bytes,
      corners: shot.corners,
      turns: shot.turns,
      filter: ScanFilter.auto,
    );
    final preview = img.decodeJpg(renderCheckedPreview(edit).bytes)!;
    expect(
      thumb!.width / thumb!.height,
      closeTo(preview.width / preview.height, .02),
    );
    expect(thumb!.getPixel(8, 8).g, greaterThan(180));
  });
  test('Do not infer an aspect ratio for a missing edge or invalid quad', () {
    expect(frontViewRatio([0, .1, .7, .1, .9, .8, .01, .8], 360, 510), isNull);
    expect(frontViewRatio(List.filled(8, .4), 360, 510), isNull);
    expect(
      frontViewRatio([.05, .1, .8, .1, .8, .8, .05, .8], 360, 510),
      isNull,
    );
  });
  test('Do not promote a light patch or an empty sheet to a printed page', () {
    final blank = img.Image(width: 100, height: 100)
      ..clear(img.ColorRgb8(227, 227, 227));
    final image = angledPage(35, 0, pale: true, content: blank).image;
    final frame = grayFromRgba(
      image.getBytes(order: img.ChannelOrder.rgba),
      360,
      510,
    );
    expect(paperByLocalEdges(frame), isNull);
  });
  test(
    'A calibrated lens keeps the sheet format and respects the render limit',
    () {
      final s = angledPage(43, 0);
      final ratio = frontViewRatio(s.corners, 360, 510, focal35: 29)!;
      expect(ratio, closeTo(210 / 297, .025));
      final image = warpToCorners(
        s.image,
        s.corners,
        targetRatio: ratio,
        maxSide: 160,
      );
      expect(image.height, 160);
      expect(image.width / image.height, closeTo(ratio, .01));
    },
  );
  for (final (pitch, yaw, roll, pale) in [
    (15.0, 0.0, 0.0, false),
    (-30.0, 0.0, 0.0, false),
    (26.0, 0.0, 0.0, true),
    (52.0, 0.0, 0.0, false),
    (12.0, -48.0, -6.0, false),
    (36.0, 19.0, 8.0, true),
    (40.0, -22.0, -9.0, true),
    (46.0, 0.0, 9.0, true),
    (0.0, 0.0, 0.0, false),
  ]) {
    test(
      'Front view of a tilted sheet ($pitch, $yaw, $roll), light desk: $pale',
      () {
        final scene = angledPage(pitch, yaw, roll: roll, pale: pale);
        final src = scene.image;
        final c = findPhotoPaper((
          src.getBytes(order: img.ChannelOrder.rgba),
          src.width,
          src.height,
          0,
        ));
        expect(c, isNotNull);
        for (int i = 0; i < 8; i++) {
          expect(
            c![i],
            closeTo(scene.corners[i], .019),
            reason: 'corner $i in $c',
          );
        }
        final bytes = img.encodePng(src);
        final edit = ScanPageEdit(bytes, filter: ScanFilter.auto, corners: c);
        final page = img.decodeJpg(renderScanPage(edit))!;
        expect(page.width / page.height, closeTo(210 / 297, .055));
        // Interior table rules must be vertical and horizontal throughout.
        for (final fraction in [.16, .37, .64, .83]) {
          final x = (page.width * fraction).round(),
              y = (page.height * fraction).round();
          final col = (page.width * .35).round(),
              row = (page.height * .46).round();
          expect(
            [
              for (int i = -3; i <= 3; i++) page.getPixel(col + i, y).g,
            ].reduce(math.min),
            lessThan(100),
          );
          expect(
            [
              for (int i = -3; i <= 3; i++) page.getPixel(x, row + i).g,
            ].reduce(math.min),
            lessThan(100),
          );
        }
      },
    );
  }
}
