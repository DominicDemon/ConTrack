import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:dtc_digitizingcontract/main.dart';

void main() {
  setUp(() {
    // No real server: the test binding answers every HTTP call with 400, so the app finds no session.
    dotenv.loadFromString(envString: 'API_BASE_URL=http://api.test/api');
  });

  testWidgets('without a session the start screen offers both sign ins', (WidgetTester tester) async {
    await tester.pumpWidget(const MyApp());
    for (var i = 0; i < 20 && find.text('Đăng nhập ngay').evaluate().isEmpty; i++) {
      await tester.pump(const Duration(milliseconds: 100));
    }

    expect(find.text('Đăng nhập ngay'), findsOneWidget);
    expect(find.text('Tải bản ký giấy'), findsOneWidget);

    await tester.pumpWidget(const SizedBox());
    await tester.pump(const Duration(seconds: 5));
  });
}
