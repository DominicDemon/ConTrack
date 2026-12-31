import 'dart:convert';
import 'dart:math';

import 'package:flutter/services.dart';
import 'package:flutter/foundation.dart' show debugPrint;

import '../../utils/scan_filters.dart';
import '../../utils/scan_pdf_builder.dart';

/// Share the original between camera, editor and undo history. After a
/// successful index commit Android can read the encrypted photo on demand.
/// Other platforms, and failed saves, keep their original bytes.
class ScanPhoto {
  Uint8List? _bytes;
  Future<Uint8List> Function()? _reader;
  ScanPhoto(Uint8List bytes) : _bytes = bytes;
  ScanPhoto._stored(this._reader);

  bool get inMemory => _bytes != null;

  Future<Uint8List> read() =>
      _bytes == null ? _reader!() : Future.value(_bytes!);

  void _release(Future<Uint8List> Function() reader) {
    _reader = reader;
    _bytes = null;
  }
}

class DraftPage {
  final ScanPhoto photo;
  final List<double>? corners;
  final int turns;
  final ScanFilter? filter;
  final double brightness, contrast;

  DraftPage(
    Uint8List bytes,
    this.corners, {
    this.turns = 0,
    this.filter,
    this.brightness = 0,
    this.contrast = 0,
  }) : photo = ScanPhoto(bytes);

  const DraftPage.fromPhoto(
    this.photo,
    this.corners, {
    this.turns = 0,
    this.filter,
    this.brightness = 0,
    this.contrast = 0,
  });
}

class ScanDraft {
  final String name;
  final ScanPageSize size;
  final ScanFilter filter;
  final List<DraftPage> pages;
  const ScanDraft(this.name, this.size, this.filter, this.pages);
}

/// The native store writes one photo at a time. Editing a corner or changing
/// order only rewrites the small index. Stale queued snapshots are skipped.
class ScanDraftStore {
  static const channel = MethodChannel('com.contrack/scan_draft');
  final String scope;
  final _random = Random.secure();
  final _ids = Expando<String>();
  Set<String> _stored = {};
  Future<void> _tail = Future.value();
  int _revision = 0;
  DraftReceipt? _receipt;
  DraftReceipt? get receipt => _receipt;

  /// A request can complete long after the user started another edit.
  /// The native store compares the index token and clears it on its own queue.
  static Future<T> upload<T>(
    DraftReceipt? receipt,
    Future<T> Function() send,
  ) async {
    final result = await send();
    if (receipt != null) {
      try {
        await channel.invokeMethod<void>('complete', {
          'scope': receipt.scope,
          'token': receipt.token,
        });
      } on PlatformException {
        // Cleanup failure must never make the user re-submit a successful upload.
        debugPrint('Scan uploaded. Draft cleanup was deferred.');
      } on MissingPluginException {
        debugPrint('Scan uploaded. Draft storage is unavailable.');
      }
    }
    return result;
  }

  ScanDraftStore(this.scope);

  Future<Uint8List?> _read(String name) =>
      channel.invokeMethod<Uint8List>('read', {'scope': scope, 'name': name});

  Future<Uint8List> _photo(String id) async {
    final bytes = await _read(id);
    if (bytes == null || bytes.isEmpty) {
      throw const FormatException('Thiếu trang trong bản nháp.');
    }
    return bytes;
  }

  // Do not capture a draft, its page list or its byte buffers in each reader.
  Future<Uint8List> Function() _reader(String id) =>
      () => _photo(id);

  Future<ScanDraft?> load() async {
    await _tail;
    final bytes = await _read('index');
    if (bytes == null) {
      _receipt = null;
      _stored.clear();
      return null;
    }
    final meta = jsonDecode(utf8.decode(bytes)) as Map;
    final token = meta['token'];
    _receipt = token is String ? (scope: scope, token: token) : null;
    final pages = <DraftPage>[];
    final entries = meta['pages'] as List;
    final available = await channel.invokeMethod<bool>('available', {
      'scope': scope,
      'names': [for (final p in entries) p['id'] as String],
    });
    if (available != true) {
      throw const FormatException('Thiếu trang trong bản nháp.');
    }
    for (final p in entries) {
      final id = p['id'] as String;
      final photo = ScanPhoto._stored(_reader(id));
      _ids[photo] = id;
      _stored.add(id);
      pages.add(
        DraftPage.fromPhoto(
          photo,
          (p['corners'] as List?)?.cast<double>(),
          turns: p['turns'] as int,
          filter: p['filter'] == null
              ? null
              : ScanFilter.values.byName(p['filter']),
          brightness: (p['brightness'] as num).toDouble(),
          contrast: (p['contrast'] as num).toDouble(),
        ),
      );
    }
    return ScanDraft(
      meta['name'],
      ScanPageSize.values.byName(meta['size']),
      ScanFilter.values.byName(meta['filter']),
      pages,
    );
  }

  Future<void> save(ScanDraft? draft, {Set<ScanPhoto> history = const {}}) {
    final revision = ++_revision;
    final task = _tail.then((_) async {
      if (revision != _revision) return;
      if (draft == null || (draft.pages.isEmpty && history.isEmpty)) {
        await channel.invokeMethod<void>('clear', {'scope': scope});
        _stored.clear();
        _receipt = null;
        return;
      }
      final keep = <String>{};
      final pages = <Map<String, Object?>>[];
      // Keep undo sources on disk, outside the visible manifest. A normal
      // save on exit drops them. Neither undo nor redo copies original images.
      final photos = {...draft.pages.map((page) => page.photo), ...history};
      for (final photo in photos) {
        final id = _ids[photo] ??= List.generate(
          16,
          (_) => _random.nextInt(256).toRadixString(16).padLeft(2, '0'),
        ).join();
        if (!_stored.contains(id)) {
          await channel.invokeMethod<void>('write', {
            'scope': scope,
            'name': id,
            'bytes': await photo.read(),
          });
        }
        keep.add(id);
      }
      for (final p in draft.pages) {
        final id = _ids[p.photo]!;
        pages.add({
          'id': id,
          'corners': p.corners,
          'turns': p.turns,
          'filter': p.filter?.name,
          'brightness': p.brightness,
          'contrast': p.contrast,
        });
      }
      final token = List.generate(
        16,
        (_) => _random.nextInt(256).toRadixString(16).padLeft(2, '0'),
      ).join();
      final index = jsonEncode({
        'token': token,
        'name': draft.name,
        'size': draft.size.name,
        'filter': draft.filter.name,
        'pages': pages,
      });
      await channel.invokeMethod<void>('write', {
        'scope': scope,
        'name': 'index',
        'bytes': Uint8List.fromList(utf8.encode(index)),
        'keep': keep.toList(),
      });
      _stored = keep;
      for (final photo in photos) {
        if (photo.inMemory) photo._release(_reader(_ids[photo]!));
      }
      _receipt = (scope: scope, token: token);
    });
    _tail = task.catchError((Object _) {});
    return task;
  }
}
