import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'package:dtc_digitizingcontract/main.dart';

void main() {
  setUp(() {
    // No real server: the test binding answers every HTTP call with 400, so the app finds no session.
    SharedPreferences.setMockInitialValues({});
    dotenv.loadFromString(envString: 'API_BASE_URL=http://api.test/api');
  });

  testWidgets(
    'without a session the app opens on the one sign-in for customers and employees',
    (WidgetTester tester) async {
      await tester.pumpWidget(const MyApp());
      for (
        var i = 0;
        i < 100 && find.text('SĐT hoặc tên đăng nhập').evaluate().isEmpty;
        i++
      ) {
        await tester.pump(const Duration(milliseconds: 100));
      }

      expect(find.text('SĐT hoặc tên đăng nhập'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, 'Đăng nhập'), findsOneWidget);

      await tester.pumpWidget(const SizedBox());
      await tester.pump(const Duration(seconds: 5));
    },
  );
}
