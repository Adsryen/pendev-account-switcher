import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pen_accounts/main.dart';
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
}