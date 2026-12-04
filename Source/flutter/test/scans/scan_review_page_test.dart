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
  testWidgets('Reviewing a scan: delete a page, finish, get the remaining page back', (tester) async {
    List<Uint8List>? result;
    await tester.pumpWidget(MaterialApp(home: Builder(builder: (context) => Scaffold(body: Center(child: FilledButton(
      onPressed: () async => result = await ScanReviewPage.open(context, [_page(230), _page(200)]),
      child: const Text('Mở'),
    ))))));
    await tester.tap(find.text('Mở'));
    await tester.pump(); await tester.pump(const Duration(milliseconds: 500));
    expect(find.text('Xem lại bản scan · 2 trang'), findsOneWidget);
    expect(find.text('Đen trắng'), findsOneWidget);

    // The small pictures are drawn in an isolate.
    await tester.runAsync(() => Future<void>.delayed(const Duration(seconds: 2)));
    await tester.pump();
    expect(find.byType(Image), findsNWidgets(2));

    await tester.tap(find.byTooltip('Xóa trang').first);
    await tester.pump();
    expect(find.text('Xem lại bản scan · 1 trang'), findsOneWidget);

    await tester.tap(find.text('Xong (1 trang)'));
    await tester.runAsync(() => Future<void>.delayed(const Duration(seconds: 2)));
    await tester.pump(); await tester.pump(const Duration(milliseconds: 500));
    expect(result, isNotNull);
    expect(result, hasLength(1));
    expect(img.decodeJpg(result!.single), isNotNull);
  });
}
