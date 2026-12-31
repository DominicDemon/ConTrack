import 'dart:async';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'scan_file_actions.dart';

import '../../models/scans/signed_scan_dto.dart';
import '../../services/scans/searchable_pdf.dart';
import '../../services/scans/scan_draft.dart';
import '../../services/scans/internal_api_client.dart';
import '../../services/scans/scanned_contract_api.dart';
import '../../services/session.dart';
import '../../utils/app_toast.dart';
import '../../utils/scan_pdf_builder.dart';
import '../../widgets/app_ui.dart';
import 'scan_review_page.dart';
import 'staff_scan_page.dart';

const _green = Color(0xFF059669),
    _amber = Color(0xFFD97706),
    _blue = Color(0xFF1C5A94),
    _red = Color(0xFFDC2626);

Color _jobColor(String status) => switch (status) {
  'SUCCESS' => _green,
  'NEED_REVIEW' => _amber,
  'FAILED' => _red,
  _ => _blue,
};

String _date(DateTime d) => dateTimeText(d);

String _size(int bytes) => bytes >= 1024 * 1024
    ? '${(bytes / 1024 / 1024).toStringAsFixed(1)} MB'
    : '${(bytes / 1024).ceil()} KB';

bool get _scannerAvailable =>
    !kIsWeb &&
    (defaultTargetPlatform == TargetPlatform.android ||
        defaultTargetPlatform == TargetPlatform.iOS);

/// An employee's Scan: the paper-signed copies of contracts made in the software, and contracts signed outside it,
/// each shown to those allowed to work on it.
class StaffScanHome extends StatelessWidget {
  const StaffScanHome({super.key});

  @override
  Widget build(BuildContext context) {
    final session = SessionService.current;
    final signed =
        session == null || session.canViewSignedScans || session.canUploadScans;
    final outside = session?.canViewScanned ?? false;
    if (!outside) return const StaffScanPage();
    if (!signed) {
      return Scaffold(
        appBar: AppBar(
          title: const Text('Hợp đồng ngoài'),
          actions: const [AccountButton()],
        ),
        body: const ScannedContractsView(),
      );
    }
    return DefaultTabController(
      length: 2,
      child: Scaffold(
        appBar: AppBar(
          title: const Text('Scan'),
          actions: const [AccountButton()],
          bottom: const TabBar(
            tabs: [
              Tab(text: 'Bản ký giấy'),
              Tab(text: 'Hợp đồng ngoài'),
            ],
          ),
        ),
        body: const TabBarView(
          children: [StaffScanPage(embedded: true), ScannedContractsView()],
        ),
      ),
    );
  }
}

/// Contracts signed outside the software: scan or upload them, and follow what OCR reads (as "Hợp đồng scan" on the web).
class ScannedContractsView extends StatefulWidget {
  const ScannedContractsView({super.key});
  @override
  State<ScannedContractsView> createState() => _ScannedContractsViewState();
}

class _ScannedContractsViewState extends State<ScannedContractsView> {
  ScannedFilter _filter = ScannedFilter.all;
  String _query = '';
  List<ScannedJob>? _jobs;
  ScannedSummary? _summary;
  int _page = 1;
  bool _hasMore = false, _loadingMore = false, _uploading = false;
  String? _error;
  Timer? _poll, _debounce;
  bool get _canUpload => SessionService.current?.canUploadScanned ?? false;

  @override
  void initState() {
    super.initState();
    _load();
    // While files are being read, their state updates by itself.
    _poll = Timer.periodic(const Duration(seconds: 6), (_) {
      if ((_summary?.reading ?? 0) > 0 ||
          (_jobs?.any((j) => j.reading) ?? false)) {
        _load(silent: true);
      }
    });
  }

  @override
  void dispose() {
    _poll?.cancel();
    _debounce?.cancel();
    super.dispose();
  }

  Future<void> _load({bool silent = false}) async {
    try {
      final first = await ScannedContractApi.list(
        filter: _filter,
        query: _query,
      );
      // A refresh keeps the pages already loaded.
      final more = <ScannedJob>[];
      for (var p = 2; silent && p <= _page; p++) {
        more.addAll(
          (await ScannedContractApi.list(
            filter: _filter,
            query: _query,
            page: p,
          )).jobs,
        );
      }
      if (!mounted) return;
      setState(() {
        _jobs = [...first.jobs, ...more];
        _summary = first.summary;
        if (!silent) _page = 1;
        _hasMore = _page * first.pageSize < first.total;
        _error = null;
      });
    } on InternalApiException catch (e) {
      if (!silent && mounted) {
        setState(
          () => _error = e.statusCode == 403
              ? 'Tài khoản của bạn chưa được giao việc với hợp đồng scan.'
              : e.message,
        );
      }
    } catch (_) {
      if (!silent && mounted) {
        setState(() => _error = 'Không tải được danh sách.');
      }
    }
  }

  Future<void> _more() async {
    setState(() => _loadingMore = true);
    try {
      final next = await ScannedContractApi.list(
        filter: _filter,
        query: _query,
        page: _page + 1,
      );
      if (!mounted) return;
      setState(() {
        _jobs = [...?_jobs, ...next.jobs];
        _page = next.page;
        _hasMore = next.hasMore;
      });
    } on InternalApiException catch (e) {
      if (mounted) AppToast.error(context, e.message);
    } finally {
      if (mounted) setState(() => _loadingMore = false);
    }
  }

  void _search(String value) {
    _query = value;
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 400), () {
      setState(() => _jobs = null);
      _load();
    });
  }

  Future<void> _add() async {
    final choice = await showModalBottomSheet<String>(
      context: context,
      showDragHandle: true,
      builder: (sheet) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (_scannerAvailable)
              ListTile(
                leading: const Icon(Icons.document_scanner_outlined),
                title: const Text('Quét bằng camera'),
                subtitle: const Text(
                  'Chụp các trang của một hợp đồng, ghép thành một PDF',
                ),
                onTap: () => Navigator.pop(sheet, 'camera'),
              ),
            ListTile(
              leading: const Icon(Icons.upload_file_outlined),
              title: const Text('Chọn tệp có sẵn'),
              subtitle: Text(
                'PDF, JPG hoặc PNG, tối đa ${ScannedContractApi.maxFiles} tệp mỗi lượt',
              ),
              onTap: () => Navigator.pop(sheet, 'files'),
            ),
          ],
        ),
      ),
    );
    if (choice == null || !mounted) return;
    DraftReceipt? receipt;
    final files = choice == 'camera'
        ? await _fromCamera((value) => receipt = value)
        : await _fromFiles();
    if (files == null || files.isEmpty || !mounted) return;
    setState(() => _uploading = true);
    try {
      await ScanDraftStore.upload(
        receipt,
        () => ScannedContractApi.upload(files),
      );
      if (!mounted) return;
      AppToast.success(
        context,
        files.length == 1
            ? 'Đã tải lên. Hệ thống đang đọc nội dung hợp đồng.'
            : 'Đã tải lên ${files.length} tệp. Hệ thống đang đọc nội dung.',
      );
      setState(() {
        _filter = ScannedFilter.all;
        _jobs = null;
      });
      await _load();
    } on InternalApiException catch (e) {
      if (mounted) AppToast.error(context, e.message);
    } finally {
      if (mounted) setState(() => _uploading = false);
    }
  }

  /// Scan the pages and review them (crop, filters, order, the document's name, the page size), then one PDF.
  Future<List<ScanFile>?> _fromCamera(
    ValueChanged<DraftReceipt?> prepared,
  ) async {
    try {
      final now = DateTime.now();
      String two(int v) => v.toString().padLeft(2, '0');
      final document = await ScanReviewPage.scan(
        context,
        title: 'Hợp đồng scan',
        draftKey: 'external',
        name:
            'hop-dong-${now.year}${two(now.month)}${two(now.day)}-${two(now.hour)}${two(now.minute)}',
      );
      if (document == null || !mounted) return null;
      final name = document.fileName;
      setState(() => _uploading = true);
      final pdf = await SearchablePdf.build(document);
      if (pdf.withoutTextBecause != null && mounted) {
        AppToast.error(
          context,
          SearchablePdf.noTextNotice(pdf.withoutTextBecause!),
        );
      }
      if (pdf.bytes.length > ScanPdfBuilder.maxBytes) {
        throw const FormatException(
          'Bản scan vượt 20 MB. Hãy bớt trang rồi thử lại.',
        );
      }
      prepared(document.draftReceipt);
      return [
        ScanFile(
          bytes: pdf.bytes,
          fileName: '$name.pdf',
          contentType: 'application/pdf',
        ),
      ];
    } on FormatException catch (e) {
      if (mounted) {
        AppToast.error(context, e.message);
        setState(() => _uploading = false);
      }
    } catch (e) {
      if (mounted) {
        AppToast.error(context, e.toString());
        setState(() => _uploading = false);
      }
    }
    return null;
  }

  Future<List<ScanFile>?> _fromFiles() async {
    final picked = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: const ['pdf', 'jpg', 'jpeg', 'png'],
    );
    if (picked.isEmpty || !mounted) return null;
    if (picked.length > ScannedContractApi.maxFiles) {
      AppToast.error(
        context,
        'Mỗi lượt tải tối đa ${ScannedContractApi.maxFiles} tệp.',
      );
      return null;
    }
    final files = <ScanFile>[];
    for (final f in picked) {
      final bytes = await f.readAsBytes();
      if (bytes.isEmpty || bytes.length > ScanPdfBuilder.maxBytes) {
        if (mounted) {
          AppToast.error(context, '“${f.name}” rỗng hoặc vượt 20 MB.');
        }
        return null;
      }
      final ext = (f.extension ?? '').toLowerCase();
      files.add(
        ScanFile(
          bytes: bytes,
          fileName: f.name,
          contentType: ext == 'pdf'
              ? 'application/pdf'
              : ext == 'png'
              ? 'image/png'
              : 'image/jpeg',
        ),
      );
    }
    return files;
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final jobs = _jobs;
    return Scaffold(
      floatingActionButton: _canUpload
          ? FloatingActionButton.extended(
              onPressed: _uploading ? null : _add,
              icon: _uploading
                  ? const SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : const Icon(Icons.add),
              label: Text(_uploading ? 'Đang tải lên…' : 'Thêm bản scan'),
            )
          : null,
      body: RefreshIndicator(
        onRefresh: _load,
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
          children: [
            Text(
              'Hợp đồng ký ngoài phần mềm: quét hoặc tải lên, hệ thống tự đọc số hợp đồng, mã số thuế, khách hàng để tìm lại.',
              style: TextStyle(color: scheme.onSurfaceVariant),
            ),
            const SizedBox(height: 12),
            SearchField(hint: 'Tìm theo tên tệp', onChanged: _search),
            const SizedBox(height: 10),
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  for (final f in ScannedFilter.values)
                    Padding(
                      padding: const EdgeInsets.only(right: 8),
                      child: ChoiceChip(
                        label: Text(
                          _summary == null
                              ? f.label
                              : '${f.label} (${_summary!.count(f)})',
                        ),
                        selected: _filter == f,
                        onSelected: (_) {
                          setState(() {
                            _filter = f;
                            _jobs = null;
                          });
                          _load();
                        },
                      ),
                    ),
                ],
              ),
            ),
            if ((_summary?.reading ?? 0) > 0)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Row(
                  children: [
                    const SizedBox(
                      width: 14,
                      height: 14,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    ),
                    const SizedBox(width: 8),
                    Text(
                      'Đang đọc ${_summary!.reading} tệp…',
                      style: TextStyle(color: scheme.onSurfaceVariant),
                    ),
                  ],
                ),
              ),
            const SizedBox(height: 8),
            if (_error != null)
              EmptyState(icon: Icons.lock_outline, title: _error!),
            if (_error == null && jobs == null)
              const Padding(
                padding: EdgeInsets.all(40),
                child: Center(child: CircularProgressIndicator()),
              ),
            if (_error == null && jobs != null && jobs.isEmpty)
              EmptyState(
                icon: Icons.find_in_page_outlined,
                title: _query.isEmpty && _filter == ScannedFilter.all
                    ? 'Chưa có hợp đồng scan nào'
                    : 'Không có bản scan nào khớp bộ lọc',
                message:
                    _canUpload && _query.isEmpty && _filter == ScannedFilter.all
                    ? 'Bấm "Thêm bản scan" để quét hợp đồng giấy.'
                    : '',
              ),
            ...?jobs?.map(
              (j) => _JobCard(
                job: j,
                onTap: () async {
                  await Navigator.push(
                    context,
                    MaterialPageRoute(
                      builder: (_) =>
                          ScannedJobPage(jobId: j.jobId, title: j.fileName),
                    ),
                  );
                  _load(silent: true);
                },
              ),
            ),
            if (_hasMore)
              Center(
                child: TextButton(
                  onPressed: _loadingMore ? null : _more,
                  child: Text(_loadingMore ? 'Đang tải…' : 'Tải thêm'),
                ),
              ),
          ],
        ),
      ),
    );
  }
}

class _JobCard extends StatelessWidget {
  final ScannedJob job;
  final VoidCallback onTap;
  const _JobCard({required this.job, required this.onTap});

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final j = job;
    final found = [
      if (j.contractCode ?? j.foundContractCode case final code?)
        'Số HĐ: $code',
      ?j.foundCustomerName,
      if (j.foundTaxCode case final tax?) 'MST $tax',
    ];
    return Card(
      margin: const EdgeInsets.only(bottom: 10),
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.all(14),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Icon(
                    j.fileName.toLowerCase().endsWith('.pdf')
                        ? Icons.picture_as_pdf_outlined
                        : Icons.image_outlined,
                    color: scheme.primary,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      j.fileName,
                      style: const TextStyle(fontWeight: FontWeight.w600),
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  const SizedBox(width: 8),
                  StatusPill(
                    ScannedLabels.job(j.jobStatus),
                    _jobColor(j.jobStatus),
                  ),
                ],
              ),
              if (found.isNotEmpty)
                Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Text(
                    found.join(' · '),
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
              if (j.sameFileAs != null)
                Padding(
                  padding: const EdgeInsets.only(top: 4),
                  child: Text(
                    'Trùng nội dung với "${j.sameFileAs}"',
                    style: const TextStyle(color: _amber, fontSize: 12),
                  ),
                ),
              if (j.labels.isNotEmpty)
                Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      for (final l in j.labels)
                        StatusPill(l.name, _labelColor(l.color)),
                    ],
                  ),
                ),
              const SizedBox(height: 6),
              Text(
                [
                  j.uploadedBy,
                  _date(j.createdAt),
                  if (j.pageCount != null) '${j.pageCount} trang',
                  _size(j.sizeBytes),
                  if (j.contractId != null) 'Đã lập hồ sơ',
                ].join(' · '),
                style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

Color _labelColor(String hex) {
  final value = int.tryParse(hex.replaceFirst('#', ''), radix: 16);
  return value == null || hex.replaceFirst('#', '').length != 6
      ? const Color(0xFF475569)
      : Color(0xFF000000 | value);
}

/// The employee's file key, asked once while the app is open, to open encrypted scans.

/// One scan: what OCR read from it, its keywords, the contract made from it, and the file itself.
class ScannedJobPage extends StatefulWidget {
  final int jobId;
  final String title;
  const ScannedJobPage({super.key, required this.jobId, required this.title});
  @override
  State<ScannedJobPage> createState() => _ScannedJobPageState();
}

class _ScannedJobPageState extends State<ScannedJobPage> {
  ScannedJobDetail? _job;
  String? _error;
  bool _busy = false;
  Timer? _poll;
  bool get _canEdit => SessionService.current?.canUploadScanned ?? false;

  @override
  void initState() {
    super.initState();
    _load();
    _poll = Timer.periodic(const Duration(seconds: 5), (_) {
      if (_job?.reading ?? false) _load(silent: true);
    });
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }

  Future<void> _load({bool silent = false}) async {
    try {
      final job = await ScannedContractApi.job(widget.jobId);
      if (mounted) {
        setState(() {
          _job = job;
          _error = null;
        });
      }
    } on InternalApiException catch (e) {
      if (!silent && mounted) setState(() => _error = e.message);
    }
  }

  Future<void> _run(Future<void> Function() action, String done) async {
    setState(() => _busy = true);
    try {
      await action();
      if (!mounted) return;
      AppToast.success(context, done);
      await _load();
    } on InternalApiException catch (e) {
      if (mounted) AppToast.error(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _open(bool save) async {
    final job = _job!;
    setState(() => _busy = true);
    try {
      await staffFile(
        context,
        job.fileName,
        save,
        (key) =>
            ScannedContractApi.file(job.jobId, fileKey: key, download: save),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _addKeyword() async {
    String type = ScannedLabels.keywordTypes.keys.first;
    final value = TextEditingController();
    final ok = await showDialog<bool>(
      context: context,
      builder: (dialog) => StatefulBuilder(
        builder: (dialog, setDialog) => AlertDialog(
          title: const Text('Thêm từ khóa'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              DropdownButtonFormField<String>(
                initialValue: type,
                decoration: const InputDecoration(labelText: 'Loại'),
                items: [
                  for (final e in ScannedLabels.keywordTypes.entries)
                    DropdownMenuItem(value: e.key, child: Text(e.value)),
                ],
                onChanged: (v) => setDialog(() => type = v ?? type),
              ),
              TextField(
                controller: value,
                autofocus: true,
                decoration: const InputDecoration(
                  labelText: 'Giá trị',
                  helperText:
                      'Hệ thống đọc sót hoặc đọc sai thì thêm tay để tìm thấy ngay',
                ),
              ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(dialog, false),
              child: const Text('Hủy'),
            ),
            FilledButton(
              onPressed: () {
                if (value.text.trim().isNotEmpty) Navigator.pop(dialog, true);
              },
              child: const Text('Thêm'),
            ),
          ],
        ),
      ),
    );
    if (ok == true) {
      await _run(
        () => ScannedContractApi.addKeyword(
          widget.jobId,
          type,
          value.text.trim(),
        ),
        'Đã thêm từ khóa.',
      );
    }
  }

  Future<void> _delete() async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (dialog) => AlertDialog(
        title: const Text('Xóa bản scan?'),
        content: const Text(
          'Bản scan và các từ khóa của nó sẽ bị xóa. Không hoàn tác được.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialog, false),
            child: const Text('Hủy'),
          ),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: _red),
            onPressed: () => Navigator.pop(dialog, true),
            child: const Text('Xóa'),
          ),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    setState(() => _busy = true);
    try {
      await ScannedContractApi.delete(widget.jobId);
      if (!mounted) return;
      AppToast.success(context, 'Đã xóa bản scan.');
      Navigator.pop(context);
    } on InternalApiException catch (e) {
      if (mounted) {
        AppToast.error(context, e.message);
        setState(() => _busy = false);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final j = _job;
    final contract = j?.contract;
    final canDelete = j != null && _canEdit && !j.reading && contract == null;
    return Scaffold(
      appBar: AppBar(
        title: Text(widget.title, overflow: TextOverflow.ellipsis),
        actions: [
          if (canDelete)
            IconButton(
              tooltip: 'Xóa bản scan',
              onPressed: _busy ? null : _delete,
              icon: const Icon(Icons.delete_outline),
            ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: _load,
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.all(16),
          children: [
            if (_error != null)
              EmptyState(icon: Icons.error_outline, title: _error!),
            if (_error == null && j == null)
              const Padding(
                padding: EdgeInsets.all(40),
                child: Center(child: CircularProgressIndicator()),
              ),
            if (j != null) ...[
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(
                        children: [
                          Expanded(
                            child: Text(
                              j.fileName,
                              style: const TextStyle(
                                fontSize: 16,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                          ),
                          StatusPill(
                            ScannedLabels.job(j.jobStatus),
                            _jobColor(j.jobStatus),
                          ),
                        ],
                      ),
                      const SizedBox(height: 6),
                      Text(
                        '${j.uploadedBy} · ${_date(j.uploadedAt)} · ${_size(j.sizeBytes)}',
                        style: TextStyle(color: scheme.onSurfaceVariant),
                      ),
                      const SizedBox(height: 8),
                      if (j.reading)
                        Row(
                          children: [
                            const SizedBox(
                              width: 14,
                              height: 14,
                              child: CircularProgressIndicator(strokeWidth: 2),
                            ),
                            const SizedBox(width: 8),
                            Text(
                              j.pageCount == null
                                  ? 'Đang đọc nội dung…'
                                  : 'Đang đọc trang ${j.pagesRead ?? 0}/${j.pageCount}…',
                            ),
                          ],
                        ),
                      if (j.keywordError != null)
                        Text(
                          ScannedLabels.error(j.keywordError!),
                          style: const TextStyle(color: _red),
                        ),
                      const SizedBox(height: 10),
                      ScanFileActions(enabled: !_busy, open: _open),
                    ],
                  ),
                ),
              ),
              const SizedBox(height: 12),
              _Section(
                title: 'Hệ thống đọc được',
                children: [
                  _Row('Số hợp đồng', j.suggestion['contractCode']),
                  _Row('Tên khách hàng', j.suggestion['customerName']),
                  _Row('Mã số thuế', j.suggestion['taxCode']),
                  _Row('Số điện thoại', j.suggestion['phoneNumber']),
                ],
              ),
              _Section(
                title: 'Từ khóa để tìm',
                trailing: _canEdit
                    ? IconButton(
                        tooltip: 'Thêm từ khóa',
                        onPressed: _busy ? null : _addKeyword,
                        icon: const Icon(Icons.add),
                      )
                    : null,
                children: [
                  if (j.keywords.isEmpty)
                    Text(
                      j.reading ? 'Đang đọc…' : 'Chưa có từ khóa.',
                      style: TextStyle(color: scheme.onSurfaceVariant),
                    ),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: [
                      for (final k in j.keywords)
                        InputChip(
                          label: Text(
                            '${ScannedLabels.keywordTypes[k.type] ?? k.type}: ${k.value}${k.page == null ? '' : ' (tr. ${k.page})'}',
                            softWrap: true,
                            maxLines: 4,
                          ),
                          onDeleted: _canEdit && !_busy
                              ? () => _run(
                                  () => ScannedContractApi.removeKeyword(
                                    widget.jobId,
                                    k.id,
                                  ),
                                  'Đã xóa từ khóa.',
                                )
                              : null,
                        ),
                    ],
                  ),
                ],
              ),
              if (contract != null)
                _Section(
                  title: 'Hồ sơ hợp đồng',
                  children: [
                    _Row('Số hợp đồng', '${contract['contractCode'] ?? ''}'),
                    _Row('Tên hợp đồng', '${contract['contractName'] ?? ''}'),
                    _Row('Khách hàng', contract['customerName'] as String?),
                    _Row('Ngày ký', contract['signedDate'] as String?),
                    _Row(
                      'Giá trị',
                      contract['contractValue'] == null
                          ? null
                          : '${contract['contractValue']} ${contract['currency'] ?? ''}',
                    ),
                  ],
                ),
              if (contract == null)
                Text(
                  'Muốn lập hồ sơ hợp đồng từ bản scan này, mở mục Hợp đồng giấy scan trên web.',
                  style: TextStyle(
                    color: scheme.onSurfaceVariant,
                    fontSize: 12,
                  ),
                ),
            ],
          ],
        ),
      ),
    );
  }
}

class _Section extends StatelessWidget {
  final String title;
  final Widget? trailing;
  final List<Widget> children;
  const _Section({required this.title, required this.children, this.trailing});

  @override
  Widget build(BuildContext context) => Card(
    margin: const EdgeInsets.only(bottom: 12),
    child: Padding(
      padding: const EdgeInsets.fromLTRB(16, 8, 8, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  title,
                  style: const TextStyle(fontWeight: FontWeight.w700),
                ),
              ),
              ?trailing,
              if (trailing == null) const SizedBox(height: 40),
            ],
          ),
          Padding(
            padding: const EdgeInsets.only(right: 8),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: children,
            ),
          ),
        ],
      ),
    ),
  );
}

class _Row extends StatelessWidget {
  final String label;
  final String? value;
  const _Row(this.label, this.value);

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 6),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        SizedBox(
          width: 120,
          child: Text(
            label,
            style: TextStyle(
              color: Theme.of(context).colorScheme.onSurfaceVariant,
            ),
          ),
        ),
        Expanded(
          child: Text(
            value == null || value!.trim().isEmpty ? '—' : value!,
            style: const TextStyle(fontWeight: FontWeight.w500),
          ),
        ),
      ],
    ),
  );
}
