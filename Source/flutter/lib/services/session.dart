import '../main.dart' show navigatorKey;
import 'scans/customer_scan_api.dart';
import 'scans/internal_api_client.dart';
import 'scans/signed_scan_api.dart';

enum UserRole { customer, employee }

/// Who is signed in. The app has one sign-in for everybody: a customer signs in with their phone number,
/// an employee with their user name, and each lands on their own Scan and Hỗ trợ.
class AppSession {
  final UserRole role;
  final String name;
  final String account;
  final String? scanOwnerId;
  final Set<String> permissions;
  const AppSession({
    required this.role,
    required this.name,
    required this.account,
    this.scanOwnerId,
    this.permissions = const {},
  });

  bool get isCustomer => role == UserRole.customer;

  /// The department head assigns and closes tickets; other employees report theirs handled.
  bool get canCloseTickets => permissions.contains('ticket.manage.all');
  bool get canHandleTickets =>
      canCloseTickets || permissions.contains('ticket.handle');

  /// Uploading signed paper copies (Hành chính - Pháp chế).
  bool get canUploadScans =>
      permissions.contains('contract.signed_evidence.upload');

  /// The paper-signed copies of contracts made in the software.
  bool get canViewSignedScans =>
      permissions.contains('contract.signed_evidence.view');

  /// Contracts signed outside the software ("Hợp đồng scan" on the web): see them, and add or change them.
  bool get canViewScanned => permissions.contains('contract.scanned.view');
  bool get canUploadScanned => permissions.contains('contract.scanned.upload');
}

class SignInException implements Exception {
  final String message;
  const SignInException(this.message);
  @override
  String toString() => message;
}

class SessionService {
  static AppSession? current;

  /// The server no longer knows the session (it restarted, or the session timed out): whatever page is open, go back to
  /// the sign-in and say why. Only once, and only after a sign-in: a wrong password while signing in is not this.
  static void expired() {
    if (current == null) return;
    current = null;
    navigatorKey.currentState?.pushNamedAndRemoveUntil(
      '/',
      (_) => false,
      arguments: 'session_expired',
    );
  }

  /// A phone number: digits with optional +, spaces, dots or dashes.
  static bool looksLikePhone(String value) =>
      RegExp(r'^\+?[\d\s.\-]{9,15}$').hasMatch(value.trim());

  /// A phone number is tried as a customer first, then as an employee; anything else is an employee user name.
  static const temporaryPassword =
      'Hãy đổi mật khẩu tạm trên cổng khách hàng web trước khi tiếp tục.';

  static Future<AppSession> signIn(String account, String password) async {
    final id = account.trim();
    // The file key remembered on this phone belongs to whoever was signed in before.
    RememberedFileKey.forget();
    CustomerScanException? asCustomer;
    if (looksLikePhone(id)) {
      try {
        final customer = await CustomerScanApi.instance.login(id, password);
        // A temporary password is changed on the web first; the app does not keep that session.
        if (customer['mustChangePassword'] == true) {
          await CustomerScanApi.instance.logout();
          throw const SignInException(temporaryPassword);
        }
        return current = AppSession(
          role: UserRole.customer,
          scanOwnerId: customer['id']?.toString(),
          name: '${customer['name'] ?? id}',
          account: id,
        );
      } on CustomerScanException catch (e) {
        // Too many wrong passwords for this phone: say so, do not try it as an employee.
        if (!e.isUnauthorized) throw SignInException(e.message);
        asCustomer = e;
      }
    }
    try {
      await SignedScanApi.login(username: id, password: password);
      return current = await _employee();
    } on InternalApiException catch (e) {
      // A phone number that is no employee either: the customer's answer is the one to show.
      if (asCustomer != null) throw SignInException(asCustomer.message);
      throw SignInException(
        e.isUnauthorized ? 'Tài khoản hoặc mật khẩu không đúng.' : e.message,
      );
    } catch (_) {
      if (asCustomer != null) throw SignInException(asCustomer.message);
      rethrow;
    }
  }

  static Future<AppSession> _employee() async {
    final me = await SignedScanApi.me();
    return AppSession(
      role: UserRole.employee,
      scanOwnerId: (me['id'] ?? me['username'])?.toString(),
      name: '${me['name'] ?? me['username'] ?? ''}',
      account: '${me['username'] ?? ''}',
      permissions: ((me['permissions'] as List?) ?? const [])
          .map((p) => '$p')
          .toSet(),
    );
  }

  /// The session kept from last time, if the server still knows it. Without a network it gives up quickly and shows the sign-in.
  static Future<AppSession?> restore() async {
    const wait = Duration(seconds: 8);
    try {
      final customer = await CustomerScanApi.instance.me().timeout(wait);
      if (customer['mustChangePassword'] != true) {
        return current = AppSession(
          role: UserRole.customer,
          scanOwnerId: customer['id']?.toString(),
          name: '${customer['name'] ?? ''}',
          account: '',
        );
      }
    } catch (_) {}
    try {
      return current = await _employee().timeout(wait);
    } catch (_) {}
    return current = null;
  }

  static Future<void> signOut() async {
    final role = current?.role;
    current = null;
    if (role == UserRole.customer) {
      await CustomerScanApi.instance.logout();
    } else {
      await SignedScanApi.logout();
    }
  }
}
