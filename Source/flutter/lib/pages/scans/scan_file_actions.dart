import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:printing/printing.dart';
import 'package:file_picker/file_picker.dart';
import '../../services/scans/internal_api_client.dart';

class ScanFileActions extends StatelessWidget {
  const ScanFileActions({super.key, required this.enabled, required this.open});
  final bool enabled;
  final Future<void> Function(bool) open;
  @override
  Widget build(BuildContext context) => Wrap(
    children: [
      TextButton.icon(
        onPressed: enabled ? () => open(false) : null,
        icon: const Icon(Icons.visibility_outlined),
        label: const Text('Xem'),
      ),
      TextButton.icon(
        onPressed: enabled ? () => open(true) : null,
        icon: const Icon(Icons.download_outlined),
        label: const Text('Tải về'),
      ),
    ],
  );
}

Future<String?> _askKey(BuildContext context, String? message) {
  final controller = TextEditingController();
  return showDialog<String>(
    context: context,
    builder: (dialog) => AlertDialog(
      title: const Text('Key mở tệp'),
      content: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(message ?? 'Bản scan được mã hóa. Nhập key của bạn để mở.'),
          const SizedBox(height: 10),
          TextField(
            controller: controller,
            autofocus: true,
            obscureText: true,
            keyboardType: TextInputType.visiblePassword,
            decoration: const InputDecoration(
              labelText: 'Key',
              border: OutlineInputBorder(),
            ),
          ),
        ],
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.pop(dialog),
          child: const Text('Hủy'),
        ),
        FilledButton(
          onPressed: () {
            if (controller.text.trim().isNotEmpty) {
              Navigator.pop(dialog, controller.text.trim());
            }
          },
          child: const Text('Mở'),
        ),
      ],
    ),
  );
}

/// Opens the scan: an image on screen, a PDF saved to the phone. Asks for the key when the file is encrypted.

Future<void> staffFile(
  BuildContext context,
  String name,
  bool save,
  Future<http.Response> Function(String?) fetch,
) async {
  String? key;
  for (var i = 0; i < 4; i++) {
    try {
      final response = await fetch(key);
      if (context.mounted) await presentScan(context, name, save, response);
      return;
    } on InternalApiException catch (e) {
      if (!context.mounted) return;
      if (i == 3 ||
          !(e.code == 'FileKeyRequired' ||
              (e.statusCode == 400 &&
                  e.message.toLowerCase().contains('key')))) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(SnackBar(content: Text(e.message)));
        return;
      }
      key = await _askKey(context, i == 0 ? null : e.message);
      if (key == null || !context.mounted) return;
    } catch (_) {
      if (context.mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('Không tải được tệp.')));
      }
      return;
    }
  }
}

Future<void> presentScan(
  BuildContext context,
  String name,
  bool save,
  http.Response response,
) async {
  final type = response.headers['content-type']?.split(';').first;
  final bytes = response.bodyBytes;
  try {
    if (save) {
      final path = await FilePicker.saveFile(
        fileName: name,
        bytes: bytes,
        mimeType: type ?? 'application/octet-stream',
      );
      if (path != null && context.mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('Đã lưu tệp.')));
      }
      return;
    }
    final pdf =
        type == 'application/pdf' || name.toLowerCase().endsWith('.pdf');
    const failure = Center(child: Text('Không xem được tệp. Hãy thử Tải về.'));
    await Navigator.push<void>(
      context,
      MaterialPageRoute(
        builder: (_) => Scaffold(
          appBar: AppBar(title: Text(name)),
          body: pdf
              ? PdfPreview(
                  build: (_) => bytes,
                  useActions: false,
                  allowPrinting: false,
                  allowSharing: false,
                  onError: (_, _) => failure,
                )
              : InteractiveViewer(
                  maxScale: 6,
                  child: Center(
                    child: Image.memory(
                      bytes,
                      errorBuilder: (_, _, _) => failure,
                    ),
                  ),
                ),
        ),
      ),
    );
  } catch (_) {
    if (context.mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Không thể mở hoặc lưu tệp.')),
      );
    }
  }
}
