import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import '../services/session.dart';

/// One sign-in for everybody: a customer uses their phone number, an employee their user name;
/// each lands on their own Scan and Hỗ trợ.
class LoginPage extends StatefulWidget {
  final String? errorParam;

  /// Signing in again in the middle of a task (the session expired while saving): back to it afterwards, nothing lost.
  final bool returnWhenDone;
  const LoginPage({super.key, this.errorParam, this.returnWhenDone = false});
  @override
  State<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends State<LoginPage> {
  final _account = TextEditingController();
  final _password = TextEditingController();
  bool _show = false, _busy = false, _restoring = true;
  String? _error;

  @override
  void initState() {
    super.initState();
    if (widget.errorParam == 'session_expired') {
      _error = 'Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.';
    }
    _restore();
  }

  @override
  void dispose() {
    _account.dispose();
    _password.dispose();
    super.dispose();
  }

  /// Goes straight in when the session from last time is still valid.
  Future<void> _restore() async {
    final session = widget.errorParam == null && !widget.returnWhenDone
        ? await SessionService.restore()
        : null;
    if (!mounted) return;
    if (session != null) {
      Navigator.of(context).pushReplacementNamed('/home');
      return;
    }
    setState(() => _restoring = false);
  }

  Future<void> _submit() async {
    if (_account.text.trim().isEmpty || _password.text.isEmpty) {
      setState(() => _error = 'Nhập tài khoản và mật khẩu.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await SessionService.signIn(_account.text, _password.text);
      if (!mounted) return;
      if (widget.returnWhenDone) {
        Navigator.of(context).pop(true);
      } else {
        Navigator.of(context).pushReplacementNamed('/home');
      }
    } on SignInException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } catch (_) {
      if (mounted) {
        setState(
          () =>
              _error = 'Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.',
        );
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    if (_restoring) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }
    return AnnotatedRegion<SystemUiOverlayStyle>(
      value: SystemUiOverlayStyle.light,
      child: Scaffold(
        backgroundColor: scheme.surface,
        body: SingleChildScrollView(
          child: Column(
            children: [
              // Brand header.
              Container(
                width: double.infinity,
                padding: EdgeInsets.fromLTRB(
                  28,
                  MediaQuery.of(context).padding.top + 48,
                  28,
                  72,
                ),
                decoration: BoxDecoration(
                  gradient: LinearGradient(
                    colors: [
                      scheme.primary,
                      Color.lerp(scheme.primary, Colors.black, .35)!,
                    ],
                    begin: Alignment.topLeft,
                    end: Alignment.bottomRight,
                  ),
                  borderRadius: const BorderRadius.vertical(
                    bottom: Radius.circular(32),
                  ),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Container(
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: Colors.white,
                        borderRadius: BorderRadius.circular(16),
                      ),
                      child: Image.asset(
                        'assets/logo_light.png',
                        width: 44,
                        height: 44,
                      ),
                    ),
                    const SizedBox(height: 24),
                    const Text(
                      'ConTrack',
                      style: TextStyle(
                        color: Colors.white,
                        fontSize: 30,
                        fontWeight: FontWeight.w800,
                        letterSpacing: .3,
                      ),
                    ),
                    const SizedBox(height: 6),
                    Text(
                      'Quét hợp đồng và hỗ trợ khách hàng',
                      style: TextStyle(
                        color: Colors.white.withValues(alpha: .85),
                        fontSize: 15,
                      ),
                    ),
                  ],
                ),
              ),
              // Sign-in card, over the header's lower edge.
              Transform.translate(
                offset: const Offset(0, -40),
                child: Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 20),
                  child: Card(
                    elevation: 3,
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(20),
                    ),
                    child: Padding(
                      padding: const EdgeInsets.all(22),
                      child: AutofillGroup(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            const Text(
                              'Đăng nhập',
                              style: TextStyle(
                                fontSize: 20,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(
                              'Khách hàng dùng số điện thoại, nhân viên dùng tên đăng nhập.',
                              style: TextStyle(color: scheme.onSurfaceVariant),
                            ),
                            const SizedBox(height: 20),
                            TextField(
                              controller: _account,
                              textInputAction: TextInputAction.next,
                              autocorrect: false,
                              enableSuggestions: false,
                              autofillHints: const [
                                AutofillHints.username,
                                AutofillHints.telephoneNumber,
                              ],
                              decoration: const InputDecoration(
                                labelText: 'SĐT hoặc tên đăng nhập',
                                prefixIcon: Icon(Icons.person_outline),
                                border: OutlineInputBorder(),
                              ),
                            ),
                            const SizedBox(height: 14),
                            TextField(
                              controller: _password,
                              obscureText: !_show,
                              onSubmitted: (_) => _submit(),
                              // A password keyboard: Vietnamese input methods and auto-capitalisation would change what is typed.
                              keyboardType: TextInputType.visiblePassword,
                              autocorrect: false,
                              enableSuggestions: false,
                              autofillHints: const [AutofillHints.password],
                              decoration: InputDecoration(
                                labelText: 'Mật khẩu',
                                prefixIcon: const Icon(Icons.lock_outline),
                                border: const OutlineInputBorder(),
                                suffixIcon: IconButton(
                                  tooltip: _show
                                      ? 'Ẩn mật khẩu'
                                      : 'Hiện mật khẩu',
                                  onPressed: () =>
                                      setState(() => _show = !_show),
                                  icon: Icon(
                                    _show
                                        ? Icons.visibility_off
                                        : Icons.visibility,
                                  ),
                                ),
                              ),
                            ),
                            if (_error != null)
                              Padding(
                                padding: const EdgeInsets.only(top: 14),
                                child: Row(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Icon(
                                      Icons.error_outline,
                                      size: 18,
                                      color: scheme.error,
                                    ),
                                    const SizedBox(width: 8),
                                    Expanded(
                                      child: Text(
                                        _error!,
                                        style: TextStyle(color: scheme.error),
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            const SizedBox(height: 22),
                            FilledButton(
                              onPressed: _busy ? null : _submit,
                              style: FilledButton.styleFrom(
                                minimumSize: const Size.fromHeight(52),
                                shape: RoundedRectangleBorder(
                                  borderRadius: BorderRadius.circular(14),
                                ),
                              ),
                              child: _busy
                                  ? const SizedBox(
                                      width: 22,
                                      height: 22,
                                      child: CircularProgressIndicator(
                                        strokeWidth: 2.4,
                                        color: Colors.white,
                                      ),
                                    )
                                  : const Text(
                                      'Đăng nhập',
                                      style: TextStyle(
                                        fontSize: 16,
                                        fontWeight: FontWeight.w600,
                                      ),
                                    ),
                            ),
                          ],
                        ),
                      ),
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
}
