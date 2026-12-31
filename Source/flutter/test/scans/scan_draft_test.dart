import 'dart:convert';

import 'package:dtc_digitizingcontract/pages/scans/scan_review_page.dart';
import 'package:dtc_digitizingcontract/services/session.dart';
import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:image/image.dart' as img;
import 'package:dtc_digitizingcontract/services/scans/scan_draft.dart';
import 'package:dtc_digitizingcontract/utils/scan_filters.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  final messenger =
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
  final storage = <String, Map<String, Uint8List>>{};
  var writes = 0, reads = 0;
  var failIndex = false;
  late DraftPage first, second;
  void resetPhotos() {
    first = DraftPage(
      Uint8List.fromList([1, 2, 3]),
      const [.1, .1, .9, .1, .9, .9, .1, .9],
      turns: 1,
      filter: ScanFilter.soft,
      brightness: .2,
      contrast: -.1,
    );
    second = DraftPage(Uint8List.fromList([7, 8]), null);
  }

  ScanDraft draft(List<DraftPage> pages) =>
      ScanDraft('Hợp đồng A', ScanPageSize.letter, ScanFilter.strong, pages);

  setUp(() {
    resetPhotos();
    reads = 0;
    storage.clear();
    writes = 0;
    failIndex = false;
    messenger.setMockMethodCallHandler(ScanDraftStore.channel, (call) async {
      final args = call.arguments as Map;
      final files = storage.putIfAbsent(args['scope'], () => {});
      final String name = args['name'] ?? 'index';
      switch (call.method) {
        case 'available':
          return (args['names'] as List).every(files.containsKey);
        case 'read':
          if (name != 'index') reads++;
          return files[name];
        case 'write':
          if (name == 'index') {
            if (failIndex) throw PlatformException(code: 'DRAFT_STORAGE');
            files.removeWhere(
              (k, v) => k != 'index' && !(args['keep'] as List).contains(k),
            );
          } else {
            expect(name, matches(RegExp(r'^[a-f0-9]{32}$')));
            writes++;
          }
          files[name] = args['bytes'];
          return null;
        case 'complete':
          if (failIndex) throw PlatformException(code: 'DRAFT_STORAGE');
          if (files.containsKey('index') &&
              jsonDecode(utf8.decode(files['index']!))['token'] ==
                  args['token']) {
            files.clear();
          }
          return null;
        case 'clear':
          files.clear();
          return null;
        default:
          throw UnsupportedError(call.method);
      }
    });
  });
  tearDown(
    () => messenger.setMockMethodCallHandler(ScanDraftStore.channel, null),
  );

  test(
    'Restore source pages, crop, rotation, filter and adjustments in order',
    () async {
      await ScanDraftStore('alice/A').save(draft([first, second]));
      final saved = (await ScanDraftStore('alice/A').load())!;
      expect(saved.name, 'Hợp đồng A');
      expect(saved.size, ScanPageSize.letter);
      expect(saved.filter, ScanFilter.strong);
      expect(await saved.pages.first.photo.read(), orderedEquals([1, 2, 3]));
      expect(await saved.pages.last.photo.read(), orderedEquals([7, 8]));
      expect(saved.pages.first.corners, first.corners);
      expect(saved.pages.first.turns, 1);
      expect(saved.pages.first.filter, ScanFilter.soft);
      expect(saved.pages.first.brightness, .2);
      expect(saved.pages.first.contrast, -.1);
      expect(saved.pages.last.filter, isNull);
    },
  );

  test(
    'Failure keeps the same draft and retry clears it only after upload',
    () async {
      final store = ScanDraftStore('a');
      await store.save(draft([first]));
      final receipt = store.receipt!;
      await expectLater(
        ScanDraftStore.upload(receipt, () async => throw StateError('offline')),
        throwsStateError,
      );
      expect((await store.load())!.name, 'Hợp đồng A');
      expect(store.receipt, receipt);
      expect(await ScanDraftStore.upload(receipt, () async => 42), 42);
      expect(await store.load(), isNull);
      expect(store.receipt, isNull);
      resetPhotos();
      await store.save(draft([first]));
      expect(await ScanDraftStore('a').load(), isNotNull);
    },
  );

  test('Late success cannot discard the next revision', () async {
    final store = ScanDraftStore('a');
    await store.save(draft([first]));
    await ScanDraftStore.upload(store.receipt!, () async {
      await store.save(draft([first, second]));
    });
    expect((await store.load())!.pages, hasLength(2));
  });

  test('A cleanup error does not turn upload success into a retry', () async {
    final store = ScanDraftStore('a');
    await store.save(draft([first]));
    failIndex = true;
    expect(
      await ScanDraftStore.upload(store.receipt!, () async => 'saved'),
      'saved',
    );
    expect(await store.load(), isNotNull);
  });

  test('Different accounts and documents have separate drafts', () async {
    await ScanDraftStore('alice/A').save(draft([first]));
    expect(await ScanDraftStore('alice/B').load(), isNull);
    expect(await ScanDraftStore('bob/A').load(), isNull);
  });

  test(
    'Reordering does not resend photos and deleted photos are removed',
    () async {
      final store = ScanDraftStore('a');
      await store.save(draft([first, second]));
      await store.save(draft([second, first]));
      expect(writes, 2);
      expect(
        await (await store.load())!.pages.first.photo.read(),
        orderedEquals([7, 8]),
      );
      await store.save(draft([first]));
      expect(storage['a']!.length, 2);
      await store.save(null);
      expect(storage['a'], isEmpty);
    },
  );

  test('A failed save does not destroy the last complete draft', () async {
    final store = ScanDraftStore('a');
    await store.save(draft([first]));
    failIndex = true;
    await expectLater(
      store.save(draft([second])),
      throwsA(isA<PlatformException>()),
    );
    expect(second.photo.inMemory, isTrue);
    expect(await second.photo.read(), orderedEquals([7, 8]));
    failIndex = false;
    expect(
      await (await store.load())!.pages.single.photo.read(),
      orderedEquals([1, 2, 3]),
    );
    await store.save(draft([second]));
    expect(
      await (await store.load())!.pages.single.photo.read(),
      orderedEquals([7, 8]),
    );
  });

  test(
    'Sixty photos are released after commit and restored on demand in order',
    () async {
      final store = ScanDraftStore('a');
      final pages = List.generate(
        60,
        (i) => DraftPage(Uint8List(64 * 1024)..[0] = i, null),
      );
      await store.save(draft(pages));
      expect(pages.where((p) => p.photo.inMemory), isEmpty);
      expect(writes, 60);
      final reopened = (await ScanDraftStore('a').load())!;
      expect(reads, 0);
      expect(reopened.pages.where((p) => p.photo.inMemory), isEmpty);
      for (final index in [59, 0, 18]) {
        expect((await reopened.pages[index].photo.read()).first, index);
      }
      expect(reads, 3);
      expect(reopened.pages.where((p) => p.photo.inMemory), isEmpty);
    },
  );

  test(
    'Deleted page can be undone without keeping original in memory',
    () async {
      final store = ScanDraftStore('a');
      await store.save(draft([first]));
      await store.save(draft([]), history: {first.photo});
      expect(first.photo.inMemory, isFalse);
      expect((await ScanDraftStore('a').load())!.pages, isEmpty);
      await store.save(draft([first]));
      expect(writes, 1);
      expect(await first.photo.read(), orderedEquals([1, 2, 3]));
      await store.save(draft([second]));
      expect(storage['a']!.length, 2);
      await expectLater(first.photo.read(), throwsFormatException);
    },
  );

  test('A missing page is reported, never silently skipped', () async {
    final store = ScanDraftStore('a');
    await store.save(draft([first, second]));
    storage['a']!.remove(storage['a']!.keys.firstWhere((s) => s != 'index'));
    await expectLater(store.load(), throwsFormatException);
  });

  testWidgets(
    'Android offers the matching draft and restores the document editor',
    (tester) async {
      dotenv.loadFromString(
        envString: 'API_INTERNAL_BASE_URL=http://local.test',
      );
      SessionService.current = const AppSession(
        role: UserRole.customer,
        name: 'T',
        account: 'test',
        scanOwnerId: '31',
      );
      addTearDown(() => SessionService.current = null);
      final scope = jsonEncode([
        'http://local.test',
        'customer',
        '31',
        'customer/40',
      ]);
      final photo = img.encodeJpg(img.Image(width: 80, height: 110));
      await ScanDraftStore(scope).save(draft([DraftPage(photo, null)]));
      await tester.pumpWidget(
        const MaterialApp(
          home: ScanReviewPage(pages: [], draftKey: 'customer/40'),
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));
      expect(find.text('Tiếp tục bản scan trước?'), findsOneWidget);
      await tester.tap(find.text('Khôi phục'));
      await tester.pump();
      await tester.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 450)),
      );
      await tester.pump(const Duration(milliseconds: 400));
      expect(find.text('Hợp đồng A'), findsOneWidget);
      expect(find.textContaining('1 trang · Màu đậm'), findsOneWidget);
      await tester.tap(find.text('Xuất PDF'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Tạo PDF'));
      await tester.tap(find.text('Tạo PDF'));
      await tester.pump();
      await tester.runAsync(
        () => Future<void>.delayed(const Duration(seconds: 1)),
      );
      await tester.pump(const Duration(milliseconds: 400));
      expect(
        await (await ScanDraftStore(scope).load())!.pages.single.photo.read(),
        orderedEquals(photo),
      );
      await tester.pumpWidget(const SizedBox());
    },
  );

  test('Final discard wins over queued snapshots', () async {
    final store = ScanDraftStore('a');
    await Future.wait([
      store.save(draft([first])),
      store.save(draft([first, second])),
      store.save(null),
    ]);
    expect(await store.load(), isNull);
  });
}
