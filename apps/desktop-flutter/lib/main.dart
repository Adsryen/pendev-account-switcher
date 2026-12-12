import 'dart:io';

import 'package:flutter/material.dart';

import 'shell/app_shell.dart';
import 'shell/tray_bridge.dart';
import 'state/app_state.dart';
import 'theme/app_theme.dart';

void main(List<String> args) {
  WidgetsFlutterBinding.ensureInitialized();
  // 关窗收进托盘由 Windows runner 原生处理，Dart 侧不用参与。
  runApp(PenAccountsApp(startArgs: args));
}

/// 启动参数：
/// - `--section=accounts|gateway|mcp|registration|settings|components` 指定初始页面
/// - `--theme=system|light|dark` 指定初始外观
/// 两者都用于联调与界面回归，正常启动不带参数即可。
class PenAccountsApp extends StatefulWidget {
  const PenAccountsApp({super.key, this.startArgs = const <String>[]});

  final List<String> startArgs;

  @override
  State<PenAccountsApp> createState() => _PenAccountsAppState();
}

class _PenAccountsAppState extends State<PenAccountsApp> {
  final AppState _state = AppState();

  @override
  void initState() {
    super.initState();
    for (final String arg in widget.startArgs) {
      final int eq = arg.indexOf('=');
      if (eq <= 0) continue;
      final String key = arg.substring(0, eq);
      final String value = arg.substring(eq + 1).toLowerCase();
      if (key == '--section') {
        for (final AppSection section in AppSection.values) {
          if (section.name == value) _state.section = section;
        }
      } else if (key == '--theme') {
        _state.setThemeMode(switch (value) {
          'light' => ThemeMode.light,
          'system' => ThemeMode.system,
          _ => ThemeMode.dark,
        });
      }
    }
    // 首帧之后再去连本地服务：握手文件不存在时会静默退回演示数据。
    // widget 测试里没有服务，且 dart:io 的常连接 socket 会让测试进程不退出，这里跳过。
    if (Platform.environment['FLUTTER_TEST'] != 'true') {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        // 托盘菜单选中账号时回到这里，走和界面一样的切号路径。
        TrayBridge.attach(_state.switchFromTray);
        _state.connectService();
      });
    }
  }

  @override
  void dispose() {
    _state.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AppScope(
      state: _state,
      child: ValueListenableBuilder<ThemeMode>(
        valueListenable: _state.themeModeListenable,
        builder: (BuildContext context, ThemeMode mode, Widget? _) {
          return MaterialApp(
            title: 'Pen 账号切换器',
            debugShowCheckedModeBanner: false,
            themeMode: mode,
            theme: buildTheme(Brightness.light),
            darkTheme: buildTheme(Brightness.dark),
            home: const AppShell(),
          );
        },
      ),
    );
  }
}