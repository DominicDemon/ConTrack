import 'package:dtc_digitizingcontract/widgets/collapsible_text.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  Future<void> show(WidgetTester tester, String text) => tester.pumpWidget(
    MaterialApp(
      home: Scaffold(
        body: SingleChildScrollView(
          child: SizedBox(
            width: 300,
            child: CollapsibleText(TextSpan(text: text)),
          ),
        ),
      ),
    ),
  );

  testWidgets('A long note shows three lines until it is opened', (
    tester,
  ) async {
    await show(tester, 'ghi chú dài ' * 330);
    final closed = tester.getSize(find.byType(CollapsibleText)).height;
    expect(closed, lessThan(130));

    await tester.tap(find.text('Xem thêm'));
    await tester.pump();
    expect(
      tester.getSize(find.byType(CollapsibleText)).height,
      greaterThan(1000),
    );

    await tester.ensureVisible(find.text('Thu gọn'));
    await tester.tap(find.text('Thu gọn'));
    await tester.pump();
    expect(tester.getSize(find.byType(CollapsibleText)).height, closed);
  });

  testWidgets('A short note has no button', (tester) async {
    await show(tester, 'Hợp đồng thuê xe');
    expect(find.byType(TextButton), findsNothing);
  });
}
