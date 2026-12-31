import 'dart:async';
import 'dart:convert';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:image/image.dart' as img;

import '../../config/app_config.dart';
import '../../models/support/ticket_dto.dart';
import '../../services/scans/customer_scan_api.dart';
import '../../services/scans/internal_api_client.dart';
import '../../services/session.dart';
import '../../services/support/staff_ticket_api.dart';
import '../../utils/app_toast.dart';
import '../../utils/note_limits.dart';
import '../../widgets/app_ui.dart';

// Hỗ trợ works as on the web: the customer portal's support for customers, SystemAdmin's support tickets
// for employees (the department head assigns and closes, the employees in charge report back).

bool get _isCustomer => SessionService.current?.isCustomer ?? true;

const _amber = Color(0xFFD97706),
    _blue = Color(0xFF1C5A94),
    _grey = Color(0xFF475569),
    _green = Color(0xFF059669);

/// The web's label and tone for each stage. A customer sees three steps: waiting for the head's approval is still being handled.
(String, Color) _stageLabel(TicketStage s) => switch (s) {
  TicketStage.open => ('Chờ tiếp nhận', _amber),
  TicketStage.inProgress => ('Đang xử lý', _blue),
  TicketStage.pendingHeadApproval =>
    _isCustomer ? ('Đang xử lý', _blue) : ('Chờ duyệt kết quả', _amber),
  TicketStage.resolved => ('Đã xử lý', _green),
};

const _priorities = ['Urgent', 'High', 'Medium', 'Low'];

(String, Color) _priorityLabel(String p) => switch (p.toLowerCase()) {
  'urgent' => ('Khẩn cấp', const Color(0xFFDC2626)),
  'high' => ('Cao', _amber),
  'low' => ('Thấp', _grey),
  _ => ('Bình thường', _grey),
};

String _date(DateTime d) => dateTimeText(d);

String _message(Object e) => e is CustomerScanException
    ? e.message
    : e is InternalApiException
    ? e.message
    : 'Không kết nối được máy chủ.';

/// An attached image: its address on the server; a data URL when just chosen on the phone, or sent long ago.
ImageProvider? _imageOf(String url) {
  if (url.startsWith('data:')) {
    try {
      return MemoryImage(UriData.parse(url).contentAsBytes());
    } catch (_) {
      return null;
    }
  }
  // A picture of a ticket is opened with the session of whoever reads it, like the ticket itself.
  if (!url.startsWith('/api/')) return null;
  return NetworkImage(
    '${AppConfig.internalApiBaseUrl}$url',
    headers: url.startsWith('/api/customer/')
        ? CustomerScanApi.instance.imageHeaders
        : InternalApiClient.instance.imageHeaders,
  );
}

/// Shrinks a photo as the portal does (at most 1600 px, JPEG) before it goes into the request.
String _toDataUrl(Uint8List bytes) {
  final decoded = img.decodeImage(bytes);
  if (decoded == null) return 'data:image/jpeg;base64,${base64Encode(bytes)}';
  final big = decoded.width > 1600 || decoded.height > 1600;
  final resized = !big
      ? decoded
      : decoded.width >= decoded.height
      ? img.copyResize(decoded, width: 1600)
      : img.copyResize(decoded, height: 1600);
  return 'data:image/jpeg;base64,${base64Encode(img.encodeJpg(resized, quality: 88))}';
}

// ───────────────────────────── List ─────────────────────────────

class TicketsPage extends StatefulWidget {
  const TicketsPage({super.key});
  @override
  State<TicketsPage> createState() => _TicketsPageState();
}

class _TicketsPageState extends State<TicketsPage> {
  List<TicketModel>? _tickets;
  String? _error;
  TicketStage? _stage;
  String? _priority;
  String _query = '';
  Timer? _poll;

  @override
  void initState() {
    super.initState();
    _load();
    // New tickets and status changes show up by themselves, as on the web.
    _poll = Timer.periodic(
      const Duration(seconds: 15),
      (_) => _load(silent: true),
    );
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }

  Future<void> _load({bool silent = false}) async {
    try {
      final rows = _isCustomer
          ? await CustomerScanApi.instance.tickets()
          : await StaffTicketApi.tickets();
      final tickets = rows.map(TicketModel.fromJson).toList()
        ..sort((a, b) => b.createdAt.compareTo(a.createdAt));
      if (mounted) {
        setState(() {
          _tickets = tickets;
          _error = null;
        });
      }
    } catch (e) {
      if (silent || !mounted) return;
      setState(
        () => _error = e is InternalApiException && e.statusCode == 403
            ? 'Tài khoản của bạn không xử lý yêu cầu hỗ trợ.'
            : _message(e),
      );
    }
  }

  List<TicketModel> get _visible {
    final q = _query.trim().toLowerCase();
    return (_tickets ?? const <TicketModel>[])
        .where(
          (t) =>
              (_stage == null || _shownStage(t.stage) == _stage) &&
              (_priority == null ||
                  t.priority.toLowerCase() == _priority!.toLowerCase()) &&
              (q.isEmpty ||
                  [
                    t.code,
                    t.subject,
                    t.tenantName,
                    t.department,
                    t.serviceName,
                  ].whereType<String>().join(' ').toLowerCase().contains(q)),
        )
        .toList();
  }

  /// A customer has one "Đang xử lý": work waiting for the head's approval counts in it.
  TicketStage _shownStage(TicketStage s) =>
      _isCustomer && s == TicketStage.pendingHeadApproval
      ? TicketStage.inProgress
      : s;

  int _count(TicketStage? s) => (_tickets ?? const [])
      .where((t) => s == null || _shownStage(t.stage) == s)
      .length;

  Future<void> _open(TicketModel ticket) async {
    await Navigator.push(
      context,
      MaterialPageRoute(builder: (_) => TicketDetailPage(ticketId: ticket.id)),
    );
    _load(silent: true);
  }

  Future<void> _create() async {
    final created = await Navigator.push<bool>(
      context,
      MaterialPageRoute(builder: (_) => const CreateTicketPage()),
    );
    if (created == true) _load(silent: true);
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final visible = _visible;
    return Scaffold(
      appBar: AppBar(
        title: Text('Yêu cầu hỗ trợ'),
        actions: const [AccountButton()],
      ),
      floatingActionButton: _isCustomer
          ? FloatingActionButton.extended(
              onPressed: _create,
              icon: const Icon(Icons.add),
              label: const Text('Gửi yêu cầu'),
            )
          : null,
      body: RefreshIndicator(
        onRefresh: _load,
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 96),
          children: [
            Row(
              children: [
                Expanded(
                  child: SearchField(
                    hint: _isCustomer
                        ? 'Tìm mã, tiêu đề, dịch vụ'
                        : 'Tìm mã, tiêu đề, khách hàng',
                    onChanged: (v) => setState(() => _query = v),
                  ),
                ),
                if (!_isCustomer) ...[
                  const SizedBox(width: 8),
                  PopupMenuButton<String?>(
                    tooltip: 'Độ ưu tiên',
                    initialValue: _priority,
                    onSelected: (v) => setState(() => _priority = v),
                    itemBuilder: (_) => [
                      const PopupMenuItem(
                        value: null,
                        child: Text('Tất cả độ ưu tiên'),
                      ),
                      for (final p in _priorities)
                        PopupMenuItem(
                          value: p,
                          child: Text(_priorityLabel(p).$1),
                        ),
                    ],
                    child: Badge(
                      isLabelVisible: _priority != null,
                      smallSize: 8,
                      child: Padding(
                        padding: const EdgeInsets.all(10),
                        child: Icon(
                          Icons.filter_list,
                          color: _priority != null ? scheme.primary : null,
                        ),
                      ),
                    ),
                  ),
                ],
              ],
            ),
            const SizedBox(height: 10),
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  for (final s in [
                    null,
                    ...TicketStage.values.where((s) => _shownStage(s) == s),
                  ])
                    Padding(
                      padding: const EdgeInsets.only(right: 8),
                      child: ChoiceChip(
                        label: Text(
                          '${s == null ? 'Tất cả' : _stageLabel(s).$1} (${_count(s)})',
                        ),
                        selected: _stage == s,
                        onSelected: (_) => setState(() => _stage = s),
                      ),
                    ),
                ],
              ),
            ),
            const SizedBox(height: 8),
            if (_error != null)
              EmptyState(icon: Icons.error_outline, title: _error!),
            if (_error == null && _tickets == null)
              const Padding(
                padding: EdgeInsets.all(40),
                child: Center(child: CircularProgressIndicator()),
              ),
            if (_error == null && _tickets != null && visible.isEmpty)
              EmptyState(
                icon: Icons.support_agent_outlined,
                title: _tickets!.isEmpty
                    ? (_isCustomer
                          ? 'Bạn chưa gửi yêu cầu nào'
                          : 'Chưa có yêu cầu hỗ trợ nào')
                    : 'Không có yêu cầu phù hợp',
                message: _tickets!.isEmpty && _isCustomer
                    ? 'Bấm "Gửi yêu cầu" khi cần công ty hỗ trợ.'
                    : '',
              ),
            ...visible.map(
              (t) => _TicketCard(ticket: t, onTap: () => _open(t)),
            ),
          ],
        ),
      ),
    );
  }
}

class _TicketCard extends StatelessWidget {
  final TicketModel ticket;
  final VoidCallback onTap;
  const _TicketCard({required this.ticket, required this.onTap});

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final t = ticket;
    final (label, color) = _stageLabel(t.stage);
    final (pLabel, pColor) = _priorityLabel(t.priority);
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
                children: [
                  Text(
                    t.code,
                    style: TextStyle(
                      color: scheme.primary,
                      fontWeight: FontWeight.w700,
                      fontFamily: 'monospace',
                    ),
                  ),
                  const Spacer(),
                  StatusPill(label, color),
                ],
              ),
              const SizedBox(height: 6),
              Text(
                t.subject,
                style: const TextStyle(
                  fontSize: 15,
                  fontWeight: FontWeight.w600,
                ),
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
              ),
              if (!_isCustomer && (t.tenantName ?? t.createdByName) != null)
                Padding(
                  padding: const EdgeInsets.only(top: 4),
                  child: Text(
                    t.tenantName ?? t.createdByName!,
                    style: TextStyle(color: scheme.onSurfaceVariant),
                  ),
                ),
              const SizedBox(height: 8),
              Row(
                children: [
                  if (!_isCustomer) ...[
                    StatusPill(pLabel, pColor),
                    const SizedBox(width: 8),
                  ],
                  Expanded(
                    child: Text(
                      [
                        if (t.serviceName != null) t.serviceName!,
                        if (t.department != null) t.department!,
                      ].join(' · '),
                      style: TextStyle(
                        color: scheme.onSurfaceVariant,
                        fontSize: 12,
                      ),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  const SizedBox(width: 10),
                  Text(
                    _date(t.createdAt),
                    style: TextStyle(
                      color: scheme.onSurfaceVariant,
                      fontSize: 12,
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}

// ───────────────────────────── Create (customer) ─────────────────────────────

/// The two departments a customer can send a request to (as on the portal).
const _departments = [
  (
    id: 2,
    name: 'Phòng Kỹ Thuật & Hỗ Trợ',
    desc: 'Hướng dẫn & xử lý sự cố phần mềm, ký số điện tử',
    icon: Icons.build_outlined,
  ),
  (
    id: 5,
    name: 'Phòng Hành Chính - Pháp Chế',
    desc: 'Chính sách dịch vụ, tài khoản, hồ sơ pháp lý hợp đồng',
    icon: Icons.help_outline,
  ),
];

class CreateTicketPage extends StatefulWidget {
  const CreateTicketPage({super.key});
  @override
  State<CreateTicketPage> createState() => _CreateTicketPageState();
}

class _CreateTicketPageState extends State<CreateTicketPage> {
  final _subject = TextEditingController(),
      _description = TextEditingController();
  List<({int id, String name})>? _services;
  int? _serviceId;
  int _department = _departments.first.id;
  final _images = <({String name, String dataUrl})>[];
  bool _busy = false, _reading = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _loadServices();
  }

  Future<void> _loadServices() async {
    try {
      final rows = await CustomerScanApi.instance.supportServices();
      final list = [
        for (final s in rows)
          if (readInt(s['serviceId']) case final id?)
            (id: id, name: '${s['serviceName'] ?? 'Dịch vụ'}'),
      ];
      if (mounted) {
        setState(() {
          _services = list;
          _serviceId ??= list.isEmpty ? null : list.first.id;
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _services = const [];
          _error = _message(e);
        });
      }
    }
  }

  @override
  void dispose() {
    _subject.dispose();
    _description.dispose();
    super.dispose();
  }

  Future<void> _addImages() async {
    if (_images.length >= 3) {
      AppToast.error(context, 'Chỉ được đính kèm tối đa 3 hình ảnh minh họa.');
      return;
    }
    final picked = await FilePicker.pickFiles(type: FileType.image);
    if (picked.isEmpty || !mounted) return;
    setState(() => _reading = true);
    try {
      for (final f in picked) {
        if (_images.length >= 3) {
          if (mounted) {
            AppToast.error(
              context,
              'Chỉ được đính kèm tối đa 3 hình ảnh minh họa.',
            );
          }
          break;
        }
        final dataUrl = await compute(_toDataUrl, await f.readAsBytes());
        _images.add((name: f.name, dataUrl: dataUrl));
      }
    } catch (_) {
      if (mounted) AppToast.error(context, 'Không đọc được ảnh đã chọn.');
    } finally {
      if (mounted) setState(() => _reading = false);
    }
  }

  Future<void> _send() async {
    final service = _services?.where((s) => s.id == _serviceId).firstOrNull;
    final error = service == null
        ? 'Vui lòng chọn dịch vụ cần hỗ trợ.'
        : _subject.text.trim().isEmpty
        ? 'Vui lòng nhập tiêu đề yêu cầu hỗ trợ.'
        : _description.text.trim().isEmpty
        ? 'Vui lòng nhập nội dung câu hỏi / mô tả chi tiết.'
        : null;
    if (error != null) {
      setState(() => _error = error);
      return;
    }
    final dept = _departments.firstWhere((d) => d.id == _department);
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final created = TicketModel.fromJson(
        await CustomerScanApi.instance.createTicket(
          subject: _subject.text.trim(),
          description: _description.text.trim(),
          serviceId: service!.id,
          serviceName: service.name,
          departmentId: dept.id,
          department: dept.name,
          attachmentNames: [for (final i in _images) i.name],
          attachmentUrls: [for (final i in _images) i.dataUrl],
        ),
      );
      if (!mounted) return;
      AppToast.success(
        context,
        'Đã gửi yêu cầu hỗ trợ ${created.code} thành công.',
      );
      // Straight to the new request, as the portal does; the list reloads when it comes back.
      Navigator.pushReplacement(
        context,
        MaterialPageRoute(
          builder: (_) => TicketDetailPage(ticketId: created.id),
        ),
        result: true,
      );
    } catch (e) {
      if (mounted) setState(() => _error = _message(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final services = _services;
    return Scaffold(
      appBar: AppBar(title: const Text('Gửi yêu cầu hỗ trợ')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          _SectionTitle('Dịch vụ cần hỗ trợ'),
          if (services == null)
            const LinearProgressIndicator()
          else if (services.isEmpty)
            Text(
              'Chưa có dịch vụ nào để chọn.',
              style: TextStyle(color: scheme.error),
            )
          else
            DropdownButtonFormField<int>(
              initialValue: _serviceId,
              isExpanded: true,
              decoration: const InputDecoration(
                border: OutlineInputBorder(),
                prefixIcon: Icon(Icons.widgets_outlined),
              ),
              items: [
                for (final s in services)
                  DropdownMenuItem(
                    value: s.id,
                    child: Text(s.name, overflow: TextOverflow.ellipsis),
                  ),
              ],
              onChanged: (v) => setState(() => _serviceId = v),
            ),
          const SizedBox(height: 18),
          _SectionTitle('Gửi đến phòng ban'),
          for (final d in _departments)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: _ChoiceTile(
                selected: _department == d.id,
                icon: d.icon,
                title: d.name,
                subtitle: d.desc,
                onTap: () => setState(() => _department = d.id),
              ),
            ),
          const SizedBox(height: 10),
          _SectionTitle('Nội dung'),
          TextField(
            controller: _subject,
            maxLength: 200,
            textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(
              labelText: 'Tiêu đề',
              border: OutlineInputBorder(),
            ),
          ),
          const SizedBox(height: 6),
          TextField(
            controller: _description,
            minLines: 5,
            maxLines: 10,
            maxLength: maxNoteLength,
            textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(
              labelText: 'Câu hỏi / mô tả chi tiết',
              alignLabelWithHint: true,
              border: OutlineInputBorder(),
            ),
          ),
          const SizedBox(height: 6),
          Row(
            children: [
              const Expanded(
                child: _SectionTitle('Hình ảnh minh họa (tối đa 3)'),
              ),
              Text(
                '${_images.length}/3',
                style: TextStyle(color: scheme.onSurfaceVariant),
              ),
            ],
          ),
          Wrap(
            spacing: 10,
            runSpacing: 10,
            children: [
              for (var i = 0; i < _images.length; i++)
                _Thumb(
                  image: _imageOf(_images[i].dataUrl),
                  size: 96,
                  onTap: () => _showImage(context, [
                    for (final x in _images) x.dataUrl,
                  ], i),
                  onRemove: () => setState(() => _images.removeAt(i)),
                ),
              if (_images.length < 3)
                InkWell(
                  onTap: _reading ? null : _addImages,
                  borderRadius: BorderRadius.circular(12),
                  child: Container(
                    width: 96,
                    height: 96,
                    decoration: BoxDecoration(
                      borderRadius: BorderRadius.circular(12),
                      border: Border.all(color: scheme.outlineVariant),
                    ),
                    child: _reading
                        ? const Center(
                            child: SizedBox(
                              width: 22,
                              height: 22,
                              child: CircularProgressIndicator(strokeWidth: 2),
                            ),
                          )
                        : Column(
                            mainAxisAlignment: MainAxisAlignment.center,
                            children: [
                              Icon(
                                Icons.add_photo_alternate_outlined,
                                color: scheme.primary,
                              ),
                              const SizedBox(height: 4),
                              Text(
                                'Thêm ảnh',
                                style: TextStyle(
                                  fontSize: 12,
                                  color: scheme.primary,
                                ),
                              ),
                            ],
                          ),
                  ),
                ),
            ],
          ),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.only(top: 14),
              child: Text(_error!, style: TextStyle(color: scheme.error)),
            ),
        ],
      ),
      bottomNavigationBar: SafeArea(
        minimum: const EdgeInsets.all(16),
        child: FilledButton.icon(
          onPressed: _busy || _reading ? null : _send,
          style: FilledButton.styleFrom(
            minimumSize: const Size.fromHeight(52),
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(14),
            ),
          ),
          icon: _busy
              ? const SizedBox(
                  width: 18,
                  height: 18,
                  child: CircularProgressIndicator(
                    strokeWidth: 2,
                    color: Colors.white,
                  ),
                )
              : const Icon(Icons.send),
          label: Text(_busy ? 'Đang gửi…' : 'Gửi yêu cầu'),
        ),
      ),
    );
  }
}

// ───────────────────────────── Detail ─────────────────────────────

class TicketDetailPage extends StatefulWidget {
  final int ticketId;
  const TicketDetailPage({super.key, required this.ticketId});
  @override
  State<TicketDetailPage> createState() => _TicketDetailPageState();
}

class _TicketDetailPageState extends State<TicketDetailPage> {
  TicketModel? _ticket;
  String? _error;
  bool _busy = false;
  Timer? _poll;

  @override
  void initState() {
    super.initState();
    _load();
    _poll = Timer.periodic(const Duration(seconds: 5), (_) {
      if (!_busy) _load(silent: true);
    });
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }

  Future<void> _load({bool silent = false}) async {
    try {
      final json = _isCustomer
          ? await CustomerScanApi.instance.ticket(widget.ticketId)
          : await StaffTicketApi.ticket(widget.ticketId);
      if (mounted) {
        setState(() {
          _ticket = TicketModel.fromJson(json);
          _error = null;
        });
      }
    } catch (e) {
      if (!silent && mounted) setState(() => _error = _message(e));
    }
  }

  /// Runs an action; the ticket it returns replaces the one shown.
  Future<void> _run(
    Future<Map<String, dynamic>> Function() action,
    String done,
  ) async {
    setState(() => _busy = true);
    try {
      final json = await action();
      if (!mounted) return;
      setState(() => _ticket = TicketModel.fromJson(json));
      AppToast.success(context, done);
    } catch (e) {
      if (mounted) AppToast.error(context, _message(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reopen(TicketModel t) async {
    final reason = await _askText(
      context,
      title: 'Mở lại yêu cầu',
      hint: 'Vấn đề còn tồn tại thế nào?',
      action: 'Mở lại',
    );
    if (reason != null) {
      await _run(
        () => CustomerScanApi.instance.reopenTicket(t.id, reason),
        'Đã mở lại yêu cầu.',
      );
    }
  }

  Future<void> _assign(TicketModel t) async {
    final result =
        await showModalBottomSheet<
          ({List<int> ids, String priority, String note})
        >(
          context: context,
          isScrollControlled: true,
          useSafeArea: true,
          showDragHandle: true,
          builder: (_) => _AssignSheet(ticket: t),
        );
    if (result == null) return;
    await _run(
      () => StaffTicketApi.assign(
        t.id,
        staffIds: result.ids,
        priority: result.priority,
        note: result.note,
      ),
      'Đã phân công xử lý.',
    );
  }

  /// The customer chose the wrong department: pass the ticket on. This department cannot open it afterwards.
  Future<void> _transfer(TicketModel t) async {
    final result =
        await showModalBottomSheet<({TransferTarget target, String reason})>(
          context: context,
          isScrollControlled: true,
          useSafeArea: true,
          showDragHandle: true,
          builder: (_) => _TransferSheet(ticket: t),
        );
    if (result == null || !mounted) return;
    setState(() => _busy = true);
    try {
      await StaffTicketApi.transfer(
        t.id,
        departmentId: result.target.departmentId,
        reason: result.reason,
      );
      if (!mounted) return;
      AppToast.success(
        context,
        'Đã chuyển sang ${result.target.name}. Trưởng phòng ${result.target.headName} và khách hàng đã được thông báo.',
      );
      Navigator.pop(context);
    } catch (e) {
      if (mounted) {
        AppToast.error(context, _message(e));
        setState(() => _busy = false);
      }
    }
  }

  Future<void> _report(TicketModel t) async {
    final result = await showModalBottomSheet<({bool resolved, String text})>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      showDragHandle: true,
      builder: (_) => const _ReportSheet(),
    );
    if (result == null) return;
    await _run(
      () =>
          StaffTicketApi.complete(t.id, result.text, resolved: result.resolved),
      result.resolved
          ? 'Đã gửi báo cáo kết quả xử lý lên Trưởng phòng.'
          : 'Đã gửi báo cáo đề xuất chuyển người xử lý lên Trưởng phòng.',
    );
  }

  Future<void> _resolve(TicketModel t) async {
    // The latest report of the employee in charge is the starting point of the answer, as on the web.
    final lastReport =
        t.messages
            .where((m) => m.type == 'STAFF_COMPLETION')
            .lastOrNull
            ?.content ??
        '';
    final text = await _askText(
      context,
      title: 'Gửi kết quả cho khách hàng',
      hint: 'Nội dung kết quả xử lý gửi cho khách hàng',
      action: 'Gửi & đóng yêu cầu',
      initial: lastReport,
    );
    if (text != null) {
      await _run(
        () => StaffTicketApi.resolve(t.id, text),
        'Đã gửi kết quả xử lý cho khách hàng và đóng yêu cầu.',
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final t = _ticket;
    final actions = <Widget>[];
    if (t != null) {
      if (_isCustomer) {
        if (t.isResolved) {
          actions.add(
            OutlinedButton.icon(
              onPressed: _busy ? null : () => _reopen(t),
              icon: const Icon(Icons.replay),
              label: const Text('Chưa ổn, mở lại yêu cầu'),
            ),
          );
        }
      } else if (!t.isResolved && t.viewerIsHead) {
        actions.add(
          OutlinedButton.icon(
            onPressed: _busy ? null : () => _assign(t),
            icon: const Icon(Icons.group_add_outlined),
            label: const Text('Phân công'),
          ),
        );
        actions.add(
          FilledButton.icon(
            onPressed: _busy ? null : () => _resolve(t),
            icon: const Icon(Icons.task_alt),
            label: const Text('Gửi kết quả'),
          ),
        );
      } else if (!t.isResolved && t.viewerIsAssignee) {
        actions.add(
          FilledButton.icon(
            onPressed: _busy ? null : () => _report(t),
            icon: const Icon(Icons.outgoing_mail),
            label: const Text('Báo cáo Trưởng phòng'),
          ),
        );
      }
    }
    final conversation =
        t?.messages.where((m) => !m.isInternal).toList() ??
        const <TicketMessage>[];
    final internal =
        t?.messages.where((m) => m.isInternal).toList() ??
        const <TicketMessage>[];
    return Scaffold(
      appBar: AppBar(title: Text(t?.code ?? 'Yêu cầu hỗ trợ')),
      body: RefreshIndicator(
        onRefresh: _load,
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.all(16),
          children: [
            if (_error != null && t == null)
              EmptyState(icon: Icons.error_outline, title: _error!),
            if (_error == null && t == null)
              const Padding(
                padding: EdgeInsets.all(40),
                child: Center(child: CircularProgressIndicator()),
              ),
            if (t != null) ...[
              // Header: status, priority, service, subject.
              Wrap(
                spacing: 8,
                runSpacing: 8,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  StatusPill(_stageLabel(t.stage).$1, _stageLabel(t.stage).$2),
                  if (!_isCustomer)
                    StatusPill(
                      _priorityLabel(t.priority).$1,
                      _priorityLabel(t.priority).$2,
                    ),
                  StatusPill(
                    'Dịch vụ: ${t.serviceName ?? 'Dịch vụ chung'}',
                    scheme.onSurfaceVariant,
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Text(
                t.subject,
                style: const TextStyle(
                  fontSize: 19,
                  fontWeight: FontWeight.w700,
                ),
              ),
              const SizedBox(height: 14),
              if (_isCustomer && t.messages.any((m) => m.type == 'TRANSFER'))
                _Panel(
                  title: 'Yêu cầu đã được chuyển phòng ban',
                  icon: Icons.swap_horiz,
                  children: [
                    Text(
                      t.messages.lastWhere((m) => m.type == 'TRANSFER').content,
                    ),
                    const SizedBox(height: 8),
                    Text(
                      'Bạn không cần gửi lại. Lần sau với nội dung tương tự, hãy chọn ${t.department ?? 'phòng ban này'}.',
                      style: const TextStyle(fontWeight: FontWeight.w600),
                    ),
                  ],
                ),
              if (t.resolution != null) ...[
                Container(
                  padding: const EdgeInsets.all(14),
                  decoration: BoxDecoration(
                    color: _green.withValues(alpha: .08),
                    borderRadius: BorderRadius.circular(14),
                    border: Border.all(color: _green.withValues(alpha: .3)),
                  ),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Icon(Icons.check_circle, color: _green),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'Phản hồi kết quả chính thức từ Trưởng phòng${t.department == null ? '' : ' ${t.department}'}:',
                              style: const TextStyle(
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(t.resolution!),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 14),
              ],
              _Panel(
                title: _isCustomer
                    ? 'Nội dung yêu cầu'
                    : 'Yêu cầu của khách hàng',
                icon: Icons.description_outlined,
                children: [
                  Text(t.description),
                  if (t.attachmentUrls.isNotEmpty) ...[
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 10,
                      runSpacing: 10,
                      children: [
                        for (var i = 0; i < t.attachmentUrls.length; i++)
                          _Thumb(
                            image: _imageOf(t.attachmentUrls[i]),
                            size: 88,
                            onTap: () =>
                                _showImage(context, t.attachmentUrls, i),
                          ),
                      ],
                    ),
                  ],
                ],
              ),
              _Panel(
                title: 'Thông tin',
                icon: Icons.info_outline,
                children: [
                  if (!_isCustomer)
                    _InfoRow('Khách hàng', t.tenantName ?? t.createdByName),
                  _InfoRow('Dịch vụ', t.serviceName ?? 'Dịch vụ chung'),
                  _InfoRow('Phòng ban', t.department),
                  _InfoRow('Trưởng phòng', t.departmentHeadName),
                  if (!_isCustomer)
                    _InfoRow('Người phụ trách', t.assignedEmployeeName),
                  _InfoRow('Ngày gửi', _date(t.createdAt)),
                  if (t.resolvedAt != null)
                    _InfoRow('Ngày hoàn thành', _date(t.resolvedAt!)),
                ],
              ),
              if (!_isCustomer && !t.isResolved && t.viewerIsHead)
                _Panel(
                  title: 'Khách hàng gửi nhầm phòng ban?',
                  icon: Icons.swap_horiz,
                  children: [
                    const Text(
                      'Chuyển yêu cầu sang phòng phụ trách. Trưởng phòng mới và khách hàng đều nhận thông báo.',
                    ),
                    const SizedBox(height: 10),
                    OutlinedButton.icon(
                      onPressed: _busy ? null : () => _transfer(t),
                      icon: const Icon(Icons.swap_horiz),
                      label: const Text('Chuyển phòng ban'),
                    ),
                  ],
                ),
              if (!_isCustomer && internal.isNotEmpty)
                _Panel(
                  title: 'Lịch sử xử lý nội bộ',
                  icon: Icons.history,
                  children: [
                    for (final m in internal) _MessageTile(message: m),
                  ],
                ),
              if (conversation.isNotEmpty)
                _Panel(
                  title: 'Trao đổi',
                  icon: Icons.forum_outlined,
                  children: [
                    for (final m in conversation) _MessageTile(message: m),
                  ],
                ),
              if (!_isCustomer &&
                  !t.isResolved &&
                  !t.viewerIsHead &&
                  !t.viewerIsAssignee)
                Padding(
                  padding: const EdgeInsets.only(top: 4),
                  child: Text(
                    'Bạn không còn phụ trách yêu cầu này. Trưởng phòng đã chuyển cho người khác xử lý.',
                    style: TextStyle(color: scheme.onSurfaceVariant),
                  ),
                ),
            ],
          ],
        ),
      ),
      bottomNavigationBar: actions.isEmpty
          ? null
          : SafeArea(
              minimum: const EdgeInsets.all(16),
              child: Row(
                children: [
                  for (var i = 0; i < actions.length; i++) ...[
                    if (i > 0) const SizedBox(width: 10),
                    Expanded(child: SizedBox(height: 52, child: actions[i])),
                  ],
                ],
              ),
            ),
    );
  }
}

/// The head picks who handles the ticket (several allowed, with their workload), its priority and a note.
class _AssignSheet extends StatefulWidget {
  final TicketModel ticket;
  const _AssignSheet({required this.ticket});
  @override
  State<_AssignSheet> createState() => _AssignSheetState();
}

class _AssignSheetState extends State<_AssignSheet> {
  List<DepartmentStaff>? _staff;
  String? _error;
  late final Set<int> _selected = widget.ticket.assignments
      .where((a) => a.isActiveAssignee)
      .map((a) => a.employeeId)
      .toSet();
  late String _priority = _priorities.firstWhere(
    (p) => p.toLowerCase() == widget.ticket.priority.toLowerCase(),
    orElse: () => 'Medium',
  );
  final _note = TextEditingController();

  @override
  void initState() {
    super.initState();
    StaffTicketApi.staff(widget.ticket.id)
        .then((rows) {
          if (mounted) {
            setState(
              () => _staff = rows.map(DepartmentStaff.fromJson).toList(),
            );
          }
        })
        .catchError((Object e) {
          if (mounted) {
            setState(() {
              _staff = const [];
              _error = _message(e);
            });
          }
        });
  }

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  /// Somebody handling it now is taken off: the head says why.
  bool get _transfer => widget.ticket.assignments.any(
    (a) => a.isActiveAssignee && !_selected.contains(a.employeeId),
  );

  void _submit() {
    if (_selected.isEmpty) {
      setState(
        () => _error = 'Vui lòng chọn ít nhất 1 nhân sự phụ trách xử lý.',
      );
      return;
    }
    if (_transfer && _note.text.trim().isEmpty) {
      setState(() => _error = 'Nhập lý do chuyển người xử lý.');
      return;
    }
    final order = (_staff ?? const [])
        .map((s) => s.id)
        .where(_selected.contains)
        .toList();
    Navigator.pop(context, (
      ids: order.isEmpty ? _selected.toList() : order,
      priority: _priority,
      note: _note.text.trim(),
    ));
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final staff = _staff;
    return Padding(
      padding: EdgeInsets.only(
        bottom: MediaQuery.of(context).viewInsets.bottom,
      ),
      child: ListView(
        shrinkWrap: true,
        padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
        children: [
          const Text(
            'Phân công xử lý',
            style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 4),
          Text(
            'Chọn nhân sự trong phòng; chọn chính bạn để trực tiếp tiếp nhận.',
            style: TextStyle(color: scheme.onSurfaceVariant),
          ),
          const SizedBox(height: 12),
          if (staff == null)
            const Padding(
              padding: EdgeInsets.all(24),
              child: Center(child: CircularProgressIndicator()),
            ),
          if (staff != null && staff.isEmpty && _error == null)
            const Text('Phòng chưa có nhân sự nào.'),
          for (final s in staff ?? const <DepartmentStaff>[])
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              value: _selected.contains(s.id),
              onChanged: (v) => setState(
                () => v == true ? _selected.add(s.id) : _selected.remove(s.id),
              ),
              title: Row(
                children: [
                  Flexible(
                    child: Text(s.name, overflow: TextOverflow.ellipsis),
                  ),
                  if (s.isManager) ...[
                    const SizedBox(width: 6),
                    StatusPill('Trưởng phòng', _grey),
                  ],
                ],
              ),
              subtitle: Text(
                [
                  if (s.code != null) s.code!,
                  s.activeTickets == 0
                      ? 'Đang rảnh'
                      : '${s.activeTickets} yêu cầu đang xử lý',
                ].join(' · '),
              ),
            ),
          const SizedBox(height: 12),
          const _SectionTitle('Độ ưu tiên'),
          SegmentedButton<String>(
            segments: [
              for (final p in _priorities.reversed)
                ButtonSegment(
                  value: p,
                  label: Text(
                    _priorityLabel(p).$1,
                    style: const TextStyle(fontSize: 12),
                  ),
                ),
            ],
            selected: {_priority},
            showSelectedIcon: false,
            onSelectionChanged: (v) => setState(() => _priority = v.first),
          ),
          const SizedBox(height: 14),
          TextField(
            controller: _note,
            minLines: 2,
            maxLines: 4,
            maxLength: maxNoteLength,
            decoration: InputDecoration(
              labelText: _transfer
                  ? 'Lý do chuyển người xử lý (bắt buộc)'
                  : 'Ghi chú cho người xử lý',
              border: const OutlineInputBorder(),
            ),
          ),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.only(top: 10),
              child: Text(_error!, style: TextStyle(color: scheme.error)),
            ),
          const SizedBox(height: 16),
          FilledButton.icon(
            onPressed: staff == null ? null : _submit,
            icon: const Icon(Icons.send),
            style: FilledButton.styleFrom(
              minimumSize: const Size.fromHeight(50),
            ),
            label: const Text('Phân công'),
          ),
        ],
      ),
    );
  }
}

/// The head picks the department in charge and writes why; the customer reads the reason too.
class _TransferSheet extends StatefulWidget {
  final TicketModel ticket;
  const _TransferSheet({required this.ticket});
  @override
  State<_TransferSheet> createState() => _TransferSheetState();
}

class _TransferSheetState extends State<_TransferSheet> {
  List<TransferTarget>? _targets;
  TransferTarget? _target;
  String? _error;
  final _reason = TextEditingController();

  @override
  void initState() {
    super.initState();
    StaffTicketApi.transferTargets(widget.ticket.id)
        .then((rows) {
          if (!mounted) return;
          final targets = rows.map(TransferTarget.fromJson).toList();
          final ready = targets.where((t) => t.headName != null).toList();
          setState(() {
            _targets = targets;
            _target = ready.length == 1 ? ready.first : null;
          });
        })
        .catchError((Object e) {
          if (mounted) {
            setState(() {
              _targets = const [];
              _error = _message(e);
            });
          }
        });
  }

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  void _submit() {
    final target = _target;
    if (target == null) {
      setState(() => _error = 'Chọn phòng ban sẽ tiếp nhận yêu cầu.');
      return;
    }
    if (_reason.text.trim().length < 5) {
      setState(() => _error = 'Nhập lý do chuyển phòng ban (ít nhất 5 ký tự).');
      return;
    }
    Navigator.pop(context, (target: target, reason: _reason.text.trim()));
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final targets = _targets;
    return Padding(
      padding: EdgeInsets.only(
        bottom: MediaQuery.of(context).viewInsets.bottom,
      ),
      child: ListView(
        shrinkWrap: true,
        padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
        children: [
          const Text(
            'Chuyển phòng ban',
            style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 4),
          Text(
            'Yêu cầu đang ở ${widget.ticket.department ?? 'phòng bạn'}. Sau khi chuyển, phòng bạn không còn xem được yêu cầu này.',
            style: TextStyle(color: scheme.onSurfaceVariant),
          ),
          const SizedBox(height: 12),
          if (targets == null)
            const Padding(
              padding: EdgeInsets.all(24),
              child: Center(child: CircularProgressIndicator()),
            ),
          for (final t in targets ?? const <TransferTarget>[])
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: _ChoiceTile(
                selected: _target == t,
                icon: Icons.apartment,
                title: t.name,
                subtitle: t.headName == null
                    ? 'Chưa có Trưởng phòng để tiếp nhận'
                    : 'Trưởng phòng: ${t.headName}',
                onTap: () {
                  if (t.headName != null) setState(() => _target = t);
                },
              ),
            ),
          const SizedBox(height: 8),
          TextField(
            controller: _reason,
            minLines: 2,
            maxLines: 4,
            maxLength: maxNoteLength,
            textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(
              labelText: 'Lý do chuyển (khách hàng sẽ đọc được)',
              alignLabelWithHint: true,
              border: OutlineInputBorder(),
            ),
          ),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.only(top: 10),
              child: Text(_error!, style: TextStyle(color: scheme.error)),
            ),
          const SizedBox(height: 16),
          FilledButton.icon(
            onPressed: targets == null ? null : _submit,
            icon: const Icon(Icons.swap_horiz),
            style: FilledButton.styleFrom(
              minimumSize: const Size.fromHeight(50),
            ),
            label: const Text('Chuyển yêu cầu'),
          ),
        ],
      ),
    );
  }
}

/// The employee in charge tells the head the outcome: handled, or not (so it can go to somebody else).
class _ReportSheet extends StatefulWidget {
  const _ReportSheet();
  @override
  State<_ReportSheet> createState() => _ReportSheetState();
}

class _ReportSheetState extends State<_ReportSheet> {
  bool _resolved = true;
  final _text = TextEditingController();
  String? _error;

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Padding(
    padding: EdgeInsets.only(bottom: MediaQuery.of(context).viewInsets.bottom),
    child: ListView(
      shrinkWrap: true,
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
      children: [
        const Text(
          'Báo cáo Trưởng phòng',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700),
        ),
        const SizedBox(height: 12),
        _ChoiceTile(
          selected: _resolved,
          icon: Icons.check_circle_outline,
          title: 'Đã xử lý xong',
          subtitle: 'Gửi kết quả để Trưởng phòng duyệt và báo khách hàng',
          onTap: () => setState(() => _resolved = true),
        ),
        const SizedBox(height: 8),
        _ChoiceTile(
          selected: !_resolved,
          icon: Icons.report_problem_outlined,
          title: 'Chưa xử lý được',
          subtitle: 'Đề xuất Trưởng phòng chuyển người xử lý khác',
          onTap: () => setState(() => _resolved = false),
        ),
        const SizedBox(height: 14),
        TextField(
          controller: _text,
          minLines: 4,
          maxLines: 8,
          maxLength: maxNoteLength,
          textCapitalization: TextCapitalization.sentences,
          decoration: InputDecoration(
            labelText: _resolved ? 'Kết quả xử lý' : 'Lý do chưa xử lý được',
            alignLabelWithHint: true,
            border: const OutlineInputBorder(),
          ),
        ),
        if (_error != null)
          Padding(
            padding: const EdgeInsets.only(top: 10),
            child: Text(
              _error!,
              style: TextStyle(color: Theme.of(context).colorScheme.error),
            ),
          ),
        const SizedBox(height: 16),
        FilledButton.icon(
          style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(50)),
          icon: const Icon(Icons.send),
          label: const Text('Gửi báo cáo'),
          onPressed: () {
            if (_text.text.trim().isEmpty) {
              setState(
                () => _error = _resolved
                    ? 'Vui lòng nhập nội dung kết quả xử lý trước khi gửi.'
                    : 'Vui lòng nhập lý do chưa xử lý được để Trưởng phòng nắm thông tin chuyển giao.',
              );
              return;
            }
            Navigator.pop(context, (
              resolved: _resolved,
              text: _text.text.trim(),
            ));
          },
        ),
      ],
    ),
  );
}

// ───────────────────────────── Pieces ─────────────────────────────

Future<String?> _askText(
  BuildContext context, {
  required String title,
  required String hint,
  required String action,
  String initial = '',
}) {
  final controller = TextEditingController(text: initial);
  return showDialog<String>(
    context: context,
    builder: (dialog) => AlertDialog(
      title: Text(title),
      content: TextField(
        controller: controller,
        autofocus: true,
        minLines: 3,
        maxLines: 8,
        maxLength: maxNoteLength,
        textCapitalization: TextCapitalization.sentences,
        decoration: InputDecoration(
          hintText: hint,
          border: const OutlineInputBorder(),
        ),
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
          child: Text(action),
        ),
      ],
    ),
  );
}

void _showImage(BuildContext context, List<String> urls, int start) {
  Navigator.push(
    context,
    MaterialPageRoute(
      fullscreenDialog: true,
      builder: (_) => Scaffold(
        backgroundColor: Colors.black,
        appBar: AppBar(
          backgroundColor: Colors.black,
          foregroundColor: Colors.white,
        ),
        body: PageView(
          controller: PageController(initialPage: start),
          children: [
            for (final u in urls)
              InteractiveViewer(
                maxScale: 5,
                child: Center(
                  child: _imageOf(u) == null
                      ? const Icon(
                          Icons.broken_image_outlined,
                          color: Colors.white54,
                          size: 48,
                        )
                      : Image(
                          image: _imageOf(u)!,
                          errorBuilder: (_, _, _) => const Icon(
                            Icons.broken_image_outlined,
                            color: Colors.white54,
                            size: 48,
                          ),
                        ),
                ),
              ),
          ],
        ),
      ),
    ),
  );
}

class _SectionTitle extends StatelessWidget {
  final String text;
  const _SectionTitle(this.text);
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 8),
    child: Text(text, style: const TextStyle(fontWeight: FontWeight.w700)),
  );
}

class _ChoiceTile extends StatelessWidget {
  final bool selected;
  final IconData icon;
  final String title, subtitle;
  final VoidCallback onTap;
  const _ChoiceTile({
    required this.selected,
    required this.icon,
    required this.title,
    required this.subtitle,
    required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(14),
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 150),
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(14),
          color: selected ? scheme.primary.withValues(alpha: .07) : null,
          border: Border.all(
            color: selected ? scheme.primary : scheme.outlineVariant,
            width: selected ? 1.6 : 1,
          ),
        ),
        child: Row(
          children: [
            Icon(
              icon,
              color: selected ? scheme.primary : scheme.onSurfaceVariant,
            ),
            const SizedBox(width: 12),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                  const SizedBox(height: 2),
                  Text(
                    subtitle,
                    style: TextStyle(
                      fontSize: 12,
                      color: scheme.onSurfaceVariant,
                    ),
                  ),
                ],
              ),
            ),
            Icon(
              selected ? Icons.radio_button_checked : Icons.radio_button_off,
              color: selected ? scheme.primary : scheme.outline,
            ),
          ],
        ),
      ),
    );
  }
}

class _Thumb extends StatelessWidget {
  final ImageProvider? image;
  final double size;
  final VoidCallback onTap;
  final VoidCallback? onRemove;
  const _Thumb({
    required this.image,
    required this.size,
    required this.onTap,
    this.onRemove,
  });

  @override
  Widget build(BuildContext context) => Stack(
    clipBehavior: Clip.none,
    children: [
      InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(12),
        child: ClipRRect(
          borderRadius: BorderRadius.circular(12),
          child: Container(
            width: size,
            height: size,
            color: Theme.of(context).colorScheme.surfaceContainerHighest,
            child: image == null
                ? const Icon(Icons.broken_image_outlined)
                : Image(
                    image: image!,
                    fit: BoxFit.cover,
                    errorBuilder: (_, _, _) =>
                        const Icon(Icons.broken_image_outlined),
                  ),
          ),
        ),
      ),
      if (onRemove != null)
        Positioned(
          top: -8,
          right: -8,
          child: Material(
            color: Colors.black87,
            shape: const CircleBorder(),
            child: InkWell(
              customBorder: const CircleBorder(),
              onTap: onRemove,
              child: const Padding(
                padding: EdgeInsets.all(4),
                child: Icon(Icons.close, size: 16, color: Colors.white),
              ),
            ),
          ),
        ),
    ],
  );
}

class _Panel extends StatelessWidget {
  final String title;
  final IconData icon;
  final List<Widget> children;
  const _Panel({
    required this.title,
    required this.icon,
    required this.children,
  });

  @override
  Widget build(BuildContext context) => Card(
    margin: const EdgeInsets.only(bottom: 14),
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(
                icon,
                size: 20,
                color: Theme.of(context).colorScheme.primary,
              ),
              const SizedBox(width: 8),
              Text(
                title,
                style: const TextStyle(
                  fontWeight: FontWeight.w700,
                  fontSize: 15,
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          ...children,
        ],
      ),
    ),
  );
}

class _InfoRow extends StatelessWidget {
  final String label;
  final String? value;
  const _InfoRow(this.label, this.value);

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 8),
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
            value ?? '—',
            style: const TextStyle(fontWeight: FontWeight.w500),
          ),
        ),
      ],
    ),
  );
}

class _MessageTile extends StatelessWidget {
  final TicketMessage message;
  const _MessageTile({required this.message});

  static (String, Color)? _kind(String type) => switch (type) {
    'ASSIGNMENT' => ('Phân công', _blue),
    'STAFF_COMPLETION' => ('Báo cáo hoàn thành', _green),
    'STAFF_REPORT' => ('Đề xuất chuyển người xử lý', _amber),
    'TRANSFER' => ('Chuyển phòng ban', _amber),
    'INTERNAL_NOTE' => ('Ghi chú nội bộ', _grey),
    _ => null,
  };

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final m = message;
    final kind = _kind(m.type);
    return Container(
      margin: const EdgeInsets.only(bottom: 10),
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: scheme.surfaceContainerHighest.withValues(alpha: .6),
        borderRadius: BorderRadius.circular(12),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  m.senderName.isEmpty
                      ? (m.isFromEmployee ? 'Nhân viên' : 'Khách hàng')
                      : m.senderName,
                  style: const TextStyle(
                    fontWeight: FontWeight.w600,
                    fontSize: 13,
                  ),
                ),
              ),
              if (kind != null) StatusPill(kind.$1, kind.$2),
            ],
          ),
          const SizedBox(height: 6),
          Text(m.content),
          if (m.attachmentUrls.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (var i = 0; i < m.attachmentUrls.length; i++)
                    _Thumb(
                      image: _imageOf(m.attachmentUrls[i]),
                      size: 64,
                      onTap: () => _showImage(context, m.attachmentUrls, i),
                    ),
                ],
              ),
            ),
          const SizedBox(height: 4),
          Text(
            _date(m.createdAt),
            style: TextStyle(fontSize: 11, color: scheme.onSurfaceVariant),
          ),
        ],
      ),
    );
  }
}
