import 'package:dtc_digitizingcontract/pages/scans/scan_overlays.dart';
import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:dtc_digitizingcontract/pages/scans/document_camera_page.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

void main() {
  testWidgets(
    'Camera controls remain reachable on a narrow device without camera access',
    (tester) async {
      tester.view.physicalSize = const Size(320, 640);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      SharedPreferences.setMockInitialValues({});
      await tester.pumpWidget(const MaterialApp(home: DocumentCameraPage()));
      await tester.pumpAndSettle();
      expect(find.text('Tự chụp').hitTestable(), findsOneWidget);
      expect(find.text('Nhiều trang').hitTestable(), findsOneWidget);
      expect(find.byTooltip('Nhập ảnh'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
    },
  );
  test('Do not allow a collapsed or self-intersecting crop', () {
    const a = Offset(0, 0),
        b = Offset(1, 0),
        c = Offset(1, 1),
        d = Offset(0, 1);
    expect(validCrop([a, b, c, d]), isTrue);
    expect(validCrop([a, b, c, c]), isFalse);
    expect(validCrop([a, c, b, d]), isFalse);
    expect(validCrop([const Offset(.8, .8), b, c, d]), isFalse);
  });
  test('Keep loupe inside all four edges and clear of the active handle', () {
    for (final size in [const Size(320, 540), const Size(600, 230)]) {
      for (final x in [0.0, size.width / 2, size.width]) {
        for (final y in [0.0, size.height / 2, size.height]) {
          final point = Offset(x, y);
          final rect = ScanLoupe.bounds(point, size);
          expect(rect.left, greaterThanOrEqualTo(0));
          expect(rect.top, greaterThanOrEqualTo(0));
          expect(rect.right, lessThanOrEqualTo(size.width));
          expect(rect.bottom, lessThanOrEqualTo(size.height));
          expect(rect.contains(point), isFalse);
        }
      }
    }
  });
  testWidgets('Flight ends on the thumbnail, once, without blocking taps', (
    tester,
  ) async {
    var completions = 0, taps = 0;
    const target = Rect.fromLTWH(700, 500, 52, 68);
    await tester.pumpWidget(
      MaterialApp(
        home: Stack(
          fit: StackFit.expand,
          children: [
            GestureDetector(
              onTap: () => taps++,
              behavior: HitTestBehavior.opaque,
            ),
            ScanFlight(
              thumbnail: img.encodePng(img.Image(width: 24, height: 32)),
              destination: target,
              onEnd: () => completions++,
            ),
          ],
        ),
      ),
    );
    final frame = find
        .descendant(
          of: find.byType(ScanFlight),
          matching: find.byType(DecoratedBox),
        )
        .first;
    final start = tester.getRect(frame);
    await tester.pump(const Duration(milliseconds: 200));
    expect(tester.getRect(frame).width, lessThan(start.width));
    await tester.tapAt(tester.getCenter(frame));
    expect(taps, 1);
    await tester.pumpAndSettle();
    expect(tester.getRect(frame), target);
    expect(completions, 1);
  });
}
