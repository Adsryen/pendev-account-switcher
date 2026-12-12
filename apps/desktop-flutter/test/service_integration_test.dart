import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:pen_accounts/api/pen_service.dart';
import 'package:pen_accounts/state/app_state.dart';

/// 集成测试：要求本机有正在运行的 PenAccountSwitcher 本地服务。
///
/// 没有握手文件、或握手文件还在但服务已经退出（端口连不上）时，用例标记为跳过，
/// 避免把一个空环境当作回归失败。
void main() {
  final File discovery = PenServiceClient.discoveryFile;
  final bool hasDiscovery = discovery.existsSync();

  /// 读到握手端口并尝试连一下；连不上就当没有环境。
  Future<bool> serviceReachable() async {
    if (!hasDiscovery) return false;
    try {
      final Map<String, dynamic> raw =
          jsonDecode(discovery.readAsStringSync()) as Map<String, dynamic>;
      final int port = (raw['port'] as num).toInt();
      final Socket socket = await Socket.connect(
        InternetAddress.loopbackIPv4,
        port,
        timeout: const Duration(milliseconds: 500),
      );
      socket.destroy();
      return true;
    } on Object {
      return false;
    }
  }

  group('本地服务联调', () {
    late AppState state;

    setUp(() async {
      state = AppState();
      await state.connectService();
    });

    tearDown(() => state.dispose());

    test('连上服务后账号来自真实账号库', () async {
      if (!await serviceReachable()) {
        markTestSkipped('本机没有运行中的本地服务');
        return;
      }
      expect(state.serviceConnected, isTrue);
      expect(state.accounts, isNotEmpty);
      expect(state.activeAccount, isNotNull);
      // 真实槽位一定有 GUID，演示数据的 id 是 work/personal 这类短串。
      expect(state.accounts.first.id.length, greaterThan(20));
    });

    test('测试上游会把结果写回状态行', () async {
      if (!await serviceReachable()) {
        markTestSkipped('本机没有运行中的本地服务');
        return;
      }
      await state.testUpstream();
      expect(state.gateway.busy, isFalse);
      expect(state.gateway.statusLine, isNot('正在测试上游…'));
      expect(state.gateway.statusLine.isNotEmpty, isTrue);
    });

    test('检测域名拿到真实后缀列表', () async {
      if (!await serviceReachable()) {
        markTestSkipped('本机没有运行中的本地服务');
        return;
      }
      await state.detectDomains();
      expect(state.register.detecting, isFalse);
      expect(state.register.domains.isNotEmpty || state.register.statusLine.isNotEmpty, isTrue);
    });
  }, skip: hasDiscovery ? false : '本机没有本地服务握手文件');
}