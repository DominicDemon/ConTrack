import 'dart:convert';

import 'package:dtc_digitizingcontract/pages/scans/scan_file_viewer.dart';
import 'package:dtc_digitizingcontract/services/scans/customer_scan_api.dart';
import 'package:dtc_digitizingcontract/services/scans/internal_api_client.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;

final _png = base64Decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==');

void main() {
  setUp(RememberedFileKey.forget);
  tearDown(RememberedFileKey.forget);

  Future<List<String?>> start(WidgetTester tester) async {
    final sent = <String?>[];
    await tester.pumpWidget(MaterialApp(home: Builder(builder: (context) => TextButton(
      onPressed: () => openStaffScan(context, fileName: 'ban-ky.png', download: (key) async {
        sent.add(key);
        if (key == null) throw InternalApiException(statusCode: 400, message: 'Hãy nhập key của bạn.', code: 'FileKeyRequired');
        if (key != 'dung') throw InternalApiException(statusCode: 400, message: 'Key không đúng.', code: 'FileKeyWrong');
        return http.Response.bytes(_png, 200, headers: {'content-type': 'image/png'});
      }),
      child: const Text('Xem'),
    ))));
    await tester.tap(find.text('Xem'));
    await tester.pumpAndSettle();
    return sent;
  }

  testWidgets('an encrypted scan asks for the key, again when it is wrong, then is shown', (tester) async {
    final sent = await start(tester);
    await tester.enterText(find.byType(TextField), 'sai');
    await tester.tap(find.text('Mở'));
    await tester.pumpAndSettle();
    expect(find.text('Key không đúng.'), findsOneWidget);
    expect(RememberedFileKey.value, '');

    await tester.enterText(find.byType(TextField), 'dung');
    await tester.tap(find.text('Mở'));
    await tester.pumpAndSettle();
    expect(find.byType(ScanFileViewerPage), findsOneWidget);
    expect(sent, [null, 'sai', 'dung']);
    expect(RememberedFileKey.value, 'dung');
  });

  testWidgets('cancelling the key opens nothing', (tester) async {
    await start(tester);
    await tester.tap(find.text('Hủy'));
    await tester.pumpAndSettle();
    expect(find.byType(ScanFileViewerPage), findsNothing);
  });
}
