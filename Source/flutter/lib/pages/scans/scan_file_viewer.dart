import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:pdfrx/pdfrx.dart';

import '../../services/scans/customer_scan_api.dart' show RememberedFileKey;
import '../../services/scans/internal_api_client.dart';
import '../../utils/app_toast.dart';

/// A scanned file on the whole screen (PDF or image), with a button to save it to the phone.
class ScanFileViewerPage extends StatefulWidget {
  final Uint8List bytes;
  final String fileName;
  final String contentType;
  const ScanFileViewerPage({super.key, required this.bytes, required this.fileName, required this.contentType});

  static bool canShow(String contentType) => contentType.startsWith('application/pdf') || contentType.startsWith('image/');

  /// Shows the file; a type that cannot be shown is saved to the phone instead.
  static Future<void> open(BuildContext context, {required Uint8List bytes, required String fileName, required String contentType}) async {
    if (!canShow(contentType)) return _save(context, bytes, fileName, contentType);
    await Navigator.of(context).push(MaterialPageRoute<void>(
      fullscreenDialog: true,
      builder: (_) => ScanFileViewerPage(bytes: bytes, fileName: fileName, contentType: contentType),
    ));
  }

  static Future<void> _save(BuildContext context, Uint8List bytes, String fileName, String contentType) async {
    try {
      final path = await FilePicker.saveFile(fileName: fileName, bytes: bytes, mimeType: contentType);
      if (context.mounted && path != null) AppToast.success(context, 'Đã lưu tệp về điện thoại.');
    } catch (_) {
      if (context.mounted) AppToast.error(context, 'Không lưu được tệp về điện thoại.');
    }
  }

  @override
  State<ScanFileViewerPage> createState() => _ScanFileViewerPageState();
}

class _ScanFileViewerPageState extends State<ScanFileViewerPage> {
  static int _opened = 0;

  // The viewer caches documents by this name, and two signed copies of a contract can have the same file name.
  final String _sourceName = 'scan-${++_opened}';

  static Widget _failed() => const Center(child: Padding(
        padding: EdgeInsets.all(24),
        child: Text('Không hiển thị được tệp này. Bạn có thể bấm nút tải về để mở bằng ứng dụng khác.',
            textAlign: TextAlign.center, style: TextStyle(color: Colors.white)),
      ));

  @override
  Widget build(BuildContext context) => Scaffold(
        backgroundColor: Colors.black,
        appBar: AppBar(
          backgroundColor: Colors.black,
          foregroundColor: Colors.white,
          title: Text(widget.fileName, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 16)),
          actions: [
            IconButton(
              tooltip: 'Lưu về điện thoại',
              icon: const Icon(Icons.download_outlined),
              onPressed: () => ScanFileViewerPage._save(context, widget.bytes, widget.fileName, widget.contentType),
            ),
          ],
        ),
        body: SafeArea(
          child: widget.contentType.startsWith('image/')
              ? InteractiveViewer(maxScale: 6, child: Center(child: Image.memory(widget.bytes, errorBuilder: (_, _, _) => _failed())))
              : PdfViewer.data(
                  widget.bytes,
                  sourceName: _sourceName,
                  params: PdfViewerParams(
                    backgroundColor: Colors.black,
                    errorBannerBuilder: (_, _, _, _) => _failed(),
                  ),
                ),
        ),
      );
}

/// Opens an employee's scan. The key is asked for when the file is encrypted and kept while signed in.
/// Throws [InternalApiException] for any other failure.
Future<void> openStaffScan(
  BuildContext context, {
  required String fileName,
  required Future<http.Response> Function(String? fileKey) download,
}) async {
  String? key = RememberedFileKey.value.isEmpty ? null : RememberedFileKey.value;
  for (var attempt = 0; ; attempt++) {
    try {
      final response = await download(key);
      if (key != null) RememberedFileKey.touch(key);
      if (!context.mounted) return;
      return await ScanFileViewerPage.open(context,
          bytes: response.bodyBytes, fileName: fileName, contentType: response.headers['content-type'] ?? 'application/octet-stream');
    } on InternalApiException catch (e) {
      final wrong = e.statusCode == 400 && key != null && e.message.toLowerCase().contains('key');
      if ((e.code != 'FileKeyRequired' && !wrong) || attempt >= 3 || !context.mounted) rethrow;
      RememberedFileKey.forget();
      key = await _askKey(context, wrong ? e.message : null);
      if (key == null || !context.mounted) return;
    }
  }
}

Future<String?> _askKey(BuildContext context, String? message) {
  var typed = '';
  return showDialog<String>(context: context, builder: (dialog) {
    void done() { if (typed.trim().isNotEmpty) Navigator.pop(dialog, typed.trim()); }
    return AlertDialog(
      title: const Text('Key mở tệp'),
      content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(message ?? 'Bản scan được mã hóa. Nhập key của bạn để mở.'),
        const SizedBox(height: 10),
        TextField(autofocus: true, obscureText: true, keyboardType: TextInputType.visiblePassword,
            onChanged: (v) => typed = v, onSubmitted: (_) => done(),
            decoration: const InputDecoration(labelText: 'Key', border: OutlineInputBorder())),
      ]),
      actions: [
        TextButton(onPressed: () => Navigator.pop(dialog), child: const Text('Hủy')),
        FilledButton(onPressed: done, child: const Text('Mở')),
      ],
    );
  });
}
