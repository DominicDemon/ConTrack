import 'dart:typed_data';
import 'package:dtc_digitizingcontract/pages/scans/scan_review_page.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;

Uint8List _page(int shade) {
  final page = img.Image(width: 60, height: 90);
  for (final p in page) { p..r = shade..g = shade..b = shade; }
  return img.encodeJpg(page);
}

void main() {
  testWidgets('The scanned document: open a page, delete it, export, get the remaining page back', (tester) async {
    List<Uint8List>? result;
    await tester.pumpWidget(MaterialApp(home: Builder(builder: (context) => Scaffold(body: Center(child: FilledButton(
      onPressed: () async => result = await ScanReviewPage.open(context, [_page(230), _page(200)], title: 'Bản scan'),
      child: const Text('Mở'),
    ))))));
    await tester.tap(find.text('Mở'));
    await tester.pump(); await tester.pump(const Duration(milliseconds: 500));
    expect(find.text('2 trang · bộ lọc Màu'), findsOneWidget);

    // The pictures of the pages are drawn in an isolate.
    await tester.runAsync(() => Future<void>.delayed(const Duration(seconds: 2)));
    await tester.pump();
    expect(find.byType(Image), findsNWidgets(2));

    // Open the first page and delete it.
    await tester.tap(find.byType(Image).first);
    await tester.pumpAndSettle();
    expect(find.text('Trang 1 / 2'), findsOneWidget);
    await tester.tap(find.text('Xóa'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Xóa'));
    await tester.pumpAndSettle();
    expect(find.text('Trang 1 / 1'), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();
    expect(find.text('1 trang · bộ lọc Màu'), findsOneWidget);

    // Export: choose the size, then the pages come back.
    await tester.tap(find.text('Xong'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tạo PDF'));
    await tester.runAsync(() => Future<void>.delayed(const Duration(seconds: 2)));
    await tester.pump(); await tester.pump(const Duration(milliseconds: 500));
    expect(result, isNotNull);
    expect(result, hasLength(1));
    expect(img.decodeJpg(result!.single), isNotNull);
  });
}
