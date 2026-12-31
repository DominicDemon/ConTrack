import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'pages/home_page.dart';
import 'pages/login_page.dart';
import 'pages/scans/customer_vault_page.dart';
import 'theme/app_theme.dart';
import 'utils/theme_store.dart';

final GlobalKey<NavigatorState> navigatorKey = GlobalKey<NavigatorState>();

void main() async {
  WidgetsFlutterBinding.ensureInitialized();
  try {
    await dotenv.load(fileName: ".env");
  } catch (_) {}
  await ThemeStore.init();
  runApp(const MyApp());
}

/// The mobile app is for scanning and support only, for customers and employees alike:
/// one sign-in, then Scan and Hỗ trợ of the signed-in account.
class MyApp extends StatelessWidget {
  const MyApp({super.key});

  @override
  Widget build(BuildContext context) {
    return ValueListenableBuilder<ThemeMode>(
      valueListenable: themeModeNotifier,
      builder: (context, currentMode, child) => MaterialApp(
        navigatorKey: navigatorKey,
        title: 'ConTrack',
        // Calendars and system buttons in Vietnamese whatever the phone's language, like the rest of the app.
        locale: const Locale('vi'),
        supportedLocales: const [Locale('vi')],
        localizationsDelegates: GlobalMaterialLocalizations.delegates,
        debugShowCheckedModeBanner: false,
        theme: AppTheme.lightTheme,
        darkTheme: AppTheme.darkTheme,
        themeMode: currentMode,
        initialRoute: '/',
        onGenerateRoute: (settings) => switch (settings.name) {
          '/' => MaterialPageRoute(
            builder: (_) =>
                LoginPage(errorParam: settings.arguments as String?),
          ),
          '/home' => MaterialPageRoute(builder: (_) => const HomePage()),
          '/scans/vault' => MaterialPageRoute(
            builder: (_) => const CustomerVaultPage(),
          ),
          _ => null,
        },
      ),
    );
  }
}
