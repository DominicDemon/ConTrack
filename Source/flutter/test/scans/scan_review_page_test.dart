import 'dart:typed_data';

import 'package:dtc_digitizingcontract/pages/scans/scan_overlays.dart';
import 'package:file_picker/file_picker.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:dtc_digitizingcontract/pages/scans/scan_review_page.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

Uint8List _page(int shade) {
  final page = img.Image(width: 60, height: 90);
  for (final p in page) {
    p
      ..r = shade
      ..g = shade
      ..b = shade;
  }
  return img.encodeJpg(page);
}

Future<void> waitForScan(WidgetTester tester, bool Function() ready) async {
  for (var i = 0; i < 75 && !ready(); i++) {
    await tester.runAsync(
      () => Future<void>.delayed(const Duration(milliseconds: 80)),
    );
    await tester.pump(const Duration(milliseconds: 80));
  }
  expect(ready(), isTrue);
}

final class _PickedPhoto extends PlatformFile {
  final int shade;
  _PickedPhoto(this.shade);
  @override
  String get name => '$shade.jpg';
  @override
  Future<Uint8List> readAsBytes() async => _page(shade);
  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

void main() {
  for (final size in [
    const Size(375, 667),
    const Size(390, 844),
    const Size(430, 932),
  ]) {
    testWidgets('iPhone review and editing at $size with larger text', (
      tester,
    ) async {
      tester.view.physicalSize = size;
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(
        MaterialApp(
          theme: ThemeData(platform: TargetPlatform.iOS),
          builder: (context, child) => MediaQuery(
            data: MediaQuery.of(context).copyWith(
              textScaler: const TextScaler.linear(1.35),
              padding: const EdgeInsets.only(top: 47, bottom: 34),
            ),
            child: child!,
          ),
          home: ScanReviewPage(pages: [_page(210), _page(199)]),
        ),
      );
      await waitForScan(
        tester,
        () => find.byType(Image).evaluate().length == 2,
      );
      expect(find.text('Chụp thêm'), findsOneWidget);
      expect(find.text('Bộ lọc'), findsNothing);
      await tester.tap(find.byType(Image).first);
      await tester.pumpAndSettle();
      for (final action in [
        'Cắt',
        'Chỉnh',
        'Xoay trái',
        'Xoay phải',
        'Chụp lại',
        'Xóa',
      ]) {
        expect(find.text(action).hitTestable(), findsOneWidget);
      }
      await tester.tap(find.text('Chỉnh'));
      await tester.pumpAndSettle();
      expect(find.text('Đặt lại tự động'), findsOneWidget);
      await tester.tap(find.byTooltip('Về danh sách trang'));
      await tester.pumpAndSettle();
      expect(find.text('Xuất PDF').hitTestable(), findsOneWidget);
      await tester.tap(find.text('Xuất PDF'));
      await tester.pumpAndSettle();
      for (final label in [
        'Cao',
        'Vừa ảnh',
        'PDF có thể tìm kiếm',
        'Tạo PDF',
        'Chia sẻ',
        'Lưu về máy',
      ]) {
        await tester.ensureVisible(find.text(label));
        await tester.pumpAndSettle();
        expect(find.text(label).hitTestable(), findsOneWidget);
      }
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
    }, variant: TargetPlatformVariant.only(TargetPlatform.iOS));
  }

  testWidgets(
    'Small phone can open, delete, restore and export on the review screen',
    (tester) async {
      tester.view.physicalSize = const Size(320, 640);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(
        MaterialApp(home: ScanReviewPage(pages: [_page(220)])),
      );
      await waitForScan(
        tester,
        () => find.byType(Image).evaluate().length == 1,
      );
      await tester.tap(
        find
            .ancestor(
              of: find.byType(Image),
              matching: find.byType(GestureDetector),
            )
            .first,
      );
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Xóa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Xóa'));
      await tester.pumpAndSettle();
      expect(find.text('Xóa trang cuối cùng?'), findsOneWidget);
      await tester.tap(find.text('Hủy'));
      await tester.pumpAndSettle();
      expect(find.text('Trang 1 / 1'), findsOneWidget);
      await tester.tap(find.text('Xóa'));
      await tester.pumpAndSettle();
      await tester.tap(find.widgetWithText(FilledButton, 'Xóa'));
      await tester.pumpAndSettle();
      expect(find.text('Chưa có trang nào'), findsOneWidget);
      expect(find.byTooltip('Hoàn tác'), findsNothing);
      expect(find.text('Nhập ảnh'), findsOneWidget);
      expect(find.text('Chụp thêm'), findsNothing);
      expect(find.text('Xuất PDF'), findsNothing);
      await tester.tap(find.text('Khôi phục trang'));
      await waitForScan(
        tester,
        () => find.byType(Image).evaluate().length == 1,
      );
      await tester.tap(find.text('Xuất PDF'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Tạo PDF'));
      await tester.pumpAndSettle();
      expect(find.text('Tạo PDF').hitTestable(), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
  testWidgets('Importing a batch cannot be undone into an empty editor', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        home: ScanReviewPage(
          pages: const [],
          imports: [_PickedPhoto(201), _PickedPhoto(222)],
        ),
      ),
    );
    await waitForScan(tester, () => find.byType(Image).evaluate().length == 2);
    expect(find.byTooltip('Hoàn tác'), findsNothing);
    expect(find.byTooltip('Làm lại'), findsNothing);
    await tester.tap(find.byType(Image).first);
    await tester.pumpAndSettle();
    for (final label in ['Hoàn tác', 'Làm lại']) {
      expect(
        tester
            .widget<IconButton>(
              find.widgetWithIcon(
                IconButton,
                label == 'Hoàn tác' ? Icons.undo_rounded : Icons.redo_rounded,
              ),
            )
            .onPressed,
        isNull,
      );
    }
    await tester.tap(find.byTooltip('Về danh sách trang'));
    await tester.pumpAndSettle();
    expect(find.textContaining('2 trang'), findsOneWidget);
    await tester.pumpWidget(const SizedBox.shrink());
  });

  testWidgets('Rename on the export sheet and return to the same document', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        home: ScanReviewPage(pages: [_page(230)], name: 'Hợp đồng'),
      ),
    );
    await waitForScan(tester, () => find.byType(Image).evaluate().length == 1);
    await tester.tap(find.text('Xuất PDF'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Hợp đồng').last);
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField), 'Biên bản 01');
    await tester.tap(find.text('Lưu'));
    await tester.pumpAndSettle();
    expect(find.text('Biên bản 01').hitTestable(), findsOneWidget);
    await tester.tap(find.byTooltip('Đóng'));
    await tester.pumpAndSettle();
    expect(find.text('Biên bản 01'), findsOneWidget);
    expect(find.text('Bản scan · 1 trang'), findsOneWidget);
  });

  testWidgets('Review a warning, hold to compare and crop near the top edge', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(home: ScanReviewPage(pages: [_page(208)])),
    );
    await waitForScan(tester, () => find.byType(Image).evaluate().length == 1);
    await tester.tap(find.text('Xuất PDF'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Trang 1 · Ít chữ'));
    await tester.pumpAndSettle();
    expect(find.text('Trang 1 / 1'), findsOneWidget);
    expect(find.text('Bộ lọc'), findsNothing);
    await tester.tap(find.text('Chỉnh'));
    await tester.pumpAndSettle();
    expect(find.text('Đặt lại tự động'), findsOneWidget);
    await tester.tap(find.text('Chỉnh'));
    await tester.pumpAndSettle();
    final gesture = await tester.startGesture(
      tester.getCenter(find.byType(InteractiveViewer)),
    );
    await tester.pump(const Duration(milliseconds: 650));
    await waitForScan(
      tester,
      () => find.text('Ảnh gốc sau khi cắt').evaluate().isNotEmpty,
    );
    await gesture.up();
    await tester.pumpAndSettle();
    expect(find.text('Ảnh gốc sau khi cắt'), findsNothing);
    await tester.tap(find.text('Cắt'));
    final handle = find.byKey(const ValueKey('crop-corner-0'));
    await waitForScan(tester, () => handle.evaluate().isNotEmpty);
    await tester.pumpAndSettle();
    final drag = await tester.startGesture(tester.getCenter(handle));
    await drag.moveBy(const Offset(20, 19));
    await tester.pump();
    await drag.moveBy(const Offset(8, 6));
    await tester.pump();
    expect(find.byType(ScanLoupe), findsOneWidget);
    final bounds = tester.getRect(find.byType(RawMagnifier));
    expect(bounds.top, greaterThanOrEqualTo(0));
    expect(bounds.contains(tester.getCenter(handle)), isFalse);
    await drag.cancel();
    await tester.pump();
    expect(find.byType(ScanLoupe), findsNothing);
    await tester.tap(find.text('Hủy'));
    await tester.pumpAndSettle();
    expect(find.text('Trang 1 / 1'), findsOneWidget);
  });

  testWidgets(
    'The scanned document: open a page, delete it, export, get the remaining page back',
    (tester) async {
      ScanDocument? result;
      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: Center(
                child: FilledButton(
                  onPressed: () async => result = await ScanReviewPage.open(
                    context,
                    [_page(230), _page(200)],
                    title: 'Bản scan',
                  ),
                  child: const Text('Mở'),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('Mở'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 500));
      expect(find.text('Bản scan · 2 trang'), findsOneWidget);

      // The pictures of the pages are drawn in an isolate.
      await waitForScan(
        tester,
        () => find.byType(Image).evaluate().length == 2,
      );
      expect(find.byType(Image), findsNWidgets(2));
      expect(find.text('1 · Ít chữ'), findsOneWidget);

      // Open the first page and delete it.
      await tester.tap(
        find
            .ancestor(
              of: find.byType(Image).first,
              matching: find.byType(GestureDetector),
            )
            .first,
      );
      await tester.pumpAndSettle();
      expect(find.text('Trang 1 / 2'), findsOneWidget);
      expect(find.textContaining('Trang gần như trống'), findsOneWidget);
      await tester.tap(find.text('Xóa'));
      await tester.pumpAndSettle();
      await tester.tap(find.widgetWithText(FilledButton, 'Xóa'));
      await tester.pumpAndSettle();
      expect(find.text('Trang 1 / 1'), findsOneWidget);
      await tester.tap(find.byTooltip('Hoàn tác'));
      await tester.pump();
      await waitForScan(
        tester,
        () =>
            find.byType(Image).evaluate().isNotEmpty &&
            find.byType(CircularProgressIndicator).evaluate().isEmpty,
      );
      expect(find.text('Trang 1 / 2'), findsOneWidget);
      await tester.tap(find.byTooltip('Làm lại'));
      await tester.pumpAndSettle();
      expect(find.text('Trang 1 / 1'), findsOneWidget);
      await tester.pageBack();
      await tester.pumpAndSettle();
      expect(find.text('Bản scan · 1 trang'), findsOneWidget);

      // Export: choose the size, then the pages come back.
      await tester.tap(find.text('Xuất PDF'));
      await tester.pumpAndSettle();
      expect(find.text('Trang 1 · Ít chữ'), findsOneWidget);
      await tester.tap(find.text('Vừa ảnh'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('PDF có thể tìm kiếm'));
      await tester.pumpAndSettle();
      expect(
        tester.widget<SwitchListTile>(find.byType(SwitchListTile)).value,
        isFalse,
      );
      await tester.tap(find.text('PDF có thể tìm kiếm'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Tạo PDF'));
      await tester.tap(find.text('Tạo PDF'));
      await waitForScan(tester, () => result != null);
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 500));
      expect(result, isNotNull);
      expect(result!.useServerOcr, isTrue);
      expect(result!.pageSize, ScanPageSize.fit);
      expect(result!.pages, hasLength(1));
      expect(img.decodeJpg(result!.pages.single), isNotNull);
    },
  );
}
