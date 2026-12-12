import 'package:flutter/material.dart';

import '../pages/accounts_page.dart';
import '../pages/components_page.dart';
import '../pages/gateway_page.dart';
import '../pages/mcp_page.dart';
import '../pages/registration_page.dart';
import '../pages/settings_page.dart';
import '../state/app_state.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';
import 'nav_rail.dart';

/// 主窗口：左窄栏 + 右侧页面。
class AppShell extends StatelessWidget {
  const AppShell({super.key});

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    final Pal p = Pal.of(context);
    return Scaffold(
      backgroundColor: p.bg,
      body: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          const NavRail(),
          Expanded(
            child: Container(
              color: p.bg,
              child: switch (state.section) {
                AppSection.accounts => const AccountsPage(),
                AppSection.gateway => const GatewayPage(),
                AppSection.mcp => const McpPage(),
                AppSection.registration => const RegistrationPage(),
                AppSection.settings => const SettingsPage(),
                AppSection.components => const ComponentsPage(),
              },
            ),
          ),
        ],
      ),
    );
  }
}

/// 页面骨架：页头固定，内容区滚动。所有页面都用它，保证边距一致。
class TechPage extends StatefulWidget {
  const TechPage({
    super.key,
    required this.title,
    this.subtitle,
    this.actions = const <Widget>[],
    this.children = const <Widget>[],
    this.gap = 14,
    this.child,
  });

  final String title;
  final String? subtitle;
  final List<Widget> actions;
  final List<Widget> children;

  /// 需要自己控制滚动的整块内容（例如账号库的网格）。
  final Widget? child;
  final double gap;

  @override
  State<TechPage> createState() => _TechPageState();
}

class _TechPageState extends State<TechPage> {
  final ScrollController _controller = ScrollController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final List<Widget> items = <Widget>[];
    for (int i = 0; i < widget.children.length; i++) {
      if (i > 0) items.add(SizedBox(height: widget.gap));
      items.add(widget.children[i]);
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: <Widget>[
        PageHeader(title: widget.title, subtitle: widget.subtitle, actions: widget.actions),
        Expanded(
          child: widget.child != null
              ? Padding(
                  padding: const EdgeInsets.fromLTRB(S.x7, S.x4, S.x6, S.x5),
                  child: widget.child,
                )
              : Scrollbar(
                  controller: _controller,
                  thumbVisibility: true,
                  child: SingleChildScrollView(
                    controller: _controller,
                    padding: const EdgeInsets.fromLTRB(S.x7, S.x4, S.x6, S.x6),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: items,
                    ),
                  ),
                ),
        ),
      ],
    );
  }
}