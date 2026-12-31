import '../scans/internal_api_client.dart';

/// Support tickets of the signed-in employee's department (/api/internal/tickets, the same as SystemAdmin).
class StaffTicketApi {
  static InternalApiClient get _client => InternalApiClient.instance;

  static Future<List<Map<String, dynamic>>> tickets() async =>
      ((await _client.get('/tickets')) as List)
          .whereType<Map<String, dynamic>>()
          .toList();

  static Future<Map<String, dynamic>> ticket(int id) async =>
      await _client.get('/tickets/$id') as Map<String, dynamic>;

  /// The department's employees the head can hand the ticket to, with their workload.
  static Future<List<Map<String, dynamic>>> staff(int id) async =>
      ((await _client.get('/tickets/$id/staff')) as List)
          .whereType<Map<String, dynamic>>()
          .toList();

  /// The department head hands the ticket to one or more employees (or takes it on).
  static Future<Map<String, dynamic>> assign(
    int id, {
    required List<int> staffIds,
    required String priority,
    String note = '',
  }) async =>
      await _client.postJson('/tickets/$id/assign', {
            'staffEmployeeId': staffIds.first,
            'staffEmployeeIds': staffIds,
            'priority': priority,
            'note': note,
          })
          as Map<String, dynamic>;

  /// The other departments a ticket sent to the wrong one can go to, with the head who would receive it.
  static Future<List<Map<String, dynamic>>> transferTargets(int id) async =>
      ((await _client.get('/tickets/$id/transfer-targets')) as List)
          .whereType<Map<String, dynamic>>()
          .toList();

  /// The department head passes the ticket on; the new head and the customer are told.
  static Future<void> transfer(
    int id, {
    required int departmentId,
    required String reason,
  }) async => await _client.postJson('/tickets/$id/transfer', {
    'departmentId': departmentId,
    'reason': reason,
  });

  /// The employee in charge reports back to the head: handled (COMPLETED) or could not be (UNRESOLVED).
  static Future<Map<String, dynamic>> complete(
    int id,
    String resolution, {
    required bool resolved,
  }) async =>
      await _client.postJson('/tickets/$id/staff-complete', {
            'resolution': resolution,
            'reportType': resolved ? 'COMPLETED' : 'UNRESOLVED',
          })
          as Map<String, dynamic>;

  /// The department head sends the final result to the customer and closes the ticket.
  static Future<Map<String, dynamic>> resolve(
    int id,
    String resolution,
  ) async =>
      await _client.postJson('/tickets/$id/resolve', {
            'resolution': resolution,
            'closeTicket': true,
          })
          as Map<String, dynamic>;
}
