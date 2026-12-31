part of 'scan_review_page.dart';

// Quality and OCR apply to this export. Page size and name belong to the draft.
class _ExportSheet extends StatefulWidget {
  const _ExportSheet({
    required this.pages,
    required this.name,
    required this.rename,
    required this.size,
    required this.onSize,
  });
  final List<_Page> pages;
  final String Function() name;
  final Future<void> Function() rename;
  final ScanPageSize size;
  final ValueChanged<ScanPageSize> onSize;

  @override
  State<_ExportSheet> createState() => _ExportSheetState();
}

typedef _ExportChoice = ({
  _Export action,
  _Quality quality,
  bool ocr,
  int reviewAt,
});

class _ExportSheetState extends State<_ExportSheet> {
  late ScanPageSize size = widget.size;
  _Quality quality = _Quality.high;
  bool ocr = false;
  Color get ink => Theme.of(context).colorScheme.primary;

  void choose(_Export action, {int reviewAt = 0}) {
    Navigator.pop<_ExportChoice>(context, (
      action: action,
      quality: quality,
      ocr: ocr,
      reviewAt: reviewAt,
    ));
  }

  Widget _notices() {
    final flagged = <int, String>{};
    var pending = 0;
    for (final (i, page) in widget.pages.indexed) {
      final issue = _warning(widget.pages, i);
      if (issue != null) {
        flagged[i] = issue.label;
      } else if (page.quality == null) {
        pending++;
      }
    }
    if (flagged.isEmpty && pending == 0) return const SizedBox.shrink();
    final dark = Theme.of(context).brightness == Brightness.dark;
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: Row(
          children: [
            if (pending > 0)
              Padding(
                padding: const EdgeInsets.only(right: 12),
                child: Text('Đang kiểm tra $pending trang…'),
              ),
            for (final entry in flagged.entries)
              Padding(
                padding: const EdgeInsets.only(right: 8),
                child: TextButton.icon(
                  style: TextButton.styleFrom(
                    foregroundColor: dark
                        ? Colors.amberAccent
                        : const Color(0xff8a4b00),
                    backgroundColor: dark
                        ? const Color(0xff412d19)
                        : const Color(0xffffefd9),
                    minimumSize: const Size(0, 44),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(12),
                    ),
                  ),
                  onPressed: () => choose(_Export.review, reviewAt: entry.key),
                  icon: const Icon(Icons.visibility_outlined, size: 18),
                  label: Row(
                    children: [
                      Text(
                        'Trang ${entry.key + 1} · ${entry.value}',
                        style: const TextStyle(
                          fontSize: 13,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      const SizedBox(width: 6),
                      const Icon(Icons.chevron_right, size: 18),
                    ],
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _options<T>(
    String title,
    List<T> items,
    String Function(T) label,
    T current,
    ValueChanged<T> select,
  ) {
    final scheme = Theme.of(context).colorScheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          title,
          style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w600),
        ),
        const SizedBox(height: 7),
        DecoratedBox(
          decoration: BoxDecoration(
            color: scheme.brightness == Brightness.dark
                ? scheme.surfaceContainerHighest
                : scheme.surface,
            borderRadius: BorderRadius.circular(14),
          ),
          child: Padding(
            padding: const EdgeInsets.all(3),
            child: Row(
              children: [
                for (final item in items)
                  Expanded(
                    child: Semantics(
                      selected: item == current,
                      button: true,
                      child: Material(
                        borderRadius: BorderRadius.circular(11),
                        color: current == item
                            ? scheme.primary
                            : Colors.transparent,
                        child: InkWell(
                          borderRadius: BorderRadius.circular(11),
                          onTap: () => select(item),
                          child: Container(
                            alignment: Alignment.center,
                            constraints: const BoxConstraints(minHeight: 44),
                            padding: const EdgeInsets.symmetric(
                              horizontal: 4,
                              vertical: 6,
                            ),
                            child: FittedBox(
                              fit: BoxFit.scaleDown,
                              child: Text(
                                label(item),
                                maxLines: 1,
                                style: TextStyle(
                                  color: current == item
                                      ? scheme.onPrimary
                                      : scheme.onSurface,
                                  fontSize: 14,
                                  fontWeight: current == item
                                      ? FontWeight.w700
                                      : FontWeight.w500,
                                ),
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final caption = TextStyle(
      color: scheme.onSurfaceVariant,
      fontSize: 13,
      height: 1.35,
      fontWeight: FontWeight.w400,
    );
    final secondary = TextButton.styleFrom(
      foregroundColor: ink,
      minimumSize: const Size(0, 48),
      padding: const EdgeInsets.symmetric(horizontal: 4),
    );
    return SafeArea(
      top: false,
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(20, 10, 20, 12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Center(
              child: Container(
                height: 4,
                width: 38,
                decoration: BoxDecoration(
                  color: scheme.outlineVariant,
                  borderRadius: BorderRadius.circular(4),
                ),
              ),
            ),
            const SizedBox(height: 4),
            Row(
              children: [
                const Expanded(
                  child: Text(
                    'Xuất PDF',
                    style: TextStyle(fontSize: 21, fontWeight: FontWeight.w700),
                  ),
                ),
                IconButton(
                  tooltip: 'Đóng',
                  onPressed: () => Navigator.pop(context),
                  icon: const Icon(Icons.close_rounded, size: 22),
                ),
              ],
            ),
            const SizedBox(height: 4),
            ListenableBuilder(
              listenable: Listenable.merge(widget.pages),
              builder: (context, _) {
                final thumb = widget.pages.first.preview;
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    InkWell(
                      onTap: () async {
                        await widget.rename();
                        if (mounted) setState(() {});
                      },
                      borderRadius: BorderRadius.circular(10),
                      child: Row(
                        children: [
                          Container(
                            width: 43,
                            height: 56,
                            clipBehavior: Clip.antiAlias,
                            decoration: BoxDecoration(
                              color: Colors.white,
                              border: Border.all(color: scheme.outlineVariant),
                              borderRadius: BorderRadius.circular(5),
                            ),
                            child: thumb == null
                                ? const Icon(
                                    Icons.picture_as_pdf_outlined,
                                    color: Colors.black54,
                                  )
                                : Image.memory(
                                    thumb,
                                    cacheWidth: 140,
                                    fit: BoxFit.contain,
                                  ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  widget.name(),
                                  maxLines: 2,
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(
                                    fontSize: 16,
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                                const SizedBox(height: 3),
                                Text(
                                  'PDF  ·  ${widget.pages.length} trang',
                                  style: caption,
                                ),
                              ],
                            ),
                          ),
                          Padding(
                            padding: const EdgeInsets.all(10),
                            child: Icon(
                              Icons.edit_outlined,
                              size: 19,
                              color: ink,
                              semanticLabel: 'Đổi tên tài liệu',
                            ),
                          ),
                        ],
                      ),
                    ),
                    _notices(),
                  ],
                );
              },
            ),
            const SizedBox(height: 18),
            _options(
              'Chất lượng',
              _Quality.values,
              (q) => q.label,
              quality,
              (q) => setState(() => quality = q),
            ),
            const SizedBox(height: 6),
            Text(quality.hint, style: caption),
            const SizedBox(height: 16),
            _options('Khổ trang', ScanPageSize.values, (s) => s.label, size, (
              s,
            ) {
              if (s == size) return;
              setState(() => size = s);
              widget.onSize(s);
            }),
            const SizedBox(height: 10),
            SwitchListTile.adaptive(
              contentPadding: EdgeInsets.zero,
              activeThumbColor: Colors.white,
              activeTrackColor: scheme.primary,
              inactiveThumbColor: Colors.white,
              inactiveTrackColor: scheme.outlineVariant,
              title: const Text(
                'PDF có thể tìm kiếm',
                style: TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
              ),
              subtitle: Text(
                'Bật để gửi ảnh đến ConTrack nhận diện chữ (OCR).',
                style: caption,
              ),
              value: ocr,
              onChanged: (value) => setState(() => ocr = value),
            ),
            const SizedBox(height: 14),
            FilledButton.icon(
              onPressed: () => choose(_Export.done),
              style: _scanActionStyle(context),
              icon: const Icon(Icons.picture_as_pdf_outlined, size: 21),
              label: const Text('Tạo PDF'),
            ),
            const SizedBox(height: 6),
            Row(
              children: [
                for (final (action, icon, label) in [
                  (_Export.share, Icons.ios_share_rounded, 'Chia sẻ'),
                  (_Export.save, Icons.file_download_outlined, 'Lưu về máy'),
                ])
                  Expanded(
                    child: TextButton(
                      onPressed: () => choose(action),
                      style: secondary,
                      child: FittedBox(
                        fit: BoxFit.scaleDown,
                        child: Row(
                          children: [
                            Icon(icon, size: 20),
                            const SizedBox(width: 7),
                            Text(
                              label,
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                                fontSize: 14,
                              ),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
