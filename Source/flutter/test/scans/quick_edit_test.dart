import 'dart:typed_data';
import 'package:dtc_digitizingcontract/pages/scans/document_camera_page.dart';
import 'package:dtc_digitizingcontract/pages/scans/scan_review_page.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

img.Image contract() {
  final page = img.Image(width: 160, height: 220)
    ..clear(img.ColorRgb8(225, 225, 225));
  for (var x = 10; x < 110; x++) {
    page.setPixelRgb(x, 20, 203, 208, 222);
    page.setPixelRgb(x, 60, 80, 80, 80);
    page.setPixelRgb(x, 140, 180, 45, 45);
  }
  return page;
}

void main() {
  test('Soft keeps pale blue pen strokes that normal enhancement clips', () {
    final source = contract();
    final gentle = applyScanFilter(source, ScanFilter.soft).getPixel(45, 20);
    final normal = applyScanFilter(source, ScanFilter.enhance).getPixel(45, 20);
    expect(gentle.b - gentle.r, greaterThan(14));
    expect(gentle.r, lessThan(normal.r));
    expect(source.getPixel(45, 20).r, 203);
  });
  test('Strong deepens type without removing stamp colour', () {
    final page = applyScanFilter(contract(), ScanFilter.strong);
    expect(page.getPixel(50, 60).r, lessThan(80));
    expect(
      page.getPixel(50, 140).r - page.getPixel(50, 140).g,
      greaterThan(110),
    );
    expect(page.getPixel(50, 90).r, greaterThan(245));
  });
  test('The entire filter strip matches independent rotated renders', () {
    final bytes = img.encodeJpg(contract());
    ScanPageEdit edit(ScanFilter f) => ScanPageEdit(
      bytes,
      turns: 1,
      brightness: .1,
      contrast: .2,
      filter: f,
      maxSide: 130,
    );
    final samples = renderFilterSamples(edit(ScanFilter.original));
    expect(samples.length, ScanFilter.values.length);
    for (final f in ScanFilter.values) {
      expect(
        samples[f],
        orderedEquals(renderScanPage(edit(f))),
        reason: f.name,
      );
    }
  });

  for (final action in ['Chụp tiếp', 'Chụp lại', 'Xóa']) {
    testWidgets(
      'Quick edit retains the source and returns the intended action - $action',
      (tester) async {
        final Uint8List original = img.encodeJpg(contract());
        CameraEdit? result;
        await tester.pumpWidget(
          MaterialApp(
            home: Builder(
              builder: (context) => Scaffold(
                body: TextButton(
                  onPressed: () async {
                    result = await editCameraPage(
                      context,
                      CapturedPage(original, null, filter: ScanFilter.soft),
                      3,
                      ScanFilter.auto,
                    );
                  },
                  child: const Text('Sửa nhanh'),
                ),
              ),
            ),
          ),
        );
        await tester.tap(find.text('Sửa nhanh'));
        for (
          var i = 0;
          i < 50 && find.text('Trang 3').evaluate().isEmpty;
          i++
        ) {
          await tester.runAsync(
            () => Future<void>.delayed(const Duration(milliseconds: 100)),
          );
          await tester.pump(const Duration(milliseconds: 80));
        }
        await tester.pumpAndSettle();
        expect(find.text('Trang 3'), findsOneWidget);
        final turnLeft = action == 'Chụp lại';
        await tester.tap(find.text(turnLeft ? 'Xoay trái' : 'Xoay phải'));
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 500)),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text(action));
        await tester.pumpAndSettle();
        if (action == 'Xóa') {
          await tester.tap(find.widgetWithText(FilledButton, 'Xóa'));
          await tester.pumpAndSettle();
          expect(result, isNotNull);
          expect(result!.page, isNull);
        } else {
          expect(result!.retake, action == 'Chụp lại');
          expect(result!.page!.turns, turnLeft ? 3 : 1);
          expect(result!.page!.filter, ScanFilter.soft);
          expect(identical(await result!.page!.photo.read(), original), isTrue);
        }
      },
    );
  }
}
