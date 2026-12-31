import 'package:flutter/material.dart';
import '../../main.dart' show navigatorKey;

Future<bool> confirmScan(String message, {bool restore = false}) async {
  final context = navigatorKey.currentState?.overlay?.context;
  if (context == null || !context.mounted) return false;
  return await showDialog<bool>(
        context: context,
        builder: (dialog) => AlertDialog(
          title: Text(
            restore ? 'Tài liệu trong thùng rác' : 'Kiểm tra trước khi lưu',
          ),
          content: SingleChildScrollView(child: Text(message)),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(dialog, false),
              child: const Text('Hủy'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(dialog, true),
              child: Text(restore ? 'Khôi phục' : 'Vẫn lưu'),
            ),
          ],
        ),
      ) ??
      false;
}
