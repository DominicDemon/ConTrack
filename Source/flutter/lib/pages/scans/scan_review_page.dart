import 'dart:math' as math;
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:share_plus/share_plus.dart';
import '../../services/scans/searchable_pdf.dart';
import '../../utils/app_toast.dart';
import '../../utils/scan_filters.dart';
import '../../utils/scan_pdf_builder.dart';
import 'document_camera_page.dart';

// The scan flow of document scanner apps: the camera finds the paper's edges and takes the pages, the pages come up as a
// document, each page can be cropped by its four corners, given a filter, turned, retaken or deleted, the pages can be put
// in another order, and the document is exported as a PDF in the size chosen.

/// One page of the document: the photo as taken plus what the user changed.
class _Page {
  _Page(this.source) : id = UniqueKey();
  final Key id;
  Uint8List source;
  /// The paper's corners in the photo (see [ScanPageEdit.corners]); null keeps the whole photo.
  List<double>? corners;
  int turns = 0;
  /// Null follows the filter chosen for the whole document.
  ScanFilter? filter;
  /// Brightness and contrast set by hand, from -1 to 1.
  double brightness = 0, contrast = 0;
  Uint8List? preview;
  int version = 0;
}

/// How large the pages are exported.
/// What the export sheet does with the PDF: hand it back, share it, or save it on the phone.
enum _Export { done, share, save }

enum _Quality {
  high('Cao', 'Rõ nhất, máy đọc chữ (OCR) tốt nhất', 3508, 88),
  medium('Vừa', 'Rõ, tệp nhẹ hơn', 2480, 80),
  small('Nhỏ', 'Tệp nhẹ nhất, gửi nhanh', 1654, 70);

  final String label, hint;
  final int maxSide, quality;
  const _Quality(this.label, this.hint, this.maxSide, this.quality);
}

/// The document being scanned. Returns the finished pages (JPEG) in order with the document's name and page size, or null
/// when the user leaves without finishing.
class ScanReviewPage extends StatefulWidget {
  final List<Uint8List> pages;
  /// What is being scanned ("Bản ký giấy"), shown above the document's name.
  final String title;
  /// The document's name to start with; by default "Scan" and the date and time.
  final String? name;
  /// Opens the camera first, as a scanner app does when a new scan starts.
  final bool startWithCamera;
  const ScanReviewPage({super.key, required this.pages, this.title = 'Bản scan', this.name, this.startWithCamera = false});

  static bool get scannerAvailable => !kIsWeb && (defaultTargetPlatform == TargetPlatform.android || defaultTargetPlatform == TargetPlatform.iOS);

  /// Opens pages already taken (or picked) as a document.
  static Future<ScanDocument?> open(BuildContext context, List<Uint8List> pages, {String? title, String? name}) =>
      Navigator.push<ScanDocument>(context, MaterialPageRoute(builder: (_) => ScanReviewPage(pages: pages, title: title ?? 'Bản scan', name: name)));

  /// A new scan: the camera opens at once, then the document. [pages] are pages kept from before.
  static Future<ScanDocument?> scan(BuildContext context, {List<Uint8List> pages = const [], String? title, String? name}) =>
      Navigator.push<ScanDocument>(context, MaterialPageRoute(builder: (_) => ScanReviewPage(pages: pages, title: title ?? 'Bản scan', name: name, startWithCamera: scannerAvailable)));

  /// The camera: it outlines the paper, takes the page by itself when it holds still, and takes up to [pages] pages.
  static Future<CameraResult?> capture(BuildContext context, {int pages = 50}) async {
    if (!scannerAvailable) return null;
    final result = await DocumentCameraPage.open(context, maxPages: pages);
    return result == null || result.pages.isEmpty ? null : result;
  }

  @override
  State<ScanReviewPage> createState() => _ScanReviewPageState();
}

class _ScanReviewPageState extends State<ScanReviewPage> {
  late final List<_Page> _pages = widget.pages.map(_Page.new).toList();
  ScanFilter _filter = ScanFilter.auto;
  bool _finishing = false;
  /// While the server reads the text of the pages for the PDF.
  bool _readingText = false;
  late String _name = widget.name ?? _defaultName();
  ScanPageSize _pageSize = ScanPageSize.a4;

  static String _defaultName() {
    final now = DateTime.now();
    String two(int v) => v.toString().padLeft(2, '0');
    return 'Scan ${two(now.day)}-${two(now.month)}-${now.year} ${two(now.hour)}.${two(now.minute)}';
  }

  Future<void> _rename() async {
    final controller = TextEditingController(text: _name);
    final name = await showDialog<String>(context: context, builder: (context) => AlertDialog(
      title: const Text('Đổi tên tài liệu'),
      content: TextField(controller: controller, autofocus: true, maxLength: 120, decoration: const InputDecoration(labelText: 'Tên'),
        onSubmitted: (v) => Navigator.pop(context, v)),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
        FilledButton(onPressed: () => Navigator.pop(context, controller.text), child: const Text('Lưu')),
      ],
    ));
    if (name != null && name.trim().isNotEmpty && mounted) setState(() => _name = name.trim());
  }

  @override
  void initState() {
    super.initState();
    for (final page in _pages) { _refresh(page); }
    if (widget.startWithCamera) {
      WidgetsBinding.instance.addPostFrameCallback((_) async {
        await _scanMore();
        // Leaving the camera without a page leaves the scan.
        if (mounted && _pages.isEmpty) Navigator.pop(context);
      });
    }
  }

  ScanFilter _filterOf(_Page page) => page.filter ?? _filter;

  ScanPageEdit _edit(_Page page, {required int maxSide, required int quality, ScanFilter? filter}) =>
      ScanPageEdit(page.source, corners: page.corners, turns: page.turns, filter: filter ?? _filterOf(page), maxSide: maxSide, quality: quality,
          brightness: page.brightness, contrast: page.contrast);

  /// Redraws the picture of a page; a newer change wins over an older one still running.
  Future<void> _refresh(_Page page) async {
    final version = ++page.version;
    final preview = await compute(renderScanPage, _edit(page, maxSide: 1400, quality: 82));
    if (!mounted || version != page.version) return;
    setState(() => page.preview = preview);
  }

  void _setFilter(ScanFilter filter) {
    setState(() { _filter = filter; for (final page in _pages) { page.filter = null; } });
    for (final page in _pages) { _refresh(page); }
  }

  /// Takes pages with the camera. A single page is checked at once, as a scanner does: its crop, then its filter.
  Future<void> _scanMore() async {
    final result = await ScanReviewPage.capture(context);
    if (result == null || !mounted) return;
    final added = _add(result.pages);
    if (result.reviewEach && added.length == 1 && mounted) {
      final page = added.single;
      final corners = await Navigator.push<List<double>?>(context, MaterialPageRoute(builder: (_) => _CropPage(page: page, next: 'Tiếp')));
      if (!mounted) return;
      if (corners != null) { page.corners = corners.isEmpty ? null : corners; await _refresh(page); }
      if (mounted) await _openPage(_pages.indexOf(page), filters: true);
    }
  }

  Future<void> _pickMore() async {
    final picked = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['jpg', 'jpeg', 'png']);
    if (picked.isEmpty) return;
    final pages = <CapturedPage>[];
    for (final f in picked) {
      final bytes = await f.readAsBytes();
      pages.add(CapturedPage(bytes, await findPaperInPhoto(bytes)));
    }
    _add(pages);
  }

  List<_Page> _add(List<CapturedPage> captured) {
    if (!mounted || captured.isEmpty) return const [];
    final added = [for (final c in captured) _Page(c.bytes)..corners = c.corners];
    setState(() => _pages.addAll(added));
    for (final page in added) { _refresh(page); }
    return added;
  }

  void _move(_Page page, int to) => setState(() { _pages.remove(page); _pages.insert(to.clamp(0, _pages.length), page); });

  Future<void> _openPage(int index, {bool filters = false}) async {
    await Navigator.push(context, MaterialPageRoute(builder: (_) => _PageEditor(
      pages: _pages,
      initial: index,
      startWithFilters: filters,
      documentFilter: () => _filter,
      edit: _edit,
      refresh: _refresh,
      setDocumentFilter: _setFilter,
      remove: (page) => setState(() => _pages.remove(page)),
    )));
    if (mounted) setState(() {});
  }

  void _chooseFilter() => showModalBottomSheet<void>(context: context, showDragHandle: true, builder: (context) => SafeArea(child: Column(
    mainAxisSize: MainAxisSize.min,
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      const Padding(padding: EdgeInsets.fromLTRB(20, 0, 20, 8), child: Text('Bộ lọc cho mọi trang', style: TextStyle(fontWeight: FontWeight.w600, fontSize: 16))),
      for (final f in ScanFilter.values)
        ListTile(
          leading: Icon(_filterIcon(f)),
          title: Text(f.label),
          subtitle: Text(_filterHint(f)),
          trailing: _filter == f && _pages.every((p) => p.filter == null) ? const Icon(Icons.check) : null,
          onTap: () { Navigator.pop(context); _setFilter(f); },
        ),
    ],
  )));

  /// Chooses the quality and the page size, then draws every page at that size with its crop, rotation and filter, and
  /// hands them back in order — or makes the PDF now to share it or save it on the phone, staying on this page.
  Future<void> _finish() async {
    if (_pages.isEmpty) { AppToast.error(context, 'Chưa có trang nào.'); return; }
    var quality = _Quality.high;
    final go = await showModalBottomSheet<_Export>(context: context, showDragHandle: true, isScrollControlled: true, builder: (context) => StatefulBuilder(builder: (context, setSheet) => SafeArea(child: Padding(
      padding: const EdgeInsets.fromLTRB(20, 0, 20, 16),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Xuất PDF · ${_pages.length} trang', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 8),
        SegmentedButton<_Quality>(
          segments: [for (final q in _Quality.values) ButtonSegment(value: q, label: Text(q.label))],
          selected: {quality},
          onSelectionChanged: (s) => setSheet(() => quality = s.first),
        ),
        const SizedBox(height: 6),
        Text(quality.hint, style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant)),
        const SizedBox(height: 16),
        Text('Khổ trang', style: Theme.of(context).textTheme.labelLarge),
        const SizedBox(height: 6),
        SegmentedButton<ScanPageSize>(
          segments: [for (final s in ScanPageSize.values) ButtonSegment(value: s, label: Text(s.label))],
          selected: {_pageSize},
          onSelectionChanged: (s) => setSheet(() => _pageSize = s.first),
        ),
        const SizedBox(height: 16),
        FilledButton.icon(onPressed: () => Navigator.pop(context, _Export.done), icon: const Icon(Icons.picture_as_pdf_outlined), label: const Text('Tạo PDF')),
        const SizedBox(height: 8),
        Row(children: [
          Expanded(child: OutlinedButton.icon(onPressed: () => Navigator.pop(context, _Export.share), icon: const Icon(Icons.share_outlined), label: const Text('Chia sẻ'))),
          const SizedBox(width: 8),
          Expanded(child: OutlinedButton.icon(onPressed: () => Navigator.pop(context, _Export.save), icon: const Icon(Icons.download_outlined), label: const Text('Lưu về máy'))),
        ]),
      ]),
    ))));
    if (go == null || !mounted) return;
    setState(() => _finishing = true);
    try {
      final edits = _pages.map((p) => _edit(p, maxSide: quality.maxSide, quality: quality.quality)).toList();
      final pages = await compute(renderScanPages, edits);
      final document = ScanDocument(pages, name: _name, pageSize: _pageSize);
      if (go == _Export.done) {
        if (mounted) Navigator.pop(context, document);
        return;
      }
      if (mounted) setState(() => _readingText = true);
      final exported = await SearchablePdf.build(document);
      if (mounted) setState(() => _readingText = false);
      final pdf = exported.bytes;
      if (exported.withoutTextBecause != null && mounted) {
        AppToast.error(context, SearchablePdf.noTextNotice(exported.withoutTextBecause!));
      }
      final fileName = '${document.fileName}.pdf';
      if (go == _Export.share) {
        await SharePlus.instance.share(ShareParams(
          files: [XFile.fromData(pdf, mimeType: 'application/pdf', name: fileName)],
          fileNameOverrides: [fileName],
          subject: document.fileName,
        ));
      } else {
        final saved = await FilePicker.saveFile(fileName: fileName, bytes: pdf, mimeType: 'application/pdf', dialogTitle: 'Lưu PDF');
        if (saved != null && mounted) AppToast.success(context, 'Đã lưu $fileName');
      }
    } on ScanTooLargeException catch (e) {
      if (mounted) AppToast.error(context, e.toString());
    } catch (e) {
      if (mounted) AppToast.error(context, 'Không xử lý được ảnh: $e');
    } finally {
      if (mounted) setState(() { _finishing = false; _readingText = false; });
    }
  }

  Future<bool> _confirmLeave() async {
    if (_pages.isEmpty) return true;
    final leave = await showDialog<bool>(context: context, builder: (context) => AlertDialog(
      title: const Text('Bỏ bản scan này?'),
      content: Text('${_pages.length} trang đã chụp sẽ không được lưu.'),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Ở lại')),
        FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Bỏ')),
      ],
    ));
    return leave == true;
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final width = MediaQuery.sizeOf(context).width;
    return PopScope(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) async {
        if (didPop || _finishing) return;
        if (await _confirmLeave() && context.mounted) Navigator.pop(context);
      },
      child: Scaffold(
        backgroundColor: scheme.surfaceContainerLowest,
        appBar: AppBar(
          // The document's name (tap to rename), with what is scanned and how many pages.
          title: InkWell(
            onTap: _finishing ? null : _rename,
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Row(children: [
                Flexible(child: Text(_name, overflow: TextOverflow.ellipsis)),
                const SizedBox(width: 6),
                Icon(Icons.edit_outlined, size: 16, color: scheme.onSurfaceVariant),
              ]),
              Text('${widget.title} · ${_pages.length} trang · bộ lọc ${_filter.label}', style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant)),
            ]),
          ),
        ),
        body: _pages.isEmpty
            ? Center(child: Padding(padding: const EdgeInsets.all(32), child: Column(mainAxisSize: MainAxisSize.min, children: [
                Icon(Icons.document_scanner_outlined, size: 64, color: scheme.primary),
                const SizedBox(height: 12),
                const Text('Chưa có trang nào', style: TextStyle(fontSize: 16, fontWeight: FontWeight.w600)),
                const SizedBox(height: 4),
                Text('Đặt giấy trên nền tối, camera sẽ tự tìm mép giấy và chụp.', textAlign: TextAlign.center, style: TextStyle(color: scheme.onSurfaceVariant)),
                const SizedBox(height: 16),
                if (ScanReviewPage.scannerAvailable) FilledButton.icon(onPressed: _scanMore, icon: const Icon(Icons.photo_camera_outlined), label: const Text('Chụp trang')),
                TextButton.icon(onPressed: _pickMore, icon: const Icon(Icons.photo_library_outlined), label: const Text('Nhập ảnh')),
              ])))
            : Column(children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 10, 16, 0),
                  child: Text('Chạm vào trang để cắt, lọc, xoay. Giữ và kéo trang để đổi thứ tự.', style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12)),
                ),
                Expanded(child: GridView.builder(
                  padding: const EdgeInsets.all(16),
                  gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(crossAxisCount: width > 600 ? 4 : 2, mainAxisSpacing: 16, crossAxisSpacing: 16, childAspectRatio: 0.7),
                  itemCount: _pages.length,
                  itemBuilder: (context, index) => _tile(index),
                )),
              ]),
        bottomNavigationBar: _finishing
            ? SafeArea(child: Padding(padding: const EdgeInsets.all(16), child: Row(mainAxisAlignment: MainAxisAlignment.center, children: [
                const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)), const SizedBox(width: 12),
                Text(_readingText ? 'Đang đọc chữ trên ${_pages.length} trang…' : 'Đang tạo PDF…'),
              ])))
            : BottomAppBar(child: Row(children: [
                if (ScanReviewPage.scannerAvailable) _BarButton(icon: Icons.add_a_photo_outlined, label: 'Chụp thêm', onTap: _scanMore),
                _BarButton(icon: Icons.photo_library_outlined, label: 'Nhập ảnh', onTap: _pickMore),
                _BarButton(icon: Icons.auto_fix_high_outlined, label: 'Bộ lọc', onTap: _pages.isEmpty ? null : _chooseFilter),
                const Spacer(),
                FilledButton.icon(onPressed: _pages.isEmpty ? null : _finish, icon: const Icon(Icons.check), label: const Text('Xong')),
              ])),
      ),
    );
  }

  /// A page of the grid: tap to edit it, hold and drag it onto another page to put it there.
  Widget _tile(int index) {
    final page = _pages[index];
    final scheme = Theme.of(context).colorScheme;
    Widget picture({double elevation = 1}) => Material(
      elevation: elevation,
      color: Colors.white,
      borderRadius: BorderRadius.circular(6),
      clipBehavior: Clip.antiAlias,
      child: page.preview == null
          ? const Center(child: SizedBox(width: 22, height: 22, child: CircularProgressIndicator(strokeWidth: 2)))
          : Image.memory(page.preview!, fit: BoxFit.contain, gaplessPlayback: true),
    );
    return DragTarget<_Page>(
      key: page.id,
      onWillAcceptWithDetails: (details) => details.data != page,
      onAcceptWithDetails: (details) => _move(details.data, _pages.indexOf(page)),
      builder: (context, candidates, _) => LongPressDraggable<_Page>(
        data: page,
        feedback: SizedBox(width: 120, height: 170, child: picture(elevation: 10)),
        childWhenDragging: Opacity(opacity: 0.25, child: picture()),
        child: GestureDetector(
          onTap: _finishing ? null : () => _openPage(index),
          child: Column(children: [
            Expanded(child: AnimatedContainer(
              duration: const Duration(milliseconds: 150),
              padding: const EdgeInsets.all(2),
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(8),
                border: Border.all(color: candidates.isNotEmpty ? scheme.primary : Colors.transparent, width: 2),
              ),
              child: picture(),
            )),
            const SizedBox(height: 6),
            Text('${index + 1}', style: TextStyle(fontWeight: FontWeight.w600, color: scheme.onSurfaceVariant)),
          ]),
        ),
      ),
    );
  }
}

IconData _filterIcon(ScanFilter f) => switch (f) {
      ScanFilter.auto => Icons.auto_awesome_outlined,
      ScanFilter.photo => Icons.photo_outlined,
      ScanFilter.original => Icons.image_outlined,
      ScanFilter.enhance => Icons.palette_outlined,
      ScanFilter.grayscale => Icons.gradient,
      ScanFilter.blackWhite => Icons.contrast,
    };

String _filterHint(ScanFilter f) => switch (f) {
      ScanFilter.auto => 'Tự chọn Màu cho trang có màu, Đen trắng cho trang chữ',
      ScanFilter.photo => 'Ảnh chụp, chỉ làm rõ nhẹ',
      ScanFilter.original => 'Ảnh như lúc chụp',
      ScanFilter.enhance => 'Giữ màu, nền giấy trắng, chữ rõ',
      ScanFilter.grayscale => 'Xám, bỏ màu',
      ScanFilter.blackWhite => 'Chữ đen trên nền trắng, tệp nhẹ',
    };

class _BarButton extends StatelessWidget {
  final IconData icon;
  final String label;
  final VoidCallback? onTap;
  final Color? color;
  const _BarButton({required this.icon, required this.label, this.onTap, this.color});
  @override
  Widget build(BuildContext context) => InkWell(
    onTap: onTap,
    borderRadius: BorderRadius.circular(8),
    child: Opacity(
      opacity: onTap == null ? 0.4 : 1,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          Icon(icon, color: color),
          const SizedBox(height: 2),
          Text(label, style: TextStyle(fontSize: 11, color: color)),
        ]),
      ),
    ),
  );
}

/// The pages one at a time, swiped left and right, with the tools for the page shown: crop, filter, rotate, retake, delete.
class _PageEditor extends StatefulWidget {
  final List<_Page> pages;
  final int initial;
  final ScanFilter Function() documentFilter;
  final ScanPageEdit Function(_Page page, {required int maxSide, required int quality, ScanFilter? filter}) edit;
  final Future<void> Function(_Page page) refresh;
  final void Function(ScanFilter filter) setDocumentFilter;
  final void Function(_Page page) remove;
  /// Opens with the filters shown, right after a page is taken.
  final bool startWithFilters;
  const _PageEditor({required this.pages, required this.initial, required this.documentFilter, required this.edit,
    required this.refresh, required this.setDocumentFilter, required this.remove, this.startWithFilters = false});
  @override
  State<_PageEditor> createState() => _PageEditorState();
}

class _PageEditorState extends State<_PageEditor> {
  late final PageController _controller = PageController(initialPage: widget.initial);
  late int _index = widget.initial;
  late bool _filters = widget.startWithFilters;
  /// The brightness and contrast sliders are shown.
  bool _adjust = false;
  /// Small pictures of the page shown with each filter.
  final Map<ScanFilter, Uint8List> _samples = {};
  int _samplesFor = -1;

  _Page get _page => widget.pages[_index];

  @override
  void initState() {
    super.initState();
    if (_filters) WidgetsBinding.instance.addPostFrameCallback((_) => _loadSamples());
  }

  Future<void> _changed(_Page page) async {
    setState(() {});
    await widget.refresh(page);
    if (mounted) setState(() {});
    if (_filters) _loadSamples(force: true);
  }

  Future<void> _loadSamples({bool force = false}) async {
    final page = _page;
    if (!force && _samplesFor == page.version) return;
    _samplesFor = page.version;
    _samples.clear();
    for (final f in ScanFilter.values) {
      final sample = await compute(renderScanPage, widget.edit(page, maxSide: 260, quality: 70, filter: f));
      if (!mounted || page != _page) return;
      setState(() => _samples[f] = sample);
    }
  }

  Future<void> _crop() async {
    final page = _page;
    final corners = await Navigator.push<List<double>?>(context, MaterialPageRoute(builder: (_) => _CropPage(page: page)));
    if (corners == null || !mounted) return;
    page.corners = corners.isEmpty ? null : corners;
    _changed(page);
  }

  void _rotate() { final page = _page; page.turns = (page.turns + 1) % 4; _changed(page); }

  Future<void> _retake() async {
    final page = _page;
    final result = await ScanReviewPage.capture(context, pages: 1);
    if (result == null || !mounted) return;
    page..source = result.pages.first.bytes..corners = result.pages.first.corners..turns = 0;
    _changed(page);
  }

  Future<void> _delete() async {
    final ok = await showDialog<bool>(context: context, builder: (context) => AlertDialog(
      title: Text('Xóa trang ${_index + 1}?'),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
        FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Xóa')),
      ],
    ));
    if (ok != true || !mounted) return;
    widget.remove(_page);
    if (widget.pages.isEmpty) { Navigator.pop(context); return; }
    setState(() => _index = math.min(_index, widget.pages.length - 1));
    _samplesFor = -1;
    if (_filters) _loadSamples();
  }

  void _setFilter(ScanFilter? filter) { final page = _page; page.filter = filter; _changed(page); }

  @override
  void dispose() { _controller.dispose(); super.dispose(); }

  @override
  Widget build(BuildContext context) {
    const light = Colors.white;
    final page = _page;
    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(
        backgroundColor: Colors.black,
        foregroundColor: light,
        title: Text('Trang ${_index + 1} / ${widget.pages.length}'),
      ),
      body: PageView.builder(
        controller: _controller,
        itemCount: widget.pages.length,
        onPageChanged: (i) { setState(() => _index = i); if (_filters) _loadSamples(); },
        itemBuilder: (context, i) {
          final p = widget.pages[i];
          return Padding(
            padding: const EdgeInsets.all(12),
            child: Center(child: p.preview == null
                ? const CircularProgressIndicator(color: light)
                : InteractiveViewer(maxScale: 5, child: Image.memory(p.preview!, gaplessPlayback: true))),
          );
        },
      ),
      bottomNavigationBar: SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
        if (_adjust) Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: Column(children: [
            _Slider(icon: Icons.light_mode_outlined, label: 'Độ sáng', value: page.brightness,
              onChanged: (v) => setState(() => page.brightness = v), onChangeEnd: (_) => _changed(page)),
            _Slider(icon: Icons.contrast, label: 'Tương phản', value: page.contrast,
              onChanged: (v) => setState(() => page.contrast = v), onChangeEnd: (_) => _changed(page)),
            Align(alignment: Alignment.centerRight, child: TextButton(
              style: TextButton.styleFrom(foregroundColor: light),
              onPressed: page.brightness == 0 && page.contrast == 0 ? null : () { page..brightness = 0..contrast = 0; _changed(page); },
              child: const Text('Đặt lại'),
            )),
          ]),
        ),
        if (_filters) SizedBox(
          height: 128,
          child: ListView(
            scrollDirection: Axis.horizontal,
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            children: [
              for (final f in ScanFilter.values) _FilterSample(
                label: f.label,
                image: _samples[f],
                selected: (page.filter ?? widget.documentFilter()) == f,
                onTap: () => _setFilter(f),
              ),
              Padding(
                padding: const EdgeInsets.only(left: 8),
                child: Center(child: OutlinedButton(
                  style: OutlinedButton.styleFrom(foregroundColor: light, side: const BorderSide(color: Colors.white54)),
                  onPressed: () { widget.setDocumentFilter(page.filter ?? widget.documentFilter()); setState(() {}); AppToast.success(context, 'Đã dùng bộ lọc này cho mọi trang.'); },
                  child: const Text('Dùng cho\nmọi trang', textAlign: TextAlign.center),
                )),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Row(mainAxisAlignment: MainAxisAlignment.spaceEvenly, children: [
            _BarButton(icon: Icons.crop, label: 'Cắt', color: light, onTap: _crop),
            _BarButton(icon: Icons.auto_fix_high_outlined, label: 'Bộ lọc', color: _filters ? Colors.lightBlueAccent : light,
              onTap: () { setState(() { _filters = !_filters; _adjust = false; }); if (_filters) _loadSamples(); }),
            _BarButton(icon: Icons.tune, label: 'Chỉnh', color: _adjust ? Colors.lightBlueAccent : light,
              onTap: () => setState(() { _adjust = !_adjust; _filters = false; })),
            _BarButton(icon: Icons.rotate_right, label: 'Xoay', color: light, onTap: _rotate),
            if (ScanReviewPage.scannerAvailable) _BarButton(icon: Icons.replay, label: 'Chụp lại', color: light, onTap: _retake),
            _BarButton(icon: Icons.delete_outline, label: 'Xóa', color: Colors.redAccent, onTap: _delete),
          ]),
        ),
      ])),
    );
  }
}

/// A slider from -1 to 1 with its name and value, on the dark page editor.
class _Slider extends StatelessWidget {
  final IconData icon;
  final String label;
  final double value;
  final ValueChanged<double> onChanged, onChangeEnd;
  const _Slider({required this.icon, required this.label, required this.value, required this.onChanged, required this.onChangeEnd});
  @override
  Widget build(BuildContext context) => Row(children: [
    Icon(icon, color: Colors.white70, size: 20),
    const SizedBox(width: 8),
    SizedBox(width: 82, child: Text(label, style: const TextStyle(color: Colors.white))),
    Expanded(child: Slider(value: value, min: -1, max: 1, divisions: 40, label: (value * 100).round().toString(),
      activeColor: Colors.lightBlueAccent, onChanged: onChanged, onChangeEnd: onChangeEnd)),
    SizedBox(width: 36, child: Text('${(value * 100).round()}', textAlign: TextAlign.right, style: const TextStyle(color: Colors.white70))),
  ]);
}

class _FilterSample extends StatelessWidget {
  final String label;
  final Uint8List? image;
  final bool selected;
  final VoidCallback onTap;
  const _FilterSample({required this.label, required this.image, required this.selected, required this.onTap});
  @override
  Widget build(BuildContext context) => GestureDetector(
    onTap: onTap,
    child: Padding(
      padding: const EdgeInsets.only(right: 10),
      child: Column(children: [
        Container(
          width: 64, height: 84,
          decoration: BoxDecoration(
            color: Colors.white10,
            borderRadius: BorderRadius.circular(6),
            border: Border.all(color: selected ? Colors.lightBlueAccent : Colors.transparent, width: 2),
          ),
          clipBehavior: Clip.antiAlias,
          child: image == null
              ? const Center(child: SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2, color: Colors.white)))
              : Image.memory(image!, fit: BoxFit.cover, gaplessPlayback: true),
        ),
        const SizedBox(height: 4),
        Text(label, style: TextStyle(color: selected ? Colors.lightBlueAccent : Colors.white, fontSize: 12)),
      ]),
    ),
  );
}

/// The photo as taken, the page's turns applied, with the paper's four corners to drag (and its edges, which move two
/// corners); a loupe shows the corner under the finger. Returns the corners as [ScanPageEdit.corners], an empty list for
/// the whole photo, or null when cancelled.
class _CropPage extends StatefulWidget {
  final _Page page;
  /// The label of the button that keeps the crop.
  final String next;
  const _CropPage({required this.page, this.next = 'Xong'});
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
  /// Where the finger is, for the loupe.
  Offset? _finger;

  int get _turns => widget.page.turns % 4;

  // A point of the photo as seen turned clockwise, and back.
  static Offset _toScreen(Offset p, int turns) { for (var i = 0; i < turns; i++) { p = Offset(1 - p.dy, p.dx); } return p; }
  static Offset _toPhoto(Offset p, int turns) { for (var i = 0; i < turns; i++) { p = Offset(p.dy, 1 - p.dx); } return p; }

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
    return [for (var j = 0; j < 4; j++) _toScreen(photo[(j - _turns + 4) % 4], _turns)];
  }

  /// Finds the paper's edges again in the photo.
  Future<void> _autoDetect() async {
    setState(() => _finding = true);
    final found = await findPaperInPhoto(widget.page.source);
    if (!mounted) return;
    setState(() { _finding = false; if (found != null) _corners = _fromPhoto(found); });
    if (found == null) AppToast.error(context, 'Không tìm thấy mép giấy. Hãy kéo các góc bằng tay.');
  }

  Future<void> _load() async {
    final image = await compute(renderScanPage, ScanPageEdit(widget.page.source, maxSide: 1600, quality: 85));
    final decoded = await decodeImageFromList(image);
    if (!mounted) return;
    setState(() { _image = image; _size = Size(decoded.width.toDouble(), decoded.height.toDouble()); });
  }

  List<double> _result() {
    final photo = [for (var k = 0; k < 4; k++) _toPhoto(_corners[(k + _turns) % 4], _turns)];
    final values = [for (final p in photo) ...[p.dx, p.dy]];
    final whole = [for (var i = 0; i < 8; i++) (values[i] - _full[i]).abs() < 0.005].every((v) => v);
    return whole ? const [] : values;
  }

  @override
  Widget build(BuildContext context) {
    const light = Colors.white;
    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(backgroundColor: Colors.black, foregroundColor: light, title: const Text('Cắt theo mép giấy')),
      body: _image == null || _size == null
          ? const Center(child: CircularProgressIndicator(color: light))
          : LayoutBuilder(builder: (context, constraints) {
              final shown = _turns.isOdd ? Size(_size!.height, _size!.width) : _size!;
              const pad = 28.0;
              final scale = math.min((constraints.maxWidth - pad * 2) / shown.width, (constraints.maxHeight - pad * 2) / shown.height);
              final rect = Rect.fromCenter(center: constraints.biggest.center(Offset.zero), width: shown.width * scale, height: shown.height * scale);
              Offset at(Offset p) => Offset(rect.left + p.dx * rect.width, rect.top + p.dy * rect.height);
              Offset norm(Offset p) => Offset(((p.dx - rect.left) / rect.width).clamp(0.0, 1.0), ((p.dy - rect.top) / rect.height).clamp(0.0, 1.0));
              Widget handle(Offset center, {required bool corner, required void Function(Offset delta) drag}) => Positioned(
                left: center.dx - 24, top: center.dy - 24, width: 48, height: 48,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onPanStart: (d) => setState(() => _finger = center),
                  onPanUpdate: (d) => setState(() { drag(Offset(d.delta.dx / rect.width, d.delta.dy / rect.height)); _finger = d.globalPosition - (context.findRenderObject() as RenderBox).localToGlobal(Offset.zero); }),
                  onPanEnd: (_) => setState(() => _finger = null),
                  child: Center(child: Container(
                    width: corner ? 22 : 16, height: corner ? 22 : 16,
                    decoration: BoxDecoration(
                      color: Colors.white.withValues(alpha: 0.25),
                      shape: corner ? BoxShape.circle : BoxShape.rectangle,
                      borderRadius: corner ? null : BorderRadius.circular(4),
                      border: Border.all(color: Colors.lightBlueAccent, width: 2.5),
                    ),
                  )),
                ),
              );
              final points = _corners.map(at).toList();
              return Stack(children: [
                Positioned.fromRect(rect: rect, child: RotatedBox(quarterTurns: _turns, child: Image.memory(_image!, fit: BoxFit.fill, gaplessPlayback: true))),
                Positioned.fill(child: IgnorePointer(child: CustomPaint(painter: _CropPainter(points)))),
                for (var i = 0; i < 4; i++)
                  handle(points[i], corner: true, drag: (d) => _corners[i] = norm(at(_corners[i] + d))),
                for (var i = 0; i < 4; i++)
                  handle(Offset.lerp(points[i], points[(i + 1) % 4], 0.5)!, corner: false, drag: (d) {
                    _corners[i] = norm(at(_corners[i] + d));
                    _corners[(i + 1) % 4] = norm(at(_corners[(i + 1) % 4] + d));
                  }),
                if (_finger != null)
                  Positioned(
                    left: _finger!.dx - 55, top: _finger!.dy - 55 - 100,
                    child: const RawMagnifier(
                      size: Size(110, 110),
                      magnificationScale: 2,
                      focalPointOffset: Offset(0, 100),
                      decoration: MagnifierDecoration(shape: CircleBorder(side: BorderSide(color: Colors.white, width: 2))),
                    ),
                  ),
              ]);
            }),
      bottomNavigationBar: SafeArea(child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 6),
        child: Row(mainAxisAlignment: MainAxisAlignment.spaceEvenly, children: [
          _BarButton(icon: Icons.close, label: 'Hủy', color: light, onTap: () => Navigator.pop(context)),
          _BarButton(icon: Icons.document_scanner_outlined, label: _finding ? 'Đang tìm…' : 'Tự động', color: light, onTap: _finding ? null : _autoDetect),
          _BarButton(icon: Icons.fullscreen, label: 'Toàn ảnh', color: light, onTap: () => setState(() => _corners = _fromPhoto(_full))),
          _BarButton(icon: Icons.check, label: widget.next, color: Colors.lightBlueAccent, onTap: _image == null ? null : () => Navigator.pop(context, _result())),
        ]),
      )),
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
    final outside = Path.combine(PathOperation.difference, Path()..addRect(Offset.zero & size), paper);
    canvas.drawPath(outside, Paint()..color = Colors.black.withValues(alpha: 0.55));
    canvas.drawPath(paper, Paint()
      ..color = Colors.lightBlueAccent
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2);
  }
  @override
  bool shouldRepaint(_CropPainter old) => old.points != points;
}
