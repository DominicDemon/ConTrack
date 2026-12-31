import 'dart:convert';
import 'dart:math' as math;
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'scan_overlays.dart';
import 'package:share_plus/share_plus.dart';
import '../../config/app_config.dart';
import '../../services/session.dart';
import '../../services/scans/scan_draft.dart';
import '../../services/scans/scan_history.dart';
import '../../services/scans/searchable_pdf.dart';
import '../../utils/app_toast.dart';
import '../../utils/scan_filters.dart';
import '../../utils/scan_quality.dart';
import '../../utils/scan_pdf_builder.dart';
import 'document_camera_page.dart';
import 'scan_camera_controls.dart';

part 'scan_export_sheet.dart';

Color _scanSurface(BuildContext context) =>
    Theme.of(context).brightness == Brightness.dark
    ? Theme.of(context).colorScheme.surface
    : Colors.white;

ButtonStyle _scanActionStyle(BuildContext context) => FilledButton.styleFrom(
  foregroundColor: Theme.of(context).colorScheme.onPrimary,
  backgroundColor: Theme.of(context).colorScheme.primary,
  minimumSize: const Size(0, 50),
  padding: const EdgeInsets.symmetric(horizontal: 14),
  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(15)),
  textStyle: Theme.of(
    context,
  ).textTheme.labelLarge?.copyWith(fontSize: 16, fontWeight: FontWeight.w600),
);

// The scan flow of document scanner apps: the camera finds the paper's edges and takes the pages, the pages come up as a
// document, each page can be cropped by its four corners, given a filter, turned, retaken or deleted, the pages can be put
// in another order, and the document is exported as a PDF in the size chosen.

/// One page of the document: the photo as taken plus what the user changed.
class _Page extends ChangeNotifier {
  _Page(this.source) : id = UniqueKey();
  _Page.captured(CapturedPage page) : source = page.photo, id = UniqueKey() {
    apply(page);
  }
  void apply(DraftPage page) {
    source = page.photo;
    corners = page.corners;
    turns = page.turns;
    filter = page.filter;
    brightness = page.brightness;
    contrast = page.contrast;
  }

  CapturedPage get captured => CapturedPage.fromPhoto(
    source,
    corners,
    turns: turns,
    filter: filter,
    brightness: brightness,
    contrast: contrast,
  );
  final Key id;
  ScanPhoto source;

  /// The paper's corners in the photo (see [ScanPageEdit.corners]); null keeps the whole photo.
  List<double>? corners;
  int turns = 0;

  /// Null follows the filter chosen for the whole document.
  ScanFilter? filter;

  /// Brightness and contrast set by hand, from -1 to 1.
  double brightness = 0, contrast = 0;
  Uint8List? preview;
  PageQuality? quality;
  bool failed = false;
  void updatePreview(({Uint8List bytes, PageQuality quality}) result) {
    preview = result.bytes;
    quality = result.quality;
    failed = false;
    notifyListeners();
  }

  void fail() {
    failed = true;
    preview = null;
    quality = null;
    notifyListeners();
  }

  int version = 0;
}

({String label, String advice})? _warning(List<_Page> pages, int index) {
  final page = pages[index];
  if (page.failed) {
    return (
      label: 'Lỗi ảnh',
      advice: 'Không đọc được ảnh. Hãy chụp lại hoặc xóa trang này.',
    );
  }
  final quality = page.quality;
  if (quality == null) return null;
  final warning = quality.warning;
  for (var i = 0; i < index; i++) {
    final previous = pages[i].quality;
    if (previous != null && quality.resembles(previous)) {
      return (
        label: 'Giống trang ${i + 1}',
        advice:
            'Có thể trùng trang ${i + 1}. Hãy đối chiếu nội dung trước khi xóa.',
      );
    }
  }
  return warning == null
      ? null
      : (label: warning.label, advice: warning.advice);
}

/// What the export sheet does with the PDF: hand it back, share it, or save it on the phone.
enum _Export { done, share, save, review }

enum _Quality {
  high('Cao', 'Giữ rõ chữ nhỏ và chữ ký.', 3508, 88),
  medium('Vừa', 'Cân bằng độ nét và dung lượng.', 2480, 80),
  small('Nhỏ', 'Tệp nhẹ hơn, chữ nhỏ có thể kém rõ.', 1654, 70);

  final String label, hint;
  final int maxSide, quality;
  const _Quality(this.label, this.hint, this.maxSide, this.quality);
}

/// The document being scanned. Returns the finished pages (JPEG) in order with the document's name and page size, or null
/// when the user leaves without finishing.
class ScanReviewPage extends StatefulWidget {
  final List<Uint8List> pages;
  final List<PlatformFile> imports;

  /// What is being scanned ("Bản ký giấy"), shown above the document's name.
  final String title;

  /// The document's name to start with; by default "Scan" and the date and time.
  final String? name;

  /// Opens the camera first, as a scanner app does when a new scan starts.
  final bool startWithCamera;
  final String? draftKey;
  final DraftReceipt? previous;
  const ScanReviewPage({
    super.key,
    required this.pages,
    this.imports = const [],
    this.title = 'Bản scan',
    this.name,
    this.draftKey,
    this.previous,
    this.startWithCamera = false,
  });

  static bool get scannerAvailable =>
      !kIsWeb &&
      (defaultTargetPlatform == TargetPlatform.android ||
          defaultTargetPlatform == TargetPlatform.iOS);

  /// Opens pages already taken (or picked) as a document.
  static Future<ScanDocument?> open(
    BuildContext context,
    List<Uint8List> pages, {
    List<PlatformFile> imports = const [],
    String? title,
    String? name,
    String? draftKey,
    DraftReceipt? previous,
  }) => Navigator.push<ScanDocument>(
    context,
    MaterialPageRoute(
      builder: (_) => ScanReviewPage(
        pages: pages,
        title: title ?? 'Bản scan',
        draftKey: draftKey,
        previous: previous,
        name: name,
        imports: imports,
      ),
    ),
  );

  /// A new scan: the camera opens at once, then the document. [pages] are pages kept from before.
  static Future<ScanDocument?> scan(
    BuildContext context, {
    List<Uint8List> pages = const [],
    String? title,
    String? name,
    String? draftKey,
    DraftReceipt? previous,
  }) => Navigator.push<ScanDocument>(
    context,
    MaterialPageRoute(
      builder: (_) => ScanReviewPage(
        pages: pages,
        title: title ?? 'Bản scan',
        draftKey: draftKey,
        previous: previous,
        name: name,
        startWithCamera: scannerAvailable,
      ),
    ),
  );

  /// The camera: it outlines the paper, takes the page by itself when it holds still, and takes up to [pages] pages.
  static Future<CameraResult?> capture(
    BuildContext context, {
    int pages = ScanDocument.maxPages,
    QuickEditor? editor,
    ValueChanged<List<CapturedPage>>? onBatch,
  }) async {
    if (!scannerAvailable) return null;
    final result = await DocumentCameraPage.open(
      context,
      maxPages: pages,
      editor: editor,
      onBatch: onBatch,
    );
    return result == null || result.pages.isEmpty ? null : result;
  }

  @override
  State<ScanReviewPage> createState() => _ScanReviewPageState();
}

class _ScanReviewPageState extends State<ScanReviewPage> {
  late final List<_Page> _pages = [
    for (final bytes in widget.pages) _Page(ScanPhoto(bytes)),
  ];
  ScanFilter _filter = ScanFilter.auto;
  bool _finishing = false;

  /// While the server reads the text of the pages for the PDF.
  bool _readingText = false;
  int _exportPage = 0;
  late String _name = widget.name ?? _defaultName();
  ScanPageSize _pageSize = ScanPageSize.a4;

  static String _defaultName() {
    final now = DateTime.now();
    String two(int v) => v.toString().padLeft(2, '0');
    return 'Scan ${two(now.day)}-${two(now.month)}-${now.year} ${two(now.hour)}.${two(now.minute)}';
  }

  Future<void> _rename() async {
    final controller = TextEditingController(text: _name);
    final name = await showDialog<String>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Đổi tên tài liệu'),
        content: TextField(
          controller: controller,
          autofocus: true,
          maxLength: 120,
          decoration: const InputDecoration(labelText: 'Tên'),
          onSubmitted: (v) => Navigator.pop(context, v),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Hủy'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, controller.text),
            child: const Text('Lưu'),
          ),
        ],
      ),
    );
    if (name != null && name.trim().isNotEmpty && mounted) {
      setState(() => _name = name.trim());
      _snapshot();
    }
  }

  ScanDraftStore? _store;
  final _history = ScanHistory();
  bool _opening = false;
  bool _draftWarning = false;

  @override
  void initState() {
    super.initState();
    _history.start(_draft([]));
    final session = SessionService.current;
    if (!kIsWeb &&
        defaultTargetPlatform == TargetPlatform.android &&
        widget.draftKey != null &&
        session != null &&
        (session.scanOwnerId?.isNotEmpty ?? false)) {
      _store = ScanDraftStore(
        jsonEncode([
          AppConfig.internalApiBaseUrl,
          session.role.name,
          session.scanOwnerId,
          widget.draftKey,
        ]),
      );
      _opening = true;
    }
    if (_store == null && !widget.startWithCamera && widget.imports.isEmpty) {
      for (final page in _pages) {
        _refresh(page);
      }
    } else {
      WidgetsBinding.instance.addPostFrameCallback((_) => _begin());
    }
  }

  Future<void> _begin() async {
    if (!mounted) return;
    ScanDraft? draft;
    try {
      draft = await _store?.load();
    } catch (_) {
      if (!mounted) return;
      AppToast.error(
        context,
        'Bản nháp không còn đầy đủ. Hãy kiểm tra lại các trang trước khi lưu.',
      );
    }
    if (!mounted) return;
    if (draft != null && draft.pages.isNotEmpty) {
      final same =
          widget.previous != null && widget.previous == _store?.receipt;
      final restore = same
          ? true
          : await showDialog<bool>(
              context: context,
              builder: (dialog) => AlertDialog(
                title: const Text('Tiếp tục bản scan trước?'),
                content: Text(
                  '${draft!.name} · ${draft.pages.length} trang'
                  '${_pages.isEmpty ? '' : '\nBản nháp sẽ thay thế các trang đang chọn.'}',
                ),
                actions: [
                  TextButton(
                    onPressed: () => Navigator.pop(dialog, false),
                    child: const Text('Bỏ bản nháp'),
                  ),
                  FilledButton(
                    onPressed: () => Navigator.pop(dialog, true),
                    child: const Text('Khôi phục'),
                  ),
                ],
              ),
            );
      if (!mounted) return;
      if (restore == null) {
        Navigator.pop(context);
        return;
      }
      if (restore) {
        // When adding more images, reuse the original pixels and edits for existing pages.
        final extra = same
            ? _pages.skip(draft.pages.length).toList()
            : <_Page>[];
        _name = draft.name;
        _filter = draft.filter;
        _pageSize = draft.size;
        _pages
          ..clear()
          ..addAll(
            draft.pages.map(
              (p) => _Page(p.photo)
                ..corners = p.corners
                ..turns = p.turns
                ..filter = p.filter
                ..brightness = p.brightness
                ..contrast = p.contrast,
            ),
          );
        _history.start(_draft([]));
        _pages.addAll(extra);
        setState(() => _opening = false);
        if (extra.isNotEmpty) _snapshot();
        for (final page in _pages) {
          _refresh(page);
        }
        if (same && widget.startWithCamera) await _scanMore();
        if (same && widget.imports.isNotEmpty) await _import(widget.imports);
        return;
      }
      await _persist(null);
    }
    if (!mounted) return;
    setState(() => _opening = false);
    for (final page in _pages) {
      _refresh(page);
    }
    if (_pages.isNotEmpty) _snapshot();
    if (widget.imports.isNotEmpty) await _import(widget.imports);
    if (!mounted) return;
    if (widget.startWithCamera) {
      await _scanMore();
      if (mounted && _pages.isEmpty) Navigator.pop(context);
    }
  }

  Future<bool> _persist(ScanDraft? draft, {bool editing = false}) async {
    try {
      await _store?.save(
        draft,
        history: editing ? _history.retained : const {},
      );
      return true;
    } catch (_) {
      if (mounted && !_draftWarning) {
        _draftWarning = true;
        AppToast.error(
          context,
          'Không cập nhật được bản nháp trên máy. Hãy lưu PDF trước khi thoát.',
        );
      }
      return false;
    }
  }

  void _snapshot([List<CapturedPage>? batch]) {
    if (_opening || !mounted) return;
    final state = _draft(batch ?? const []);
    if (batch == null) _history.record(state);
    if (_store != null) _persist(state, editing: true);
  }

  ScanDraft _draft(List<CapturedPage> batch) => ScanDraft(
    _name,
    _pageSize,
    _filter,
    [..._pages.map((p) => p.captured), ...batch],
  );

  // Return the affected page so the editor can follow an undo across a
  // removal or reorder. Reuse previews when their pixels have not changed.
  int? _step(bool redo) {
    if (_finishing || !mounted) return null;
    if (!_history.canStepWithPages(redo: redo)) return null;
    final state = _history.step(redo: redo);
    if (state == null) return null;
    final before = {for (final p in _pages) p.source: p};
    final next = <_Page>[];
    final redraw = <_Page>[];
    int? focus;
    for (final (i, saved) in state.pages.indexed) {
      final previous = before[saved.photo];
      final same =
          previous != null &&
          ScanHistory.samePage(previous.captured, saved) &&
          (saved.filter != null || state.filter == _filter);
      if (!same || i >= _pages.length || previous != _pages[i]) focus ??= i;
      final page = same ? previous : _Page.captured(saved);
      next.add(page);
      if (!same) redraw.add(page);
    }
    setState(() {
      _name = state.name;
      _pageSize = state.size;
      _filter = state.filter;
      _pages
        ..clear()
        ..addAll(next);
    });
    _persist(state, editing: true);
    for (final p in redraw) {
      _refresh(p);
    }
    return focus;
  }

  ScanFilter _filterOf(_Page page) => page.filter ?? _filter;

  Future<ScanPageEdit> _edit(
    _Page page, {
    required int maxSide,
    required int quality,
  }) async => ScanPageEdit(
    await page.source.read(),
    orientationResolved: true,
    corners: page.corners,
    turns: page.turns,
    filter: _filterOf(page),
    maxSide: maxSide,
    quality: quality,
    brightness: page.brightness,
    contrast: page.contrast,
  );

  // Bound full-resolution decodes when importing a batch or changing every
  // page's filter. Skip superseded slider updates before starting an isolate.
  Future<void> _previewQueue = Future.value();

  Future<void> _refresh(_Page page) {
    final version = ++page.version;
    return _previewQueue = _previewQueue.then((_) async {
      if (!mounted || page.version != version || !_pages.contains(page)) return;
      try {
        final preview = await compute(
          renderCheckedPreview,
          await _edit(page, maxSide: 1680, quality: 91),
        );
        if (!mounted || page.version != version || !_pages.contains(page)) {
          return;
        }
        setState(() => page.updatePreview(preview));
      } catch (_) {
        if (mounted && page.version == version && _pages.contains(page)) {
          setState(page.fail);
          AppToast.error(
            context,
            'Không đọc được trang ${_pages.indexOf(page) + 1}. Hãy xóa hoặc chụp lại.',
          );
        }
      }
    });
  }

  void _setFilter(ScanFilter filter) {
    setState(() {
      _filter = filter;
      for (final page in _pages) {
        page.filter = null;
      }
    });
    _snapshot();
    for (final page in _pages) {
      _refresh(page);
    }
  }

  /// Show the finished scan first. Manual cropping is optional.
  Future<void> _scanMore() async {
    final warning = ScanDocument.checkCount(_pages.length, 1);
    if (warning != null) {
      AppToast.error(context, warning);
      return;
    }
    final result = await ScanReviewPage.capture(
      context,
      pages: ScanDocument.maxPages - _pages.length,
      onBatch: _snapshot,
      editor: (context, page, number) =>
          editCameraPage(context, page, number, _filter),
    );
    if (result == null || !mounted) return;
    final added = _add(result.pages);
    if (result.reviewEach && added.length == 1 && mounted) {
      await _openPage(_pages.indexOf(added.single));
    }
  }

  Future<void> _pickMore() async {
    final picked = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: const ['jpg', 'jpeg', 'png'],
    );
    if (picked.isEmpty || !mounted) return;
    await _import(picked);
  }

  Future<void> _import(List<PlatformFile> picked) async {
    final warning = ScanDocument.checkCount(_pages.length, picked.length);
    if (warning != null) {
      AppToast.error(context, warning);
      return;
    }
    setState(() => _opening = true);
    final pages = <CapturedPage>[];
    var failed = 0;
    try {
      for (final f in picked) {
        if (!mounted) return;
        try {
          final bytes = await f.readAsBytes();
          if (bytes.isEmpty) throw const FormatException();
          final result = await inspectNewPhoto(bytes);
          if (!mounted) return;
          pages.add(CapturedPage(bytes, result.corners, turns: result.turns));
          // Persist each new source before opening the next file. A canceled
          // import can then resume from the last committed page.
          if (_store != null) await _persist(_draft(pages), editing: true);
        } catch (_) {
          failed++;
        }
      }
    } finally {
      if (mounted) setState(() => _opening = false);
    }
    if (!mounted) return;
    _add(pages);
    if (failed > 0) {
      AppToast.error(
        context,
        'Không đọc được $failed ảnh. Đã thêm ${pages.length} trang.',
      );
    }
  }

  List<_Page> _add(List<CapturedPage> captured) {
    if (!mounted || _finishing || captured.isEmpty) return const [];
    final warning = ScanDocument.checkCount(_pages.length, captured.length);
    if (warning != null) {
      AppToast.error(context, warning);
      return const [];
    }
    final added = [for (final c in captured) _Page.captured(c)];
    setState(() => _pages.addAll(added));
    _snapshot();
    for (final page in added) {
      _refresh(page);
    }
    return added;
  }

  void _move(_Page page, int to) {
    if (_finishing) return;
    setState(() {
      _pages.remove(page);
      _pages.insert(to.clamp(0, _pages.length), page);
    });
    _snapshot();
  }

  Future<void> _openPage(int index) async {
    await Navigator.push(
      context,
      MaterialPageRoute(
        builder: (_) => _PageEditor(
          pages: _pages,
          history: _history,
          step: _step,
          initial: index,
          documentFilter: () => _filter,
          refresh: (page) {
            _snapshot();
            return _refresh(page);
          },
          setDocumentFilter: _setFilter,
          remove: (page) {
            setState(() => _pages.remove(page));
            _snapshot();
          },
        ),
      ),
    );
    if (mounted) setState(() {});
  }

  /// Chooses the quality and the page size, then draws every page at that size with its crop, rotation and filter, and
  /// hands them back in order — or makes the PDF now to share it or save it on the phone, staying on this page.
  Future<void> _finish() async {
    final warning = ScanDocument.checkCount(0, _pages.length);
    if (warning != null) {
      AppToast.error(context, warning);
      return;
    }
    if (_pages.isEmpty) {
      AppToast.error(context, 'Chưa có trang nào.');
      return;
    }
    final choice = await showModalBottomSheet<_ExportChoice>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      backgroundColor: _scanSurface(context),
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(26)),
      ),
      clipBehavior: Clip.antiAlias,
      builder: (_) => _ExportSheet(
        pages: _pages,
        name: () => _name,
        rename: _rename,
        size: _pageSize,
        onSize: (size) {
          _pageSize = size;
          _snapshot();
        },
      ),
    );
    if (choice == null || !mounted) return;
    final go = choice.action;
    if (go == _Export.review) {
      await _openPage(choice.reviewAt);
      return;
    }
    final quality = choice.quality;
    final useServerOcr = choice.ocr;
    setState(() => _finishing = true);
    try {
      final pages = <Uint8List>[];
      // Send only a single original to the renderer at a time, in page order.
      for (final (i, page) in _pages.indexed) {
        if (!mounted) return;
        setState(() => _exportPage = i + 1);
        final edit = await _edit(
          page,
          maxSide: quality.maxSide,
          quality: quality.quality,
        );
        pages.add(await compute(renderScanPage, edit));
      }
      if (!mounted) return;
      setState(() => _exportPage = 0);
      // Export is only a handoff. Clear this exact revision after a successful upload.
      final saved =
          go == _Export.done && _store != null && await _persist(_draft([]));
      final document = ScanDocument(
        pages,
        name: _name,
        pageSize: _pageSize,
        useServerOcr: useServerOcr,
        draftReceipt: saved ? _store?.receipt : null,
      );
      if (go == _Export.done) {
        if (mounted) Navigator.pop(context, document);
        return;
      }
      if (!mounted) return;
      if (useServerOcr) setState(() => _readingText = true);
      final exported = await SearchablePdf.build(document);
      if (mounted) setState(() => _readingText = false);
      final pdf = exported.bytes;
      if (exported.withoutTextBecause != null && mounted) {
        AppToast.error(
          context,
          SearchablePdf.noTextNotice(exported.withoutTextBecause!),
        );
      }
      final fileName = '${document.fileName}.pdf';
      if (go == _Export.share) {
        await SharePlus.instance.share(
          ShareParams(
            files: [
              XFile.fromData(pdf, mimeType: 'application/pdf', name: fileName),
            ],
            fileNameOverrides: [fileName],
            subject: document.fileName,
          ),
        );
      } else {
        final saved = await FilePicker.saveFile(
          fileName: fileName,
          bytes: pdf,
          mimeType: 'application/pdf',
          dialogTitle: 'Lưu PDF',
        );
        if (saved != null && mounted) {
          AppToast.success(context, 'Đã lưu $fileName');
        }
      }
    } on ScanTooLargeException catch (e) {
      if (mounted) AppToast.error(context, e.toString());
    } catch (e) {
      if (mounted) AppToast.error(context, 'Không xử lý được ảnh: $e');
    } finally {
      if (mounted) {
        setState(() {
          _finishing = false;
          _readingText = false;
          _exportPage = 0;
        });
      }
    }
  }

  Future<bool> _confirmLeave() async {
    if (_pages.isEmpty) return _persist(null);
    final leave = await showDialog<bool>(
      context: context,
      builder: (dialog) => AlertDialog(
        title: const Text('Thoát bản scan?'),
        content: Text(
          _store == null
              ? '${_pages.length} trang sẽ bị bỏ nếu bạn thoát.'
              : 'Giữ ${_pages.length} trang trong bộ nhớ tạm trên máy tối đa 24 giờ. Android có thể dọn bộ nhớ sớm hơn.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialog),
            child: const Text('Ở lại'),
          ),
          TextButton(
            onPressed: () => Navigator.pop(dialog, false),
            child: const Text('Bỏ'),
          ),
          if (_store != null)
            FilledButton(
              onPressed: () => Navigator.pop(dialog, true),
              child: const Text('Giữ nháp'),
            ),
        ],
      ),
    );
    if (leave == null) return false;
    return _persist(leave ? _draft([]) : null);
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    if (_opening) {
      return const PopScope(
        canPop: false,
        child: Scaffold(body: Center(child: CircularProgressIndicator())),
      );
    }
    final empty = _pages.isEmpty;
    return PopScope(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) async {
        if (didPop || _finishing) return;
        if (await _confirmLeave() && context.mounted) Navigator.pop(context);
      },
      child: Scaffold(
        backgroundColor: scheme.brightness == Brightness.dark
            ? scheme.surfaceContainerLowest
            : scheme.surface,
        appBar: AppBar(
          backgroundColor: _scanSurface(context),
          surfaceTintColor: Colors.transparent,
          titleSpacing: 0,
          centerTitle: false,
          toolbarHeight: math.max(
            64,
            MediaQuery.textScalerOf(context).scale(52),
          ),
          title: InkWell(
            onTap: _finishing ? null : _rename,
            child: Padding(
              padding: const EdgeInsets.only(right: 16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: [
                  Row(
                    children: [
                      Flexible(
                        child: Text(
                          _name,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(
                            fontWeight: FontWeight.w600,
                            fontSize: 18,
                          ),
                        ),
                      ),
                      const SizedBox(width: 8),
                      Icon(
                        Icons.edit_outlined,
                        size: 17,
                        color: scheme.onSurfaceVariant,
                        semanticLabel: 'Đổi tên tài liệu',
                      ),
                    ],
                  ),
                  Text(
                    '${widget.title} · ${_pages.length} trang${_filter == ScanFilter.auto ? '' : ' · ${_filter.label}'}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(
                      fontSize: 13,
                      fontWeight: FontWeight.w400,
                      color: scheme.onSurfaceVariant,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
        body: SafeArea(
          top: false,
          bottom: false,
          child: empty ? _emptyDocument(scheme) : _pageList(scheme),
        ),
        bottomNavigationBar: empty
            ? null
            : Material(
                color: _scanSurface(context),
                child: SafeArea(
                  top: false,
                  minimum: const EdgeInsets.fromLTRB(12, 10, 12, 10),
                  child: _finishing
                      ? Row(
                          mainAxisAlignment: MainAxisAlignment.center,
                          children: [
                            const SizedBox(
                              width: 20,
                              height: 20,
                              child: CircularProgressIndicator(strokeWidth: 2),
                            ),
                            const SizedBox(width: 12),
                            Flexible(
                              child: Text(
                                _readingText
                                    ? 'Đang đọc chữ trên ${_pages.length} trang…'
                                    : _exportPage == 0
                                    ? 'Đang tạo PDF…'
                                    : 'Đang xử lý trang $_exportPage/${_pages.length}…',
                              ),
                            ),
                          ],
                        )
                      : Row(
                          children: [
                            if (ScanReviewPage.scannerAvailable)
                              Expanded(
                                flex: 3,
                                child: _BarButton(
                                  icon: Icons.add_a_photo_outlined,
                                  label: 'Chụp thêm',
                                  onTap: _scanMore,
                                ),
                              ),
                            Expanded(
                              flex: 3,
                              child: _BarButton(
                                icon: Icons.photo_library_outlined,
                                label: 'Nhập ảnh',
                                onTap: _pickMore,
                              ),
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              flex: 5,
                              child: FilledButton(
                                onPressed: _finish,
                                style: _scanActionStyle(context),
                                child: const FittedBox(
                                  fit: BoxFit.scaleDown,
                                  child: Row(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      Icon(Icons.ios_share_rounded, size: 19),
                                      SizedBox(width: 7),
                                      Text('Xuất PDF'),
                                    ],
                                  ),
                                ),
                              ),
                            ),
                          ],
                        ),
                ),
              ),
      ),
    );
  }

  Color get _noticeColor => Theme.of(context).brightness == Brightness.dark
      ? Colors.amberAccent
      : const Color(0xff8a4b00);

  Widget _emptyDocument(ColorScheme scheme) => Center(
    child: SingleChildScrollView(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(
            Icons.document_scanner_outlined,
            size: 56,
            color: scheme.primary,
          ),
          const SizedBox(height: 16),
          const Text(
            'Chưa có trang nào',
            textAlign: TextAlign.center,
            style: TextStyle(fontSize: 19, fontWeight: FontWeight.w600),
          ),
          const SizedBox(height: 6),
          Text(
            ScanReviewPage.scannerAvailable
                ? 'Đặt đủ bốn góc giấy trong khung và giữ yên máy.'
                : 'Chọn ảnh để tạo tài liệu.',
            textAlign: TextAlign.center,
            style: TextStyle(fontSize: 14, color: scheme.onSurfaceVariant),
          ),
          const SizedBox(height: 20),
          if (ScanReviewPage.scannerAvailable)
            FilledButton.icon(
              style: _scanActionStyle(context),
              onPressed: _scanMore,
              icon: const Icon(Icons.photo_camera_outlined),
              label: const Text('Chụp trang'),
            ),
          TextButton.icon(
            onPressed: _pickMore,
            icon: const Icon(Icons.photo_library_outlined),
            label: const Text('Nhập ảnh'),
          ),
          if (_history.canStepWithPages(redo: false))
            OutlinedButton.icon(
              onPressed: () => _step(false),
              icon: const Icon(Icons.restore),
              label: const Text('Khôi phục trang'),
            ),
        ],
      ),
    ),
  );

  Widget _pageList(ColorScheme scheme) {
    if (_pages.length == 1) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 18),
          child: _tile(0, single: true),
        ),
      );
    }
    return CustomScrollView(
      slivers: [
        SliverToBoxAdapter(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 14, 16, 0),
            child: Text(
              'Chạm để chỉnh. Giữ và kéo để đổi thứ tự.',
              textAlign: TextAlign.center,
              style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 13),
            ),
          ),
        ),
        SliverPadding(
          padding: const EdgeInsets.all(14),
          sliver: SliverGrid.builder(
            gridDelegate: const SliverGridDelegateWithMaxCrossAxisExtent(
              maxCrossAxisExtent: 235,
              mainAxisSpacing: 16,
              crossAxisSpacing: 12,
              childAspectRatio: .68,
            ),
            itemCount: _pages.length,
            itemBuilder: (context, index) => _tile(index),
          ),
        ),
      ],
    );
  }

  /// A page of the grid: tap to edit it, hold and drag it onto another page to put it there.
  Widget _tile(int index, {bool single = false}) {
    final page = _pages[index];
    final warning = _warning(_pages, index);
    final scheme = Theme.of(context).colorScheme;
    Widget picture({double elevation = 1}) => Material(
      elevation: elevation,
      shadowColor: Colors.black26,
      color: Colors.white,
      borderRadius: BorderRadius.circular(6),
      clipBehavior: Clip.antiAlias,
      child: page.failed
          ? const Icon(Icons.broken_image_outlined)
          : page.preview == null
          ? const Center(
              child: SizedBox(
                width: 22,
                height: 22,
                child: CircularProgressIndicator(strokeWidth: 2),
              ),
            )
          : Image.memory(
              page.preview!,
              fit: BoxFit.contain,
              cacheWidth: single ? 1080 : 420,
              gaplessPlayback: true,
            ),
    );
    return DragTarget<_Page>(
      key: page.id,
      onWillAcceptWithDetails: (details) => !_finishing && details.data != page,
      onAcceptWithDetails: (details) =>
          _move(details.data, _pages.indexOf(page)),
      builder: (context, candidates, _) => LongPressDraggable<_Page>(
        data: page,
        maxSimultaneousDrags: single || _finishing ? 0 : 1,
        feedback: SizedBox(
          width: 120,
          height: 170,
          child: picture(elevation: 10),
        ),
        childWhenDragging: Opacity(opacity: 0.25, child: picture()),
        child: GestureDetector(
          onTap: _finishing ? null : () => _openPage(index),
          child: Column(
            children: [
              Expanded(
                child: AnimatedContainer(
                  duration: const Duration(milliseconds: 150),
                  padding: const EdgeInsets.all(2),
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(
                      color: candidates.isNotEmpty
                          ? scheme.primary
                          : Colors.transparent,
                      width: 2,
                    ),
                  ),
                  child: picture(),
                ),
              ),
              const SizedBox(height: 8),
              FittedBox(
                fit: BoxFit.scaleDown,
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (warning != null) ...[
                      Icon(
                        Icons.warning_amber_rounded,
                        size: 16,
                        color: _noticeColor,
                      ),
                      const SizedBox(width: 5),
                    ],
                    Text(
                      warning == null
                          ? 'Trang ${index + 1}'
                          : '${index + 1} · ${warning.label}',
                      style: TextStyle(
                        fontSize: 13,
                        fontWeight: FontWeight.w600,
                        color: warning == null
                            ? scheme.onSurfaceVariant
                            : _noticeColor,
                      ),
                    ),
                    if (single) ...[
                      const SizedBox(width: 12),
                      Icon(
                        Icons.edit_outlined,
                        size: 15,
                        color: scheme.onSurfaceVariant,
                      ),
                      const SizedBox(width: 4),
                      Text(
                        'Chỉnh trang',
                        style: TextStyle(
                          fontSize: 13,
                          color: scheme.onSurfaceVariant,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _BarButton extends StatelessWidget {
  final IconData icon;
  final String label;
  final VoidCallback? onTap;
  final Color? color;
  const _BarButton({
    required this.icon,
    required this.label,
    this.onTap,
    this.color,
  });
  @override
  Widget build(BuildContext context) => InkWell(
    onTap: onTap,
    borderRadius: BorderRadius.circular(8),
    child: Opacity(
      opacity: onTap == null ? 0.4 : 1,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, color: color),
            const SizedBox(height: 2),
            FittedBox(
              fit: BoxFit.scaleDown,
              child: Text(
                label,
                maxLines: 1,
                style: TextStyle(fontSize: 11, color: color),
              ),
            ),
          ],
        ),
      ),
    ),
  );
}

/// Work on a copy of the edit settings. The camera retains the original
/// photo until a replacement has actually been captured.
Future<CameraEdit> editCameraPage(
  BuildContext context,
  CapturedPage input,
  int number,
  ScanFilter defaultFilter,
) async {
  final page = _Page.captured(input);
  final pages = [page];
  final history = ScanHistory();
  ScanDraft state() =>
      ScanDraft('', ScanPageSize.fit, defaultFilter, [page.captured]);
  history.start(state());
  Future<ScanPageEdit> edit(
    _Page p, {
    required int maxSide,
    required int quality,
  }) async => ScanPageEdit(
    await p.source.read(),
    orientationResolved: true,
    corners: p.corners,
    turns: p.turns,
    filter: p.filter ?? defaultFilter,
    maxSide: maxSide,
    quality: quality,
    brightness: p.brightness,
    contrast: p.contrast,
  );
  Future<void> refresh(_Page p) async {
    history.record(state());
    final version = ++p.version;
    final bytes = await compute(
      renderCheckedPreview,
      await edit(p, maxSide: 1680, quality: 91),
    );
    if (version == p.version) p.updatePreview(bytes);
  }

  await refresh(page);
  if (!context.mounted) return CameraEdit(input);
  final retake = await Navigator.push<bool>(
    context,
    MaterialPageRoute(
      builder: (_) => _PageEditor(
        pages: pages,
        history: history,
        initial: 0,
        quickNumber: number,
        documentFilter: () => defaultFilter,
        refresh: refresh,
        remove: pages.remove,
        setDocumentFilter: null,
      ),
    ),
  );
  if (pages.isEmpty) return const CameraEdit(null);
  return CameraEdit(
    page.captured,
    retake: retake == true,
    thumbnail: page.preview,
  );
}

class _HistoryButtons extends StatelessWidget {
  final ScanHistory history;
  final void Function(bool redo)? onStep;
  const _HistoryButtons({required this.history, required this.onStep});

  @override
  Widget build(BuildContext context) => Row(
    mainAxisSize: MainAxisSize.min,
    children: [
      for (final redo in [false, true])
        IconButton(
          icon: Icon(redo ? Icons.redo_rounded : Icons.undo_rounded),
          tooltip: redo ? 'Làm lại' : 'Hoàn tác',
          onPressed: onStep != null && history.canStepWithPages(redo: redo)
              ? () => onStep!(redo)
              : null,
        ),
    ],
  );
}

/// The pages one at a time, swiped left and right, with the tools for the page shown: crop, filter, rotate, retake, delete.
class _PageEditor extends StatefulWidget {
  final List<_Page> pages;
  final ScanHistory history;
  final int? Function(bool redo)? step;
  final int initial;
  final ScanFilter Function() documentFilter;
  final Future<void> Function(_Page page) refresh;
  final void Function(ScanFilter filter)? setDocumentFilter;
  final int? quickNumber;
  final void Function(_Page page) remove;
  const _PageEditor({
    required this.pages,
    required this.history,
    this.step,
    required this.initial,
    required this.documentFilter,
    required this.refresh,
    required this.setDocumentFilter,
    required this.remove,
    this.quickNumber,
  });
  @override
  State<_PageEditor> createState() => _PageEditorState();
}

class _PageEditorState extends State<_PageEditor> {
  late final PageController _controller = PageController(
    initialPage: widget.initial,
  );
  late int _index = widget.initial;

  /// The brightness and contrast sliders are shown.
  bool _adjust = false;
  _Page get _page => widget.pages[_index];
  _Page? _comparing;
  Uint8List? _before;
  int _compareRequest = 0;

  void _stopCompare() {
    _compareRequest++;
    if (mounted && _comparing != null) {
      setState(() {
        _comparing = null;
        _before = null;
      });
    }
  }

  Future<void> _compare(_Page page) async {
    final request = ++_compareRequest;
    final version = page.version;
    setState(() {
      _comparing = page;
      _before = null;
    });
    try {
      final bytes = await page.source.read();
      if (!mounted || request != _compareRequest) return;
      final raw = await compute(
        renderScanPage,
        ScanPageEdit(
          bytes,
          corners: page.corners,
          turns: page.turns,
          maxSide: 1680,
          quality: 91,
        ),
      );
      if (!mounted || request != _compareRequest) return;
      if (version != page.version) {
        _stopCompare();
        return;
      }
      setState(() => _before = raw);
    } catch (_) {
      if (!mounted || request != _compareRequest) return;
      _stopCompare();
      AppToast.error(context, 'Không mở được ảnh gốc của trang này.');
    }
  }

  void _step(bool redo) {
    if (widget.step == null) {
      final state = widget.history.step(redo: redo);
      if (state == null) return;
      _page.apply(state.pages.single);
      _changed(_page);
      return;
    }
    final target = widget.step!(redo);
    if (widget.pages.isEmpty) {
      Navigator.pop(context);
      return;
    }
    setState(
      () => _index = math.min(target ?? _index, widget.pages.length - 1),
    );
    if (_controller.hasClients) _controller.jumpToPage(_index);
  }

  Future<void> _changed(_Page page) async {
    setState(() {});
    await widget.refresh(page);
    if (!mounted || widget.pages.isEmpty || _index >= widget.pages.length) {
      return;
    }
    setState(() {});
  }

  Future<void> _crop() async {
    final page = _page;
    final corners = await Navigator.push<List<double>?>(
      context,
      MaterialPageRoute(builder: (_) => _CropPage(page: page)),
    );
    if (corners == null || !mounted) return;
    page.corners = corners.isEmpty ? null : corners;
    _changed(page);
  }

  void _rotate(int turns) {
    final page = _page;
    page.turns = (page.turns + turns) % 4;
    _changed(page);
  }

  Future<void> _retake() async {
    final page = _page;
    if (widget.quickNumber != null) {
      Navigator.pop(context, true);
      return;
    }
    final result = await ScanReviewPage.capture(context, pages: 1);
    if (result == null || !mounted) return;
    page
      ..source = result.pages.first.photo
      ..corners = result.pages.first.corners
      ..turns = result.pages.first.turns;
    _changed(page);
  }

  Future<void> _delete() async {
    final last = widget.pages.length == 1 && widget.quickNumber == null;
    final ok = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(
          last
              ? 'Xóa trang cuối cùng?'
              : 'Xóa trang ${widget.quickNumber ?? (_index + 1)}?',
        ),
        content: last
            ? const Text(
                'Tài liệu sẽ trống. Bạn có thể khôi phục trang trước khi rời màn hình này.',
              )
            : null,
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Hủy'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Xóa'),
          ),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    widget.remove(_page);
    if (widget.pages.isEmpty) {
      Navigator.pop(context);
      return;
    }
    setState(() => _index = math.min(_index, widget.pages.length - 1));
  }

  void _setFilter(ScanFilter? filter) {
    final page = _page;
    page.filter = filter;
    _changed(page);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    const light = Colors.white;
    if (widget.pages.isEmpty) return const SizedBox.shrink();
    final page = _page;
    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(
        backgroundColor: Colors.black,
        foregroundColor: light,
        titleSpacing: 0,
        title: FittedBox(
          fit: BoxFit.scaleDown,
          child: Text(
            widget.quickNumber == null
                ? 'Trang ${_index + 1} / ${widget.pages.length}'
                : 'Trang ${widget.quickNumber}',
          ),
        ),
        actions: [
          _HistoryButtons(history: widget.history, onStep: _step),
          if (widget.quickNumber == null)
            IconButton(
              tooltip: 'Về danh sách trang',
              onPressed: () => Navigator.pop(context),
              icon: const Icon(Icons.check_circle, color: scanAccent),
            )
          else
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              style: TextButton.styleFrom(foregroundColor: scanAccent),
              child: const Text('Chụp tiếp'),
            ),
        ],
      ),
      body: PageView.builder(
        controller: _controller,
        itemCount: widget.pages.length,
        onPageChanged: (i) {
          _stopCompare();
          setState(() => _index = i);
        },
        itemBuilder: (context, i) {
          final p = widget.pages[i];
          return Padding(
            padding: const EdgeInsets.all(12),
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onLongPressStart: (_) => _compare(p),
              onLongPressEnd: (_) => _stopCompare(),
              onLongPressCancel: _stopCompare,
              child: ListenableBuilder(
                listenable: p,
                builder: (context, _) => Center(
                  child: p.failed
                      ? const Icon(Icons.broken_image_outlined, color: light)
                      : p.preview == null
                      ? const CircularProgressIndicator(color: light)
                      : Stack(
                          alignment: Alignment.center,
                          fit: StackFit.expand,
                          children: [
                            InteractiveViewer(
                              key: p.id,
                              maxScale: 5,
                              child: Image.memory(
                                _comparing == p && _before != null
                                    ? _before!
                                    : p.preview!,
                                fit: BoxFit.contain,
                                filterQuality: FilterQuality.high,
                                gaplessPlayback: true,
                              ),
                            ),
                            if (_comparing == p)
                              Positioned(
                                top: 8,
                                child: IgnorePointer(
                                  child: DecoratedBox(
                                    decoration: BoxDecoration(
                                      color: Colors.black87,
                                      borderRadius: BorderRadius.circular(16),
                                    ),
                                    child: Padding(
                                      padding: const EdgeInsets.symmetric(
                                        horizontal: 12,
                                        vertical: 6,
                                      ),
                                      child: Text(
                                        _before == null
                                            ? 'Đang mở ảnh…'
                                            : 'Ảnh gốc sau khi cắt',
                                        style: const TextStyle(color: light),
                                      ),
                                    ),
                                  ),
                                ),
                              ),
                          ],
                        ),
                ),
              ),
            ),
          );
        },
      ),
      bottomNavigationBar: SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (!_adjust &&
                widget.pages.length > 1 &&
                MediaQuery.sizeOf(context).height >= 620)
              SizedBox(
                height: 56,
                child: Center(
                  child: ListView.separated(
                    shrinkWrap: true,
                    scrollDirection: Axis.horizontal,
                    padding: const EdgeInsets.symmetric(horizontal: 12),
                    itemCount: widget.pages.length,
                    separatorBuilder: (_, _) => const SizedBox(width: 8),
                    itemBuilder: (context, i) {
                      final item = widget.pages[i];
                      return Semantics(
                        button: true,
                        selected: i == _index,
                        label: 'Đến trang ${i + 1}',
                        child: GestureDetector(
                          onTap: () => _controller.jumpToPage(i),
                          child: Container(
                            width: 44,
                            clipBehavior: Clip.antiAlias,
                            decoration: BoxDecoration(
                              color: Colors.white12,
                              borderRadius: BorderRadius.circular(5),
                              border: Border.all(
                                color: i == _index
                                    ? scanAccent
                                    : Colors.white38,
                                width: 2,
                              ),
                            ),
                            child: ListenableBuilder(
                              listenable: item,
                              builder: (context, _) => item.preview == null
                                  ? Center(
                                      child: Text(
                                        '${i + 1}',
                                        style: const TextStyle(color: light),
                                      ),
                                    )
                                  : Image.memory(
                                      item.preview!,
                                      fit: BoxFit.cover,
                                      cacheWidth: 120,
                                    ),
                            ),
                          ),
                        ),
                      );
                    },
                  ),
                ),
              ),
            if (!_adjust)
              ListenableBuilder(
                listenable: page,
                builder: (context, _) {
                  final warning = _warning(widget.pages, _index);
                  return Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 16,
                      vertical: 5,
                    ),
                    child: warning?.label == PageWarning.edge.label
                        ? TextButton.icon(
                            onPressed: _crop,
                            icon: const Icon(Icons.crop, size: 18),
                            style: TextButton.styleFrom(
                              foregroundColor: Colors.amberAccent,
                            ),
                            label: const Text(
                              'Chữ sát mép · Kiểm tra khung cắt',
                            ),
                          )
                        : Text(
                            warning?.advice ??
                                'Nhấn giữ để so sánh với ảnh gốc',
                            textAlign: TextAlign.center,
                            style: TextStyle(
                              color: warning == null
                                  ? Colors.white70
                                  : Colors.amberAccent,
                              fontSize: 13,
                            ),
                          ),
                  );
                },
              ),
            if (_adjust)
              ConstrainedBox(
                constraints: BoxConstraints(
                  maxHeight: MediaQuery.sizeOf(context).height * .36,
                ),
                child: SingleChildScrollView(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: Column(
                    children: [
                      Row(
                        children: [
                          Expanded(
                            child: DropdownButton<ScanFilter>(
                              isExpanded: true,
                              dropdownColor: const Color(0xff202124),
                              style: const TextStyle(color: light),
                              value: page.filter ?? widget.documentFilter(),
                              items: [
                                for (final mode in ScanFilter.values)
                                  DropdownMenuItem(
                                    value: mode,
                                    child: Text(mode.label),
                                  ),
                              ],
                              onChanged: _setFilter,
                            ),
                          ),
                          if (widget.setDocumentFilter != null &&
                              widget.pages.length > 1)
                            TextButton(
                              onPressed: () {
                                widget.setDocumentFilter!(
                                  page.filter ?? widget.documentFilter(),
                                );
                                setState(() {});
                                AppToast.success(
                                  context,
                                  'Đã áp dụng cho mọi trang.',
                                );
                              },
                              child: const Text('Áp dụng tất cả'),
                            ),
                        ],
                      ),
                      _Slider(
                        icon: Icons.light_mode_outlined,
                        label: 'Độ sáng',
                        value: page.brightness,
                        onChanged: (v) => setState(() => page.brightness = v),
                        onChangeEnd: (_) => _changed(page),
                      ),
                      _Slider(
                        icon: Icons.contrast,
                        label: 'Tương phản',
                        value: page.contrast,
                        onChanged: (v) => setState(() => page.contrast = v),
                        onChangeEnd: (_) => _changed(page),
                      ),
                      Align(
                        alignment: Alignment.centerRight,
                        child: TextButton(
                          style: TextButton.styleFrom(foregroundColor: light),
                          onPressed: () {
                            page
                              ..brightness = 0
                              ..contrast = 0
                              ..filter = ScanFilter.auto;
                            _changed(page);
                          },
                          child: const Text('Đặt lại tự động'),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 6),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                children: [
                  Expanded(
                    child: _BarButton(
                      icon: Icons.crop,
                      label: 'Cắt',
                      color: light,
                      onTap: _crop,
                    ),
                  ),
                  Expanded(
                    child: _BarButton(
                      icon: Icons.tune,
                      label: 'Chỉnh',
                      color: _adjust ? scanAccent : light,
                      onTap: () => setState(() {
                        _adjust = !_adjust;
                      }),
                    ),
                  ),
                  Expanded(
                    child: _BarButton(
                      icon: Icons.rotate_left,
                      label: 'Xoay trái',
                      color: light,
                      onTap: () => _rotate(-1),
                    ),
                  ),
                  Expanded(
                    child: _BarButton(
                      icon: Icons.rotate_right,
                      label: 'Xoay phải',
                      color: light,
                      onTap: () => _rotate(1),
                    ),
                  ),
                  if (widget.quickNumber != null ||
                      ScanReviewPage.scannerAvailable)
                    Expanded(
                      child: _BarButton(
                        icon: Icons.replay,
                        label: 'Chụp lại',
                        color: light,
                        onTap: _retake,
                      ),
                    ),
                  Expanded(
                    child: _BarButton(
                      icon: Icons.delete_outline,
                      label: 'Xóa',
                      color: Colors.redAccent,
                      onTap: _delete,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// A slider from -1 to 1 with its name and value, on the dark page editor.
class _Slider extends StatelessWidget {
  final IconData icon;
  final String label;
  final double value;
  final ValueChanged<double> onChanged, onChangeEnd;
  const _Slider({
    required this.icon,
    required this.label,
    required this.value,
    required this.onChanged,
    required this.onChangeEnd,
  });
  @override
  Widget build(BuildContext context) => Row(
    children: [
      Icon(icon, color: Colors.white70, size: 20),
      const SizedBox(width: 8),
      SizedBox(
        width: 82,
        child: Text(label, style: const TextStyle(color: Colors.white)),
      ),
      Expanded(
        child: Slider(
          value: value,
          min: -1,
          max: 1,
          divisions: 40,
          label: (value * 100).round().toString(),
          activeColor: scanAccent,
          onChanged: onChanged,
          onChangeEnd: onChangeEnd,
        ),
      ),
      SizedBox(
        width: 36,
        child: Text(
          '${(value * 100).round()}',
          textAlign: TextAlign.right,
          style: const TextStyle(color: Colors.white70),
        ),
      ),
    ],
  );
}

/// The photo as taken, the page's turns applied, with the paper's four corners to drag (and its edges, which move two
/// corners); a loupe shows the corner under the finger. Returns the corners as [ScanPageEdit.corners], an empty list for
/// the whole photo, or null when cancelled.
class _CropPage extends StatefulWidget {
  final _Page page;
  const _CropPage({required this.page});
  @override
  State<_CropPage> createState() => _CropPageState();
}

class _CropPageState extends State<_CropPage> {
  static const _full = [0.0, 0.0, 1.0, 0.0, 1.0, 1.0, 0.0, 1.0];
  Uint8List? _image;
  Size? _size;

  /// Corners as seen on screen (turns applied): top left, top right, bottom right, bottom left, from 0 to 1.
  late List<Offset> _corners;
  bool _finding = false;
  bool _loadFailed = false;

  /// Where the finger is, for the loupe.
  Offset? _finger;

  int get _turns => widget.page.turns % 4;

  // A point of the photo as seen turned clockwise, and back.
  static Offset _toScreen(Offset p, int turns) {
    for (var i = 0; i < turns; i++) {
      p = Offset(1 - p.dy, p.dx);
    }
    return p;
  }

  static Offset _toPhoto(Offset p, int turns) {
    for (var i = 0; i < turns; i++) {
      p = Offset(p.dy, 1 - p.dx);
    }
    return p;
  }

  @override
  void initState() {
    super.initState();
    final c = widget.page.corners ?? _full;
    _corners = _fromPhoto(c);
    _load();
  }

  List<Offset> _fromPhoto(List<double> c) {
    final photo = [for (var i = 0; i < 4; i++) Offset(c[i * 2], c[i * 2 + 1])];
    // The photo's top left corner shows at screen corner `turns` (turning clockwise moves it right).
    return [
      for (var j = 0; j < 4; j++)
        _toScreen(photo[(j - _turns + 4) % 4], _turns),
    ];
  }

  /// Finds the paper's edges again in the photo.
  Future<void> _autoDetect() async {
    setState(() => _finding = true);
    try {
      final found = await findPaperInPhoto(
        await widget.page.source.read(),
        turns: _turns,
      );
      if (!mounted) return;
      if (found != null && validCrop(_fromPhoto(found))) {
        setState(() => _corners = _fromPhoto(found));
      } else {
        AppToast.error(
          context,
          'Không tìm thấy mép giấy. Hãy kéo các góc bằng tay.',
        );
      }
    } catch (_) {
      if (mounted) {
        AppToast.error(
          context,
          'Không đọc được ảnh gốc. Hãy chụp lại trang này.',
        );
      }
    } finally {
      if (mounted) setState(() => _finding = false);
    }
  }

  Future<void> _load() async {
    try {
      final image = await compute(
        renderScanPage,
        ScanPageEdit(
          await widget.page.source.read(),
          maxSide: 1600,
          quality: 85,
        ),
      );
      final decoded = await decodeImageFromList(image);
      final size = Size(decoded.width.toDouble(), decoded.height.toDouble());
      decoded.dispose();
      if (mounted) {
        setState(() {
          _image = image;
          _size = size;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _loadFailed = true);
    }
  }

  List<double> _result() {
    final photo = [
      for (var k = 0; k < 4; k++) _toPhoto(_corners[(k + _turns) % 4], _turns),
    ];
    final values = [
      for (final p in photo) ...[p.dx, p.dy],
    ];
    final whole = [
      for (var i = 0; i < 8; i++) (values[i] - _full[i]).abs() < 0.005,
    ].every((v) => v);
    return whole ? const [] : values;
  }

  @override
  Widget build(BuildContext context) {
    const light = Colors.white;
    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(
        backgroundColor: Colors.black,
        foregroundColor: light,
        title: const Text('Cắt theo mép giấy'),
      ),
      body: _loadFailed
          ? const Center(
              child: Text(
                'Không đọc được ảnh gốc. Hãy chụp lại trang này.',
                style: TextStyle(color: light),
              ),
            )
          : _image == null || _size == null
          ? const Center(child: CircularProgressIndicator(color: light))
          : LayoutBuilder(
              builder: (context, constraints) {
                final shown = _turns.isOdd
                    ? Size(_size!.height, _size!.width)
                    : _size!;
                const pad = 28.0;
                final scale = math.min(
                  (constraints.maxWidth - pad * 2) / shown.width,
                  (constraints.maxHeight - pad * 2) / shown.height,
                );
                final rect = Rect.fromCenter(
                  center: constraints.biggest.center(Offset.zero),
                  width: shown.width * scale,
                  height: shown.height * scale,
                );
                Offset at(Offset p) => Offset(
                  rect.left + p.dx * rect.width,
                  rect.top + p.dy * rect.height,
                );
                Offset norm(Offset p) => Offset(
                  ((p.dx - rect.left) / rect.width).clamp(0.0, 1.0),
                  ((p.dy - rect.top) / rect.height).clamp(0.0, 1.0),
                );
                Widget handle(int index, {required bool corner}) {
                  Offset anchor() => corner
                      ? at(_corners[index])
                      : Offset.lerp(
                          at(_corners[index]),
                          at(_corners[(index + 1) % 4]),
                          .5,
                        )!;
                  final center = anchor();
                  return Positioned(
                    key: ValueKey('crop-${corner ? "corner" : "edge"}-$index'),
                    left: center.dx - 24,
                    top: center.dy - 24,
                    width: 48,
                    height: 48,
                    child: GestureDetector(
                      behavior: HitTestBehavior.opaque,
                      onPanStart: _finding
                          ? null
                          : (_) => setState(() => _finger = anchor()),
                      onPanUpdate: _finding
                          ? null
                          : (d) => setState(() {
                              final candidate = List<Offset>.of(_corners);
                              for (final i in [
                                index,
                                if (!corner) (index + 1) % 4,
                              ]) {
                                candidate[i] = norm(at(candidate[i]) + d.delta);
                              }
                              if (validCrop(candidate)) _corners = candidate;
                              _finger = anchor();
                            }),
                      onPanCancel: () => setState(() => _finger = null),
                      onPanEnd: (_) => setState(() => _finger = null),
                      child: Center(
                        child: Container(
                          width: corner ? 22 : 16,
                          height: corner ? 22 : 16,
                          decoration: BoxDecoration(
                            color: Colors.white.withValues(alpha: 0.25),
                            shape: corner
                                ? BoxShape.circle
                                : BoxShape.rectangle,
                            borderRadius: corner
                                ? null
                                : BorderRadius.circular(4),
                            border: Border.all(color: scanAccent, width: 2.5),
                          ),
                        ),
                      ),
                    ),
                  );
                }

                final points = _corners.map(at).toList();
                return Stack(
                  children: [
                    Positioned.fromRect(
                      rect: rect,
                      child: RotatedBox(
                        quarterTurns: _turns,
                        child: Image.memory(
                          _image!,
                          fit: BoxFit.fill,
                          gaplessPlayback: true,
                        ),
                      ),
                    ),
                    Positioned.fill(
                      child: IgnorePointer(
                        child: CustomPaint(painter: _CropPainter(points)),
                      ),
                    ),
                    // Magnify the paper and outline, not the handle under the finger.
                    if (_finger != null)
                      ScanLoupe(
                        target: _finger!,
                        viewport: constraints.biggest,
                      ),
                    for (var i = 0; i < 4; i++) handle(i, corner: true),
                    for (var i = 0; i < 4; i++) handle(i, corner: false),
                  ],
                );
              },
            ),
      bottomNavigationBar: SafeArea(
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Row(
            mainAxisAlignment: MainAxisAlignment.spaceEvenly,
            children: [
              Expanded(
                child: _BarButton(
                  icon: Icons.close,
                  label: 'Hủy',
                  color: light,
                  onTap: () => Navigator.pop(context),
                ),
              ),
              Expanded(
                child: _BarButton(
                  icon: Icons.document_scanner_outlined,
                  label: _finding ? 'Đang tìm…' : 'Tự động',
                  color: light,
                  onTap: _finding ? null : _autoDetect,
                ),
              ),
              Expanded(
                child: _BarButton(
                  icon: Icons.fullscreen,
                  label: 'Toàn ảnh',
                  color: light,
                  onTap: () => setState(() => _corners = _fromPhoto(_full)),
                ),
              ),
              Expanded(
                child: _BarButton(
                  icon: Icons.check,
                  label: 'Xong',
                  color: scanAccent,
                  onTap: _image == null || _finding || !validCrop(_corners)
                      ? null
                      : () => Navigator.pop(context, _result()),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Darkens what is outside the paper and draws its edges.
class _CropPainter extends CustomPainter {
  final List<Offset> points;
  _CropPainter(this.points);
  @override
  void paint(Canvas canvas, Size size) {
    final paper = Path()..addPolygon(points, true);
    final outside = Path.combine(
      PathOperation.difference,
      Path()..addRect(Offset.zero & size),
      paper,
    );
    canvas.drawPath(
      outside,
      Paint()..color = Colors.black.withValues(alpha: 0.55),
    );
    canvas.drawPath(
      paper,
      Paint()
        ..color = scanAccent
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2,
    );
  }

  @override
  bool shouldRepaint(_CropPainter old) => old.points != points;
}
