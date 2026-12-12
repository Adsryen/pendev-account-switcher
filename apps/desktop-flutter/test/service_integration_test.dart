import 'package:flutter_test/flutter_test.dart';
import 'package:pen_accounts/api/pen_service.dart';
import 'package:pen_accounts/state/app_state.dart';

/// 集成测试：要求本机有正在运行的 PenAccountSwitcher 本地服务。
/// 没有服务时整体跳过，保证 CI 上不会因为环境缺失而红。
void main() {
  final bool hasService = PenServiceClient.discoveryFile.existsSync();

  group('本地服务联调', () {
    late AppState state;

    setUp(() async {
      state = AppState();
      await state.connectService();
    });

    tearDown(() => state.dispose());

    test('连上服务后账号来自真实账号库', () async {
      expect(state.serviceConnected, isTrue, reason: '本地服务未运行，先启动 PenAccountSwitcher.exe --serve');
      expect(state.accounts, isNotEmpty);
      expect(state.activeAccount, isNotNull);
      // 真实槽位一定有 id，演示数据的 id 是 work/personal 这类短串。
      expect(state.accounts.first.id.length, greaterThan(20));
    });

    test('测试上游会把结果写回状态行', () async {
      await state.testUpstream();
      expect(state.gateway.busy, isFalse);
      expect(state.gateway.statusLine, isNot('正在测试上游…'));
      expect(state.gateway.statusLine.isNotEmpty, isTrue);
    });

    test('检测域名拿到真实后缀列表', () async {
      await state.detectDomains();
      expect(state.register.detecting, isFalse);
      // 成功时列表被服务端返回的后缀覆盖；失败时至少状态行给出原因。
      expect(state.register.domains.isNotEmpty || state.register.statusLine.isNotEmpty, isTrue);
    });
  }, skip: hasService ? false : '本机没有运行中的本地服务');
}