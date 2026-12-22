import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:dtc_digitizingcontract/pages/scans/scan_file_actions.dart';

void main() {
  testWidgets('Preview and download are distinct and respect disabled state', (
    tester,
  ) async {
    final calls = <bool>[];
    Future<void> render(bool enabled) => tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: ScanFileActions(
            enabled: enabled,
            open: (save) async {
              calls.add(save);
            },
          ),
        ),
      ),
    );
    await render(true);
    await tester.tap(find.text('Xem'));
    await tester.tap(find.text('Tải về'));
    expect(calls, [false, true]);
    await render(false);
    await tester.tap(find.text('Xem'));
    await tester.tap(find.text('Tải về'));
    expect(calls, [false, true]);
  });
}
