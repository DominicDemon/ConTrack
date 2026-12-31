import 'package:flutter/material.dart';
import '../services/session.dart';
import '../utils/theme_store.dart';

/// The same "16:30 02/12/2026" as the staff web and the customer portal.
String dateTimeText(DateTime d) {
  final l = d.toLocal();
  String two(int v) => v.toString().padLeft(2, '0');
  return '${two(l.hour)}:${two(l.minute)} ${two(l.day)}/${two(l.month)}/${l.year}';
}

/// The account avatar in the top bar: who is signed in, their role, and sign out.
class AccountButton extends StatelessWidget {
  const AccountButton({super.key});

  static String initials(String name) {
    final parts = name
        .trim()
        .split(RegExp(r'\s+'))
        .where((p) => p.isNotEmpty)
        .toList();
    if (parts.isEmpty) return '?';
    return (parts.length == 1
            ? parts.first.substring(0, 1)
            : parts.first.substring(0, 1) + parts.last.substring(0, 1))
        .toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final session = SessionService.current;
    final scheme = Theme.of(context).colorScheme;
    return Padding(
      padding: const EdgeInsets.only(right: 12),
      child: InkWell(
        customBorder: const CircleBorder(),
        onTap: () => _show(context),
        child: CircleAvatar(
          radius: 17,
          backgroundColor: scheme.primaryContainer,
          child: Text(
            initials(session?.name ?? ''),
            style: TextStyle(
              fontSize: 13,
              fontWeight: FontWeight.w700,
              color: scheme.onPrimaryContainer,
            ),
          ),
        ),
      ),
    );
  }

  void _show(BuildContext context) {
    final session = SessionService.current;
    showModalBottomSheet(
      context: context,
      showDragHandle: true,
      builder: (sheet) => SafeArea(
        child: Padding(
          padding: const EdgeInsets.fromLTRB(20, 0, 20, 16),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              ListTile(
                contentPadding: EdgeInsets.zero,
                leading: CircleAvatar(
                  child: Text(initials(session?.name ?? '')),
                ),
                title: Text(
                  session?.name ?? '',
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                subtitle: Text(
                  session?.isCustomer == true
                      ? 'Khách hàng${session!.account.isEmpty ? '' : ' · ${session.account}'}'
                      : 'Nhân viên · ${session?.account ?? ''}',
                ),
              ),
              const SizedBox(height: 8),
              const Text(
                'Giao diện',
                style: TextStyle(fontWeight: FontWeight.w600),
              ),
              const SizedBox(height: 8),
              ValueListenableBuilder<ThemeMode>(
                valueListenable: themeModeNotifier,
                builder: (context, mode, _) => SegmentedButton<ThemeMode>(
                  showSelectedIcon: false,
                  segments: const [
                    ButtonSegment(
                      value: ThemeMode.light,
                      icon: Icon(Icons.light_mode_outlined),
                      label: Text('Sáng'),
                    ),
                    ButtonSegment(
                      value: ThemeMode.dark,
                      icon: Icon(Icons.dark_mode_outlined),
                      label: Text('Tối'),
                    ),
                    ButtonSegment(
                      value: ThemeMode.system,
                      icon: Icon(Icons.phone_android),
                      label: Text('Theo máy'),
                    ),
                  ],
                  selected: {mode},
                  onSelectionChanged: (choice) =>
                      ThemeStore.choose(choice.first),
                ),
              ),
              const SizedBox(height: 16),
              OutlinedButton.icon(
                icon: const Icon(Icons.logout),
                label: const Text('Đăng xuất'),
                onPressed: () async {
                  Navigator.pop(sheet);
                  await SessionService.signOut();
                  if (context.mounted) {
                    Navigator.of(
                      context,
                    ).pushNamedAndRemoveUntil('/', (_) => false);
                  }
                },
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// The colour of a contract's or a scan's status, the same for staff and customers.
Color scanStatusColor(String status) => switch (status) {
  'Accepted' || 'Signed' || 'Completed' || 'Ready' => const Color(0xFF059669),
  'Rejected' || 'Cancelled' || 'Failed' => const Color(0xFFDC2626),
  'PendingReview' => const Color(0xFFD97706),
  'Draft' ||
  'Negotiating' ||
  'PendingApproval' ||
  'PendingSignature' => const Color(0xFF1C5A94),
  _ => const Color(0xFF475569),
};

/// A small coloured label for a status.
class StatusPill extends StatelessWidget {
  final String label;
  final Color color;
  const StatusPill(this.label, this.color, {super.key});
  @override
  Widget build(BuildContext context) {
    // The colours are chosen for a light page; on a dark one they are lightened to stay readable.
    final dark = Theme.of(context).brightness == Brightness.dark;
    final ink = dark ? Color.lerp(color, Colors.white, .45)! : color;
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: ink.withValues(alpha: dark ? .18 : .12),
        borderRadius: BorderRadius.circular(999),
      ),
      child: Text(
        label,
        style: TextStyle(color: ink, fontSize: 12, fontWeight: FontWeight.w600),
      ),
    );
  }
}

/// What a list says when it has nothing to show, with what to do next.
class EmptyState extends StatelessWidget {
  final IconData icon;
  final String title;
  final String message;
  const EmptyState({
    super.key,
    required this.icon,
    required this.title,
    this.message = '',
  });
  @override
  Widget build(BuildContext context) {
    final muted = Theme.of(context).colorScheme.onSurfaceVariant;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 48, horizontal: 24),
      child: Column(
        children: [
          Icon(icon, size: 48, color: muted.withValues(alpha: .6)),
          const SizedBox(height: 12),
          Text(
            title,
            textAlign: TextAlign.center,
            style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
          ),
          if (message.isNotEmpty) ...[
            const SizedBox(height: 6),
            Text(
              message,
              textAlign: TextAlign.center,
              style: TextStyle(color: muted),
            ),
          ],
        ],
      ),
    );
  }
}

/// A search box for the top of a list.
class SearchField extends StatelessWidget {
  final String hint;
  final ValueChanged<String> onChanged;
  const SearchField({super.key, required this.hint, required this.onChanged});
  @override
  Widget build(BuildContext context) => TextField(
    onChanged: onChanged,
    decoration: InputDecoration(
      hintText: hint,
      prefixIcon: const Icon(Icons.search),
      isDense: true,
    ),
  );
}
