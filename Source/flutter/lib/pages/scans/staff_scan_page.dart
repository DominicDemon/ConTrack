import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import '../../models/scans/signed_scan_dto.dart';
import '../../services/scans/searchable_pdf.dart';
import '../../services/scans/internal_api_client.dart';
import '../../services/scans/signed_scan_api.dart';
import '../../services/session.dart';
import '../../utils/app_toast.dart';
import '../../widgets/app_ui.dart';
import 'scan_file_viewer.dart';
import 'scan_review_page.dart';

Color _statusColor(String status) => switch (status) {
      'Accepted' || 'Signed' || 'Completed' => const Color(0xFF059669),
      'Rejected' || 'Cancelled' || 'Failed' => const Color(0xFFDC2626),
      'PendingReview' || 'PendingSignature' => const Color(0xFFD97706),
      _ => const Color(0xFF475569),
    };

/// An employee's Scan: the contracts signed on paper, to scan the signed copy and send it for checking.
class StaffScanPage extends StatefulWidget {
  /// Shown inside the Scan tabs (no app bar of its own).
  final bool embedded;
  const StaffScanPage({super.key, this.embedded = false});
  @override
  State<StaffScanPage> createState() => _StaffScanPageState();
}

class _StaffScanPageState extends State<StaffScanPage> {
  List<SignedContractItem>? _items;
  String? _error;
  String _query = '';

  @override
  void initState() { super.initState(); _load(); }

  Future<void> _load() async {
    try {
      final items = await SignedScanApi.contracts();
      if (mounted) setState(() { _items = items; _error = null; });
    } on InternalApiException catch (e) {
      if (mounted) setState(() => _error = e.statusCode == 403 ? 'Tài khoản của bạn chưa được giao việc lưu bản ký giấy.' : e.message);
    } catch (_) {
      if (mounted) setState(() => _error = 'Không tải được danh sách hợp đồng.');
    }
  }

  List<SignedContractItem> get _visible {
    final q = _query.trim().toLowerCase();
    return (_items ?? const <SignedContractItem>[]).where((c) => q.isEmpty
        || '${c.documentCode ?? ''} ${c.documentName} ${c.customerName}'.toLowerCase().contains(q)).toList();
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final body = RefreshIndicator(
        onRefresh: _load,
        child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 24), children: [
          Text('Chọn hợp đồng đã ký giấy để quét bản có chữ ký, đóng dấu và gửi kiểm tra.', style: TextStyle(color: scheme.onSurfaceVariant)),
          const SizedBox(height: 12),
          SearchField(hint: 'Tìm mã, tên hợp đồng hoặc khách hàng', onChanged: (v) => setState(() => _query = v)),
          const SizedBox(height: 12),
          if (_error != null) EmptyState(icon: Icons.lock_outline, title: _error!),
          if (_error == null && _items == null) const Padding(padding: EdgeInsets.all(40), child: Center(child: CircularProgressIndicator())),
          if (_error == null && _items != null && _visible.isEmpty)
            const EmptyState(icon: Icons.task_alt, title: 'Không có hợp đồng nào cần bản ký giấy', message: 'Hợp đồng ký giấy sẽ hiện ở đây khi tới bước ký.'),
          ..._visible.map((c) => Card(
            margin: const EdgeInsets.only(bottom: 10),
            child: InkWell(
              borderRadius: BorderRadius.circular(12),
              onTap: () async {
                await Navigator.push(context, MaterialPageRoute(builder: (_) => StaffScanDetailPage(item: c)));
                _load();
              },
              child: Padding(padding: const EdgeInsets.all(14), child: Row(children: [
                CircleAvatar(backgroundColor: scheme.primaryContainer, child: Icon(Icons.description_outlined, color: scheme.onPrimaryContainer)),
                const SizedBox(width: 12),
                Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(c.documentCode ?? 'Chưa cấp mã', style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text(c.documentName, maxLines: 1, overflow: TextOverflow.ellipsis),
                  Text(c.customerName, style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12)),
                ])),
                const SizedBox(width: 8),
                StatusPill(c.paperEvidenceStatus == null ? SignedScanLabels.contractStatus(c.contractStatus) : SignedScanLabels.evidenceStatus(c.paperEvidenceStatus!),
                    _statusColor(c.paperEvidenceStatus ?? c.contractStatus)),
              ])),
            ),
          )),
        ]),
      );
    if (widget.embedded) return body;
    return Scaffold(appBar: AppBar(title: const Text('Bản ký giấy'), actions: const [AccountButton()]), body: body);
  }
}

/// One contract: the signed copies sent so far, and scanning a new one.
class StaffScanDetailPage extends StatefulWidget {
  final SignedContractItem item;
  const StaffScanDetailPage({super.key, required this.item});
  @override
  State<StaffScanDetailPage> createState() => _StaffScanDetailPageState();
}

class _StaffScanDetailPageState extends State<StaffScanDetailPage> {
  SignedContractOverview? _overview;
  String? _error;
  bool _busy = false;
  String? _opening;
  bool get _scannerAvailable => !kIsWeb && (defaultTargetPlatform == TargetPlatform.android || defaultTargetPlatform == TargetPlatform.iOS);

  @override
  void initState() { super.initState(); _load(); }

  Future<void> _load() async {
    try {
      final overview = await SignedScanApi.overview(widget.item.documentId);
      if (mounted) setState(() { _overview = overview; _error = null; });
    } on InternalApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    }
  }

  /// Scan the signed paper, review the pages, pick the date written on it, then send it as one PDF.
  Future<void> _scan() async {
    final overview = _overview;
    if (overview?.currentVersion == null) return;
    try {
      final document = await ScanReviewPage.scan(context, title: 'Bản ký giấy', name: 'ban-ky-${overview!.documentCode ?? overview.documentId}');
      if (document == null || !mounted) return;
      final signDate = await showDatePicker(context: context, helpText: 'Ngày ký ghi trên bản giấy',
          initialDate: DateTime.now(), firstDate: DateTime(2000), lastDate: DateTime.now());
      if (signDate == null || !mounted) return;
      setState(() => _busy = true);
      final pdf = await SearchablePdf.build(document);
      if (pdf.withoutTextBecause != null && mounted) AppToast.error(context, SearchablePdf.noTextNotice(pdf.withoutTextBecause!));
      final file = ScanFile(bytes: pdf.bytes, fileName: '${document.fileName}.pdf', contentType: 'application/pdf');
      final updated = await SignedScanApi.upload(overview.documentId, versionId: overview.currentVersion!.versionId, signDate: signDate, file: file);
      if (!mounted) return;
      setState(() => _overview = updated);
      AppToast.success(context, 'Đã gửi bản ký giấy để kiểm tra.');
    } on InternalApiException catch (e) {
      if (mounted) AppToast.error(context, e.message);
    } catch (e) {
      if (mounted) AppToast.error(context, e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _open(SignedEvidenceItem evidence) async {
    if (_opening != null) return;
    setState(() => _opening = evidence.evidenceId);
    try {
      await openStaffScan(context, fileName: evidence.fileName, download: (key) => SignedScanApi.file(evidence.evidenceId, fileKey: key));
    } on InternalApiException catch (e) {
      if (mounted) AppToast.error(context, e.message);
    } finally {
      if (mounted) setState(() => _opening = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final o = _overview;
    final canUpload = (SessionService.current?.canUploadScans ?? false) && (o?.canUpload ?? false);
    return Scaffold(
      appBar: AppBar(title: Text(widget.item.documentCode ?? 'Hợp đồng')),
      body: RefreshIndicator(onRefresh: _load, child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        if (_error != null) EmptyState(icon: Icons.error_outline, title: _error!),
        if (_error == null && o == null) const Padding(padding: EdgeInsets.all(40), child: Center(child: CircularProgressIndicator())),
        if (o != null) ...[
          Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(o.documentName, style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w700)),
            const SizedBox(height: 6),
            Text('Khách hàng: ${o.customerName}'),
            if (o.currentVersion != null) Text('Phiên bản ${o.currentVersion!.versionNo}'),
            const SizedBox(height: 10),
            StatusPill(SignedScanLabels.contractStatus(o.contractStatus), _statusColor(o.contractStatus)),
          ]))),
          if (!canUpload && o.uploadBlockedReason != null) Padding(
            padding: const EdgeInsets.only(top: 8),
            child: Text(o.uploadBlockedReason!, style: TextStyle(color: scheme.onSurfaceVariant)),
          ),
          const SizedBox(height: 16),
          Text('Bản ký đã gửi', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          if (o.evidences.isEmpty) const EmptyState(icon: Icons.document_scanner_outlined, title: 'Chưa có bản ký nào', message: 'Quét bản giấy đã ký và đóng dấu để gửi kiểm tra.'),
          ...o.evidences.map((e) => Card(margin: const EdgeInsets.only(bottom: 10), clipBehavior: Clip.antiAlias, child: ListTile(
            onTap: () => _open(e),
            leading: _opening == e.evidenceId
                ? const SizedBox(width: 24, height: 24, child: CircularProgressIndicator(strokeWidth: 2))
                : const Icon(Icons.picture_as_pdf_outlined),
            title: Text(e.fileName, maxLines: 1, overflow: TextOverflow.ellipsis),
            subtitle: Text('Ngày ký ${SignedScanLabels.signDate(e.signDate)} · ${e.uploadedByName}${e.review?.note == null ? '' : '\n${e.review!.note}'}\nBấm để xem'),
            trailing: StatusPill(SignedScanLabels.evidenceStatus(e.status), _statusColor(e.status)),
          ))),
        ],
      ])),
      bottomNavigationBar: o == null || !canUpload || !_scannerAvailable ? null : SafeArea(minimum: const EdgeInsets.all(16), child: FilledButton.icon(
        onPressed: _busy ? null : _scan,
        style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(52), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14))),
        icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2, color: Colors.white)) : const Icon(Icons.document_scanner),
        label: Text(_busy ? 'Đang gửi…' : 'Quét bản ký giấy'),
      )),
    );
  }
}
