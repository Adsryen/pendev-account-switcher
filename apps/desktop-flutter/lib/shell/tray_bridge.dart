import 'package:flutter/services.dart';

/// 托盘桥：把「当前账号 + MCP 剩余天数」推给 Windows runner，
/// 并接住托盘菜单里选中的账号，走与界面相同的切号流程。
class TrayBridge {
  TrayBridge._();

  static const MethodChannel _channel = MethodChannel('pen_accounts/tray');

  /// 注册回跳：用户在托盘菜单里选了某个账号时触发。
  static void attach(void Function(String accountId) onSwitch) {
    _channel.setMethodCallHandler((MethodCall call) async {
      if (call.method == 'switch') {
        final Object? raw = call.arguments;
        if (raw is String && raw.isNotEmpty) onSwitch(raw);
      }
      return null;
    });
  }

  /// 刷新托盘提示文字与菜单里的账号列表。
  static Future<void> update({
    required String tooltip,
    required List<TrayAccountEntry> accounts,
  }) async {
    try {
      await _channel.invokeMethod<void>('update', <String, Object?>{
        'tooltip': tooltip,
        'accounts': accounts
            .map((TrayAccountEntry e) => <String, Object?>{
                  'id': e.id,
                  'label': e.label,
                  'active': e.active,
                })
            .toList(growable: false),
      });
    } on Object {
      // 托盘不可用时静默忽略：不影响主界面。
    }
  }
}

/// 托盘菜单里的一行账号。
class TrayAccountEntry {
  const TrayAccountEntry({required this.id, required this.label, required this.active});

  final String id;
  final String label;
  final bool active;
}