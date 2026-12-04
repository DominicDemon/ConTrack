import 'package:cross_file/cross_file.dart';
import 'package:cunning_document_scanner/cunning_document_scanner.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import '../../utils/app_toast.dart';
import '../../utils/scan_filters.dart';

/// One page of the scan being reviewed: the photo as taken plus what the user changed.
class _Page {
  _Page(this.source) : id = UniqueKey();
  final Key id;
  final Uint8List source;
  int turns = 0;
  /// Null follows the filter chosen for the whole document.
  ScanFilter? filter;
  Uint8List? preview;
  int version = 0;
}

/// Review after scanning, as document scanner apps do: a clean-up filter for every page, rotate, delete,
/// drag to reorder, open a page to check it, and add more pages. Returns the finished pages (JPEG) in order.
class ScanReviewPage extends StatefulWidget {
  final List<Uint8List> pages;
  final String title;
  const ScanReviewPage({super.key, required this.pages, this.title = 'Xem lại bản scan'});

  /// Opens the review; null when the user leaves without finishing.
  static Future<List<Uint8List>?> open(BuildContext context, List<Uint8List> pages, {String? title}) =>
      Navigator.push<List<Uint8List>>(context, MaterialPageRoute(builder: (_) => ScanReviewPage(pages: pages, title: title ?? 'Xem lại bản scan')));

  @override
  State<ScanReviewPage> createState() => _ScanReviewPageState();
}

class _ScanReviewPageState extends State<ScanReviewPage> {
  late final List<_Page> _pages = widget.pages.map(_Page.new).toList();
  ScanFilter _filter = ScanFilter.enhance;
  bool _finishing = false;
  bool get _scannerAvailable => !kIsWeb && (defaultTargetPlatform == TargetPlatform.android || defaultTargetPlatform == TargetPlatform.iOS);

  @override
  void initState() {
    super.initState();
    for (final page in _pages) { _refresh(page); }
  }

  ScanFilter _filterOf(_Page page) => page.filter ?? _filter;

  /// Redraws the small picture of a page; a newer change wins over an older one still running.
  Future<void> _refresh(_Page page) async {
    final version = ++page.version;
    final preview = await compute(renderScanPage, ScanPageEdit(page.source, turns: page.turns, filter: _filterOf(page), maxSide: 1000, quality: 80));
    if (!mounted || version != page.version) return;
    setState(() => page.preview = preview);
  }

  void _setFilter(ScanFilter filter) {
    setState(() => _filter = filter);
    for (final page in _pages.where((p) => p.filter == null)) { _refresh(page); }
  }

  void _rotate(_Page page, int by) { setState(() => page.turns = (page.turns + by) % 4); _refresh(page); }

  void _remove(_Page page) => setState(() => _pages.remove(page));

  Future<void> _scanMore() async {
    try {
      final paths = await CunningDocumentScanner.getPictures(noOfPages: 30, scannerSource: ScannerSource.camera);
      if (paths == null || paths.isEmpty) return;
      final images = await Future.wait(paths.map((path) => XFile(path).readAsBytes()));
      try { await CunningDocumentScanner.cleanCache(); } catch (_) {}
      _add(images);
    } on CunningDocumentScannerException catch (e) {
      if (mounted) AppToast.error(context, 'Không mở được trình quét: ${e.message}');
    }
  }

  Future<void> _pickMore() async {
    final picked = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['jpg', 'jpeg', 'png']);
    if (picked.isEmpty) return;
    _add(await Future.wait(picked.map((f) => f.readAsBytes())));
  }

  void _add(List<Uint8List> images) {
    if (!mounted || images.isEmpty) return;
    final added = images.map(_Page.new).toList();
    setState(() => _pages.addAll(added));
    for (final page in added) { _refresh(page); }
  }

  /// Draws every page at full size with its rotation and filter, then hands them back in order.
  Future<void> _finish() async {
    if (_pages.isEmpty) { AppToast.error(context, 'Chưa có trang nào.'); return; }
    setState(() => _finishing = true);
    try {
      final edits = _pages.map((p) => ScanPageEdit(p.source, turns: p.turns, filter: _filterOf(p))).toList();
      final pages = await compute(renderScanPages, edits);
      if (mounted) Navigator.pop(context, pages);
    } catch (e) {
      if (mounted) AppToast.error(context, 'Không xử lý được ảnh: $e');
    } finally {
      if (mounted) setState(() => _finishing = false);
    }
  }

  Future<void> _openPage(_Page page) async {
    await Navigator.push(context, MaterialPageRoute(builder: (_) => _PageViewer(
      number: _pages.indexOf(page) + 1,
      page: page,
      documentFilter: _filter,
      onChanged: (filter, turns) {
        setState(() { page.filter = filter; page.turns = turns; });
        _refresh(page);
      },
    )));
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(title: Text('${widget.title} · ${_pages.length} trang')),
      body: Column(children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 4),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Bộ lọc cho mọi trang', style: Theme.of(context).textTheme.labelLarge),
            const SizedBox(height: 6),
            Wrap(spacing: 8, runSpacing: 4, children: [
              for (final f in ScanFilter.values)
                ChoiceChip(label: Text(f.label), selected: _filter == f, onSelected: _finishing ? null : (_) => _setFilter(f)),
            ]),
            const SizedBox(height: 4),
            Text('Giữ và kéo để đổi thứ tự. Chạm vào trang để xem lớn và chọn bộ lọc riêng.', style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12)),
          ]),
        ),
        Expanded(
          child: _pages.isEmpty
              ? const Center(child: Text('Chưa có trang nào. Chụp thêm hoặc thêm ảnh.'))
              : ReorderableListView.builder(
                  padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
                  itemCount: _pages.length,
                  onReorderItem: (from, to) => setState(() => _pages.insert(to, _pages.removeAt(from))),
                  itemBuilder: (context, index) {
                    final page = _pages[index];
                    return Card(
                      key: page.id,
                      margin: const EdgeInsets.only(bottom: 12),
                      clipBehavior: Clip.antiAlias,
                      child: InkWell(
                        onTap: _finishing ? null : () => _openPage(page),
                        child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                          SizedBox(
                            width: 110, height: 150,
                            child: page.preview == null
                                ? const Center(child: SizedBox(width: 22, height: 22, child: CircularProgressIndicator(strokeWidth: 2)))
                                : Image.memory(page.preview!, fit: BoxFit.contain, gaplessPlayback: true),
                          ),
                          Expanded(child: Padding(
                            padding: const EdgeInsets.fromLTRB(12, 10, 4, 6),
                            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                              Text('Trang ${index + 1}', style: Theme.of(context).textTheme.titleSmall),
                              Text(page.filter == null ? 'Bộ lọc chung: ${_filter.label}' : 'Bộ lọc riêng: ${page.filter!.label}',
                                  style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12)),
                              const SizedBox(height: 4),
                              Wrap(children: [
                                IconButton(tooltip: 'Xoay trái', onPressed: _finishing ? null : () => _rotate(page, 3), icon: const Icon(Icons.rotate_left)),
                                IconButton(tooltip: 'Xoay phải', onPressed: _finishing ? null : () => _rotate(page, 1), icon: const Icon(Icons.rotate_right)),
                                IconButton(tooltip: 'Xóa trang', onPressed: _finishing ? null : () => _remove(page), icon: Icon(Icons.delete_outline, color: scheme.error)),
                              ]),
                            ]),
                          )),
                        ]),
                      ),
                    );
                  },
                ),
        ),
      ]),
      bottomNavigationBar: SafeArea(
        minimum: const EdgeInsets.all(12),
        child: Row(children: [
          if (_scannerAvailable)
            IconButton.filledTonal(tooltip: 'Chụp thêm trang', onPressed: _finishing ? null : _scanMore, icon: const Icon(Icons.document_scanner)),
          const SizedBox(width: 8),
          IconButton.outlined(tooltip: 'Thêm ảnh', onPressed: _finishing ? null : _pickMore, icon: const Icon(Icons.add_photo_alternate_outlined)),
          const SizedBox(width: 12),
          Expanded(child: FilledButton.icon(
            onPressed: _finishing || _pages.isEmpty ? null : _finish,
            icon: _finishing ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.check),
            label: Text(_finishing ? 'Đang xử lý…' : 'Xong (${_pages.length} trang)'),
          )),
        ]),
      ),
    );
  }
}

/// One page large: zoom to check it, rotate, and choose a filter for this page only.
class _PageViewer extends StatefulWidget {
  final int number;
  final _Page page;
  final ScanFilter documentFilter;
  final void Function(ScanFilter? filter, int turns) onChanged;
  const _PageViewer({required this.number, required this.page, required this.documentFilter, required this.onChanged});
  @override
  State<_PageViewer> createState() => _PageViewerState();
}

class _PageViewerState extends State<_PageViewer> {
  late ScanFilter? _filter = widget.page.filter;
  late int _turns = widget.page.turns;
  Uint8List? _image;
  int _version = 0;

  @override
  void initState() { super.initState(); _draw(); }

  Future<void> _draw() async {
    final version = ++_version;
    final image = await compute(renderScanPage, ScanPageEdit(widget.page.source, turns: _turns, filter: _filter ?? widget.documentFilter, maxSide: 1800, quality: 85));
    if (mounted && version == _version) setState(() => _image = image);
  }

  void _change({ScanFilter? filter, bool clearFilter = false, int? turns}) {
    setState(() { if (clearFilter) { _filter = null; } else if (filter != null) { _filter = filter; } if (turns != null) _turns = turns % 4; });
    widget.onChanged(_filter, _turns);
    _draw();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: Colors.black,
    appBar: AppBar(title: Text('Trang ${widget.number}'), actions: [
      IconButton(tooltip: 'Xoay trái', onPressed: () => _change(turns: _turns + 3), icon: const Icon(Icons.rotate_left)),
      IconButton(tooltip: 'Xoay phải', onPressed: () => _change(turns: _turns + 1), icon: const Icon(Icons.rotate_right)),
    ]),
    body: Center(child: _image == null
        ? const CircularProgressIndicator()
        : InteractiveViewer(maxScale: 5, child: Image.memory(_image!, gaplessPlayback: true))),
    bottomNavigationBar: SafeArea(child: Container(
      color: Theme.of(context).colorScheme.surface,
      padding: const EdgeInsets.all(12),
      child: Wrap(spacing: 8, runSpacing: 4, alignment: WrapAlignment.center, children: [
        ChoiceChip(label: Text('Theo bộ lọc chung (${widget.documentFilter.label})'), selected: _filter == null, onSelected: (_) => _change(clearFilter: true)),
        for (final f in ScanFilter.values)
          ChoiceChip(label: Text(f.label), selected: _filter == f, onSelected: (_) => _change(filter: f)),
      ]),
    )),
  );
}
