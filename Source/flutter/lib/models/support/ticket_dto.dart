/// Support tickets as the customer portal and SystemAdmin read them.
/// The server writes some ids (long) as strings, so every number is read leniently.
int? readInt(Object? v) => v is num ? v.toInt() : int.tryParse('${v ?? ''}');
String? _str(Object? v) => v == null || '$v'.isEmpty ? null : '$v';
DateTime? _date(Object? v) => v == null ? null : DateTime.tryParse('$v');
List<String> _strings(Object? v) => (v is List ? v : const [])
    .map((e) => '$e')
    .where((e) => e.isNotEmpty)
    .toList();

/// The four stages a ticket goes through (TicketStatus on the web).
enum TicketStage {
  open('Open'),
  inProgress('In_Progress'),
  pendingHeadApproval('PendingHeadApproval'),
  resolved('Resolved');

  final String value;
  const TicketStage(this.value);

  static TicketStage of(String? status) =>
      switch ((status ?? '').toLowerCase().replaceAll('_', '')) {
        'inprogress' => inProgress,
        'pendingheadapproval' => pendingHeadApproval,
        'resolved' || 'closed' => resolved,
        _ => open,
      };
}

class TicketMessage {
  final int id;
  final String senderName;
  final bool isFromEmployee;
  final String content;
  final String type;
  final List<String> attachmentUrls;
  final DateTime createdAt;

  TicketMessage.fromJson(Map<String, dynamic> j)
    : id = readInt(j['ticketMessageId']) ?? 0,
      senderName = _str(j['senderName']) ?? '',
      isFromEmployee = j['isFromEmployee'] == true,
      content = _str(j['ticketMessageContent']) ?? '',
      type = (_str(j['ticketMessageType']) ?? 'TEXT').toUpperCase(),
      // The single link repeats the first of the list.
      attachmentUrls = {
        ..._strings(j['attachmentUrls']),
        ?_str(j['ticketMessageAttachmentUrl']),
      }.toList(),
      createdAt = _date(j['createdAt']) ?? DateTime.now();

  /// Reports, assignments and notes between employees; the customer never sees them.
  bool get isInternal => const {
    'STAFF_REPORT',
    'STAFF_COMPLETION',
    'ASSIGNMENT',
    'INTERNAL_NOTE',
  }.contains(type);
}

class TicketAssignment {
  final int employeeId;
  final String employeeName;
  final String role;
  final DateTime? unassignedAt;

  TicketAssignment.fromJson(Map<String, dynamic> j)
    : employeeId = readInt(j['employeeId']) ?? 0,
      employeeName = _str(j['employeeName']) ?? '',
      role = _str(j['assignmentRole']) ?? '',
      unassignedAt = _date(j['unassignedAt']);

  bool get isActiveAssignee => role == 'ASSIGNEE' && unassignedAt == null;
}

class TicketModel {
  final int id;
  final String code;
  final String subject;
  final String description;
  final String priority;
  final TicketStage stage;
  final String? tenantName;
  final String? createdByName;
  final String? department;
  final String? serviceName;
  final String? resolution;
  final DateTime createdAt;
  final DateTime? resolvedAt;
  final String? departmentHeadName;
  final int? assignedEmployeeId;
  final List<int> assignedEmployeeIds;
  final String? assignedEmployeeName;
  final String viewerRole;
  final int? viewerEmployeeId;
  final List<String> attachmentUrls;
  final List<TicketAssignment> assignments;
  final List<TicketMessage> messages;

  TicketModel.fromJson(Map<String, dynamic> j)
    : id = readInt(j['ticketSupportId']) ?? 0,
      code = _str(j['ticketCode']) ?? '',
      subject = _str(j['ticketSubject']) ?? '',
      description = _str(j['ticketDescription']) ?? '',
      priority = _str(j['ticketPriority']) ?? 'Medium',
      stage = TicketStage.of(_str(j['ticketStatus'])),
      tenantName = _str(j['tenantName']),
      createdByName = _str(j['createdByName']),
      department = _str(j['department']),
      serviceName = _str(j['serviceName']) ?? _str(j['module']),
      resolution = _str(j['ticketResolution']),
      createdAt = _date(j['createdAt']) ?? DateTime.now(),
      resolvedAt = _date(j['ticketResolvedAt']),
      departmentHeadName = _str(j['departmentHeadName']),
      assignedEmployeeId = readInt(j['assignedEmployeeId']),
      assignedEmployeeIds =
          (j['assignedEmployeeIds'] is List
                  ? j['assignedEmployeeIds'] as List
                  : const [])
              .map(readInt)
              .whereType<int>()
              .toList(),
      assignedEmployeeName = _str(j['assignedEmployeeName']),
      viewerRole = _str(j['viewerRole']) ?? '',
      viewerEmployeeId = readInt(j['viewerEmployeeId']),
      attachmentUrls = _strings(j['attachmentUrls'])
          .where(
            (u) =>
                u.startsWith('data:image') ||
                u.startsWith('http') ||
                u.startsWith('/'),
          )
          .toList(),
      assignments =
          (j['assignments'] is List ? j['assignments'] as List : const [])
              .whereType<Map<String, dynamic>>()
              .map(TicketAssignment.fromJson)
              .toList(),
      messages = (j['messages'] is List ? j['messages'] as List : const [])
          .whereType<Map<String, dynamic>>()
          .map(TicketMessage.fromJson)
          .toList();

  bool get isResolved => stage == TicketStage.resolved;
  bool get viewerIsHead => viewerRole.toUpperCase() == 'DEPARTMENT_HEAD';

  /// Whether the viewing employee is one of the people handling it now.
  bool get viewerIsAssignee {
    final me = viewerEmployeeId;
    if (me == null) return false;
    return assignedEmployeeId == me ||
        assignedEmployeeIds.contains(me) ||
        assignments.any((a) => a.isActiveAssignee && a.employeeId == me);
  }
}

/// An employee of the ticket's department, with how many tickets they are handling now.
class DepartmentStaff {
  final int id;
  final String name;
  final String? code;
  final bool isManager;
  final int activeTickets;

  DepartmentStaff.fromJson(Map<String, dynamic> j)
    : id = readInt(j['employeeId']) ?? 0,
      name = _str(j['employeeName']) ?? '',
      code = _str(j['employeeCode']),
      isManager = j['isManager'] == true,
      activeTickets = readInt(j['activeTicketCount']) ?? 0;
}

/// A department a wrongly addressed ticket can go to; without a head it cannot receive tickets.
class TransferTarget {
  final int departmentId;
  final String name;
  final String? headName;

  TransferTarget.fromJson(Map<String, dynamic> j)
    : departmentId = readInt(j['departmentId']) ?? 0,
      name = _str(j['departmentName']) ?? '',
      headName = _str(j['headName']);
}
