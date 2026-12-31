import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';

/// The look the app is shown in now.
final ValueNotifier<ThemeMode> themeModeNotifier = ValueNotifier<ThemeMode>(
  ThemeMode.light,
);

/// Remembers the look chosen in the account sheet: Sáng, Tối, or the phone's own setting.
class ThemeStore {
  static const String _key = 'theme_mode';

  static Future<void> init() async {
    try {
      final saved = (await SharedPreferences.getInstance()).getString(_key);
      themeModeNotifier.value =
          ThemeMode.values.asNameMap()[saved] ?? ThemeMode.light;
    } catch (_) {}
  }

  static Future<void> choose(ThemeMode mode) async {
    themeModeNotifier.value = mode;
    try {
      await (await SharedPreferences.getInstance()).setString(_key, mode.name);
    } catch (_) {}
  }
}
