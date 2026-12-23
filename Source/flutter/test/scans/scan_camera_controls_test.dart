import 'package:dtc_digitizingcontract/pages/scans/scan_camera_controls.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  for (final size in [const Size(320, 568), const Size(390, 844)]) {
    testWidgets('Capture, import and review controls are reachable at $size', (
      tester,
    ) async {
      tester.view.devicePixelRatio = 1;
      tester.view.physicalSize = size;
      addTearDown(tester.view.resetDevicePixelRatio);
      addTearDown(tester.view.resetPhysicalSize);
      final actions = <String>[];
      Future<void> show(bool busy) async {
        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(
              backgroundColor: Colors.black,
              body: MediaQuery(
                data: MediaQueryData(
                  size: size,
                  textScaler: const TextScaler.linear(1.35),
                ),
                child: ScanCameraControls(
                  preview: const ColoredBox(color: Colors.black),
                  flash: const SizedBox(width: 48),
                  hint: 'Giữ yên máy…',
                  thumbnail: const Icon(Icons.article),
                  auto: true,
                  many: true,
                  busy: busy,
                  retaking: false,
                  count: 3,
                  progress: .6,
                  onClose: () => actions.add('Hủy'),
                  onAuto: () => actions.add('Tự chụp'),
                  onMany: () => actions.add('Nhiều trang'),
                  onPhotos: () => actions.add('Ảnh'),
                  onFiles: () => actions.add('Tệp'),
                  onShoot: () => actions.add('3'),
                  onReview: () => actions.add('Xem'),
                  onDone: () => actions.add('Xong'),
                  onEdit: () => actions.add('Sửa nhanh'),
                ),
              ),
            ),
          ),
        );
        await tester.pump(const Duration(milliseconds: 250));
      }

      await show(false);
      const labels = [
        'Tự chụp',
        'Nhiều trang',
        'Ảnh',
        'Tệp',
        '3',
        'Sửa nhanh',
        'Xong',
        'Hủy',
      ];
      for (final label in labels) {
        await tester.tap(find.text(label));
      }
      await tester.tap(find.byIcon(Icons.article));
      expect(actions, [...labels, 'Xem']);
      await show(true);
      actions.clear();
      for (final label in ['Ảnh', 'Tệp', 'Xong', 'Sửa nhanh']) {
        await tester.tap(find.text(label));
      }
      expect(actions, isEmpty);
      expect(tester.takeException(), isNull);
    });
  }
}
