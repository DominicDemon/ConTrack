import 'dart:typed_data';

import 'package:dtc_digitizingcontract/services/scans/scan_draft.dart';
import 'package:dtc_digitizingcontract/services/scans/scan_history.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  final a = DraftPage(Uint8List.fromList([1]), null);
  final b = DraftPage(Uint8List.fromList([2]), null);
  final adjusted = DraftPage.fromPhoto(
    a.photo,
    [.1, .1, .9, .1, .9, .9, .1, .9],
    turns: 1,
    filter: ScanFilter.soft,
    brightness: .2,
    contrast: .3,
  );
  ScanDraft draft(List<DraftPage> pages) =>
      ScanDraft('A', ScanPageSize.a4, ScanFilter.auto, pages);
  test(
    'Undo and redo grouped edits, order and deletion without cloning sources',
    () {
      final history = ScanHistory()
        ..start(draft([a, b]))
        ..record(draft([adjusted, b]))
        ..record(draft([b, adjusted]))
        ..record(draft([b]));
      expect(history.retained, unorderedEquals([a.photo, b.photo]));
      expect(history.step(redo: false)!.pages, [b, adjusted]);
      expect(history.step(redo: false)!.pages, [adjusted, b]);
      expect(history.step(redo: false)!.pages, [a, b]);
      expect(history.step(redo: false), isNull);
      final restored = history.step(redo: true)!.pages.first;
      expect(restored.photo, same(a.photo));
      expect(restored.turns, 1);
      expect(restored.corners, adjusted.corners);
      expect(restored.filter, ScanFilter.soft);
      expect(restored.brightness, .2);
      expect(restored.contrast, .3);
      history.record(draft([adjusted, b]));
      expect(history.canRedo, isTrue);
      history.record(draft([a]));
      expect(history.canRedo, isFalse);
    },
  );
  test('Drop expired undo states and release their source references', () {
    final history = ScanHistory()..start(draft([a]));
    for (var i = 0; i <= ScanHistory.maxSteps; i++) {
      history.record(
        draft([
          DraftPage(Uint8List.fromList([i]), null),
        ]),
      );
    }
    expect(history.retained.contains(a.photo), isFalse);
    var count = 0;
    while (history.step(redo: false) != null) {
      count++;
    }
    expect(count, ScanHistory.maxSteps);
  });
}
