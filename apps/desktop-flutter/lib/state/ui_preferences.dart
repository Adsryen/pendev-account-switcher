import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';

/// 界面偏好的本地存储：目前只放主题。
///
/// 放在 `%LOCALAPPDATA%\PenAccountSwitcher\ui-settings.json`，跟服务配置同目录，
/// 但不依赖服务——没连上服务时用户的主题选择也要能记住。
class UiPreferences {
  UiPreferences._();

  static File get _file {
    final String local = Platform.environment['LOCALAPPDATA'] ??
        '${Platform.environment['USERPROFILE']}\\AppData\\Local';
    return File('$local\\PenAccountSwitcher\\ui-settings.json');
  }

  /// 读主题；文件不存在或内容无效时返回 null，交给调用方决定默认值。
  static ThemeMode? readThemeMode() {
    try {
      final File file = _file;
      if (!file.existsSync()) return null;
      final Object? json = jsonDecode(file.readAsStringSync());
      if (json is! Map<String, dynamic>) return null;
      return switch (json['themeMode']) {
        'light' => ThemeMode.light,
        'dark' => ThemeMode.dark,
        'system' => ThemeMode.system,
        _ => null,
      };
    } on Object {
      // 配置坏了就当没配过，不能因为读偏好把界面启动搞挂。
      return null;
    }
  }

  static void writeThemeMode(ThemeMode mode) {
    try {
      final File file = _file;
      file.parent.createSync(recursive: true);
      final Map<String, dynamic> data = <String, dynamic>{
        'themeMode': switch (mode) {
          ThemeMode.light => 'light',
          ThemeMode.dark => 'dark',
          ThemeMode.system => 'system',
        },
        'updatedAt': DateTime.now().toIso8601String(),
      };
      file.writeAsStringSync(const JsonEncoder.withIndent('  ').convert(data));
    } on Object {
      // 写不进去只影响下次启动的默认值，不打断当前操作。
    }
  }
}