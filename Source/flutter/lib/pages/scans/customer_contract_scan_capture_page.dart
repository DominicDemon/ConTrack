import 'dart:typed_data';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import '../../models/scans/signed_scan_dto.dart';
import '../../services/scans/searchable_pdf.dart';
import '../../services/scans/customer_scan_api.dart';
import '../../utils/app_toast.dart';
import '../../utils/scan_pdf_builder.dart';
import '../login_page.dart';
import 'scan_review_page.dart';

class CustomerContractScanCapturePage extends StatefulWidget {
  final SignedContractItem contract;
  const CustomerContractScanCapturePage({super.key, required this.contract});
  @override
  State<CustomerContractScanCapturePage> createState() => _CustomerContractScanCapturePageState();
}

class _CustomerContractScanCapturePageState extends State<CustomerContractScanCapturePage> {
  final List<Uint8List> _images = [];
  ScanPageSize _pageSize = ScanPageSize.a4;
  ScanFile? _pdf;
  bool _busy = false;
  String? _error;
  bool get _scannerAvailable => !kIsWeb && (defaultTargetPlatform == TargetPlatform.android || defaultTargetPlatform == TargetPlatform.iOS);

  Future<void> _scan() async {
    // Camera first, then the document with the pages kept so far.
    final reviewed = await ScanReviewPage.scan(context, pages: List.of(_images), title: 'Bản scan hợp đồng');
    if (reviewed == null || !mounted) return;
    setState(() { _pdf = null; _images..clear()..addAll(reviewed.pages); _pageSize = reviewed.pageSize; _error = null; });
  }

  Future<void> _pick() async {
    final picked = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['pdf', 'jpg', 'jpeg', 'png']);
    if (picked.isEmpty || !mounted) return;
    final bytes = await Future.wait(picked.map((f) => f.readAsBytes()));
    if (!mounted) return;
    final pdfs = picked.where((f) => f.extension?.toLowerCase() == 'pdf').toList();
    if (pdfs.isNotEmpty && picked.length != 1) { setState(() => _error = 'Chọn một PDF hoặc nhiều ảnh, không trộn hai loại.'); return; }
    if (pdfs.isNotEmpty) {
      final f = pdfs.single;
      setState(() { _images.clear(); _pdf = ScanFile(bytes: bytes[picked.indexOf(f)], fileName: f.name, contentType: 'application/pdf'); _error = null; });
    } else {
      await _review([..._images, ...bytes]);
    }
  }

  /// Opens the page review (filters, rotate, reorder, delete, add pages); the reviewed pages replace the current ones.
  Future<void> _review(List<Uint8List> pages) async {
    if (!mounted || pages.isEmpty) return;
    final reviewed = await ScanReviewPage.open(context, pages, title: 'Bản scan hợp đồng');
    if (reviewed == null || !mounted) return;
    setState(() { _pdf = null; _images..clear()..addAll(reviewed.pages); _pageSize = reviewed.pageSize; _error = null; });
  }

  Future<void> _upload() async {
    if (_pdf == null && _images.isEmpty) { setState(() => _error = 'Hãy chụp hoặc chọn bản scan.'); return; }
    setState(() { _busy = true; _error = null; });
    try {
      var file = _pdf;
      if (file == null) {
        final pdf = await SearchablePdf.build(ScanDocument(List.of(_images), pageSize: _pageSize));
        if (pdf.withoutTextBecause != null && mounted) AppToast.error(context, SearchablePdf.noTextNotice(pdf.withoutTextBecause!));
        file = ScanFile(bytes: pdf.bytes, fileName: 'scan-${widget.contract.documentCode ?? widget.contract.documentId}.pdf', contentType: 'application/pdf');
      }
      if (!mounted) return;
      if (file.bytes.length > ScanPdfBuilder.maxBytes) throw Exception('Tệp vượt quá giới hạn 20 MB.');
      final confirm = await showDialog<bool>(context: context, builder: (context) => AlertDialog(
        title: const Text('Lưu bản scan?'), content: const Text('Bản scan sẽ được lưu ngay vào hợp đồng của bạn.'),
        actions: [TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')), FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Lưu'))],
      ));
      if (confirm != true || !mounted) return;
      await CustomerScanApi.instance.upload(widget.contract.documentId, file: file);
      if (!mounted) return;
      AppToast.success(context, 'Đã lưu bản scan vào hợp đồng của bạn.');
      Navigator.pop(context, true);
    } on CustomerScanException catch (e) {
      if (e.isUnauthorized && mounted) { await Navigator.push(context, MaterialPageRoute(builder: (_) => const LoginPage(returnWhenDone: true))); }
      else if (mounted) setState(() => _error = e.message);
    } catch (e) { if (mounted) setState(() => _error = e.toString().replaceFirst('Exception: ', '')); }
    finally { if (mounted) setState(() => _busy = false); }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Bản scan hợp đồng')),
    body: ListView(padding: const EdgeInsets.all(16), children: [
      Text('${widget.contract.documentCode ?? 'Hợp đồng'} · ${widget.contract.documentName}', style: Theme.of(context).textTheme.titleMedium),
      const SizedBox(height: 8), const Text('Tệp được lưu trực tiếp cho hợp đồng của bạn.'),
      const SizedBox(height: 16), Wrap(spacing: 8, children: [
        if (_scannerAvailable) FilledButton.tonalIcon(onPressed: _busy ? null : _scan, icon: const Icon(Icons.document_scanner), label: const Text('Quét bằng camera')),
        OutlinedButton.icon(onPressed: _busy ? null : _pick, icon: const Icon(Icons.attach_file), label: const Text('Chọn PDF / ảnh')),
      ]),
      if (_pdf != null) ListTile(title: Text(_pdf!.fileName), trailing: IconButton(onPressed: () => setState(() => _pdf = null), icon: const Icon(Icons.close))),
      if (_images.isNotEmpty) ListTile(
        leading: ClipRRect(borderRadius: BorderRadius.circular(4), child: Image.memory(_images.first, width: 40, height: 56, fit: BoxFit.cover)),
        title: Text('${_images.length} trang ảnh sẽ ghép thành PDF'),
        subtitle: const Text('Chạm để xem lại: bộ lọc, xoay, sắp xếp, xóa trang'),
        onTap: _busy ? null : () => _review(List.of(_images)),
        trailing: IconButton(tooltip: 'Bỏ các trang', onPressed: () => setState(_images.clear), icon: const Icon(Icons.close))),
      if (_error != null) Padding(padding: const EdgeInsets.only(top: 12), child: Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error))),
    ]),
    bottomNavigationBar: SafeArea(minimum: const EdgeInsets.all(16), child: FilledButton.icon(onPressed: _busy ? null : _upload, icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.save), label: Text(_busy ? 'Đang lưu…' : 'Lưu bản scan'))),
  );
}
