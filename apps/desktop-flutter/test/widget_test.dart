import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pen_accounts/main.dart';
import 'package:pen_accounts/models/account.dart';
import 'package:pen_accounts/state/app_state.dart';
import 'package:pen_accounts/widgets/pen_mark.dart';

void main() {
  testWidgets('启动后停在账号库，并显示当前身份与额度', (WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(const PenAccountsApp());
    await tester.pumpAndSettle();

    expect(find.text('账号库'), findsWidgets);
    expect(find.text('工作账号'), findsWidgets);
    expect(find.text('MCP 额度 · 每日'), findsOneWidget);
    expect(find.text('切换账号'), findsOneWidget);
  });

  testWidgets('侧栏品牌位用的是钢笔标记而不是通用图标', (WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(const PenAccountsApp());
    await tester.pumpAndSettle();

    final Finder mark = find.byType(PenMark);
    expect(mark, findsOneWidget);
    expect(tester.getSize(mark).width, 34);
  });

  test('切换账号会更新当前/上一个槽位', () {
    final AppState state = AppState();
    addTearDown(state.dispose);
    expect(state.activeId, 'work');
    state.switchTo('personal');
    expect(state.activeId, 'personal');
    expect(state.previousId, 'work');
    expect(state.activeAccount?.state.name, 'active');
  });

  test('当前使用的账号不能被删除', () async {
    final AppState state = AppState();
    addTearDown(state.dispose);
    expect(await state.deleteAccount('work'), isFalse);
    expect(await state.deleteAccount('backup'), isTrue);
    expect(state.accounts.any((dynamic a) => a.id == 'backup'), isFalse);
  });

  test('自动切换优先还有额度且最快重置的账号', () {
    final AppState state = AppState();
    addTearDown(state.dispose);
    final DateTime soon = DateTime(2026, 12, 20);
    final DateTime later = DateTime(2027, 1, 1);
    const AccountSlot active = AccountSlot(
      id: 'active',
      name: 'active@example.invalid',
      email: 'active@example.invalid',
      used: 5,
      limit: 5,
      state: AccountState.active,
    );
    final AccountSlot exhausted = AccountSlot(
      id: 'full',
      name: 'full@example.invalid',
      email: 'full@example.invalid',
      used: 5,
      limit: 5,
      resetAt: DateTime(2026, 12, 1),
    );
    final AccountSlot noSession = AccountSlot(
      id: 'nosession',
      name: 'nosession',
      used: 0,
      limit: 5,
      resetAt: DateTime(2026, 12, 2),
    );
    final AccountSlot soonTarget = AccountSlot(
      id: 'soon',
      name: 'soon@example.invalid',
      email: 'soon@example.invalid',
      used: 4,
      limit: 5,
      resetAt: soon,
    );
    final AccountSlot laterTarget = AccountSlot(
      id: 'later',
      name: 'later@example.invalid',
      email: 'later@example.invalid',
      used: 0,
      limit: 5,
      resetAt: later,
    );
    state.accounts = <AccountSlot>[active, exhausted, noSession, soonTarget, laterTarget];
    expect(active.isExhausted, isTrue);
    expect(soonTarget.hasRemainingQuota, isTrue);
    expect(state.pickAutoSwitchTarget(active)?.id, 'soon');
    // 还有剩余额度（包括剩余 50% 以上）不触发自动切换。
    for (final int used in <int>[0, 2, 4]) {
      final AccountSlot partiallyUsed = AccountSlot(
        id: 'partial-$used',
        name: 'partial-$used@example.invalid',
        email: 'partial-$used@example.invalid',
        used: used,
        limit: 5,
      );
      expect(partiallyUsed.isExhausted, isFalse);
      expect(state.shouldAutoSwitch(partiallyUsed), isFalse);
    }
    expect(state.shouldAutoSwitch(active), isTrue);
  });
}