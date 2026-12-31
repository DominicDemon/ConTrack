import 'dart:convert';
import 'dart:typed_data';

import 'package:dtc_digitizingcontract/main.dart' show navigatorKey;
import 'package:dtc_digitizingcontract/models/scans/signed_scan_dto.dart';
import 'package:dtc_digitizingcontract/services/scans/internal_api_client.dart';
import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  for (final action in ['Hủy', 'Vẫn lưu', 'Trùng file']) {
    testWidgets('Upload scan - $action', (tester) async {
      SharedPreferences.setMockInitialValues({});
      dotenv.loadFromString(
        envString: 'API_INTERNAL_BASE_URL=http://api.test/',
      );
      await tester.pumpWidget(
        MaterialApp(navigatorKey: navigatorKey, home: const Scaffold()),
      );
      final attempts = <String>[];
      final client = InternalApiClient(
        MockClient((request) async {
          if (request.url.path.endsWith('/auth/csrf')) {
            return http.Response('{"token":"t"}', 200);
          }
          attempts.add(utf8.decode(request.bodyBytes, allowMalformed: true));
          if (attempts.length > 1) return http.Response('{}', 200);
          return http.Response(
            jsonEncode({
              'message': 'Test',
              'code': action == 'Trùng file' ? 'scan_exact' : 'scan_similar',
            }),
            409,
          );
        }),
      );
      final sent = client.postFiles('/upload', [
        ScanFile(
          bytes: Uint8List.fromList([1, 2]),
          fileName: 'a.pdf',
          contentType: 'application/pdf',
        ),
      ]);
      final result = action == 'Vẫn lưu'
          ? expectLater(sent, completes)
          : expectLater(sent, throwsA(isA<InternalApiException>()));
      await tester.pumpAndSettle();
      if (action != 'Trùng file') {
        await tester.tap(find.text(action));
        await tester.pumpAndSettle();
      }
      await result;
      expect(attempts.first, isNot(contains('confirmSimilar')));
      expect(attempts.length, action == 'Vẫn lưu' ? 2 : 1);
      if (attempts.length == 2) {
        expect(attempts.last, contains('confirmSimilar'));
        expect(attempts.last, contains('a.pdf'));
      }
    });
  }
}
