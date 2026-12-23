import 'dart:typed_data';
import 'package:dtc_digitizingcontract/pages/scans/document_camera_page.dart';
import 'package:dtc_digitizingcontract/utils/reading_orientation.dart';
import 'package:dtc_digitizingcontract/utils/paper_detector.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

img.Image _letter() {
  final page = img.Image(width: 500, height: 720)
    ..clear(img.ColorRgb8(232, 229, 218));
  const rows = [
    'The supplier will deliver the documents.',
    'Please check all figures and dates.',
    'Terms and conditions of this contract',
    'Office address and contact details.',
  ];
  for (int i = 0; i < 20; i++) {
    img.drawString(
      page,
      rows[i % rows.length],
      font: img.arial24,
      x: 30,
      y: 26 + i * 33,
      color: img.ColorRgb8(28, 28, 28),
    );
  }
  return page;
}

GrayFrame _gray(img.Image page) => grayFromRgba(
  page.getBytes(order: img.ChannelOrder.rgba),
  page.width,
  page.height,
);

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test(
    'Read Latin text in all quarter turns and keep an intentional override',
    () async {
      final original = _letter();
      for (int t = 0; t < 4; t++) {
        final input = img.encodeJpg(
          img.copyRotate(original, angle: t * 90),
          quality: 88,
        );
        final photo = await inspectNewPhoto(input);
        expect(photo.turns, (4 - t) % 4, reason: 'input ${t * 90} degrees');
        final preview = renderCheckedPreview(
          ScanPageEdit(
            input,
            filter: ScanFilter.auto,
            turns: photo.turns,
            maxSide: 480,
          ),
        );
        final upright = img.decodeJpg(preview.bytes)!;
        expect(upright.height, greaterThan(upright.width));
        final manual = img.decodeJpg(
          renderScanPage(
            ScanPageEdit(
              input,
              filter: ScanFilter.auto,
              turns: (photo.turns + 1) % 4,
            ),
          ),
        )!;
        expect(manual.width, greaterThan(manual.height));
      }
    },
  );
  test('Landscape documents with horizontal print remain landscape', () {
    final page = img.copyCrop(_letter(), x: 0, y: 0, width: 500, height: 360);
    expect(readingTurns(_gray(page)), 0);
    expect(readingTurns(_gray(img.copyRotate(page, angle: 180))), 2);
  });
  test('Sparse text, empty pages and symmetric rules are left alone', () {
    final page = img.Image(width: 440, height: 660)
      ..clear(img.ColorRgb8(240, 240, 240));
    expect(readingTurns(_gray(page)), 0);
    final black = img.ColorRgb8(10, 10, 10);
    img.drawString(
      page,
      'Total',
      font: img.arial24,
      x: 120,
      y: 50,
      color: black,
    );
    expect(readingTurns(_gray(img.copyRotate(page, angle: 90))), 0);
    page.clear(img.ColorRgb8(235, 235, 235));
    for (int i = 20; i < 640; i += 24) {
      img.fillRect(page, x1: 20, y1: i, x2: 420, y2: i + 2, color: black);
    }
    expect(readingTurns(_gray(img.copyRotate(page, angle: 90))), 0);
    expect(readingTurns(GrayFrame(Uint8List(1), 200, 200)), 0);
  });
}
