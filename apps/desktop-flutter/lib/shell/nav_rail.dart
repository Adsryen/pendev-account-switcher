import 'package:flutter/material.dart';

import '../state/app_state.dart';
import '../widgets/pen_mark.dart';

/// 左侧图标导航。窄栏只有图标，标签走 tooltip —— 把宽度让给内容。
class NavRail extends StatelessWidget {
  const NavRail({super.key});

  static const List<(AppSection, IconData, String)> _items = <(AppSection, IconData, String)>[
    (AppSection.accounts, Icons.grid_view_rounded, '账号库'),
    (AppSection.gateway, Icons.swap_horiz_rounded, '模拟网关'),
    (AppSection.mcp, Icons.cable_rounded, 'MCP 代理'),
    (AppSection.registration, Icons.app_registration_rounded, '自动注册'),
    (AppSection.settings, Icons.settings_rounded, '设置与关于'),
    // 「组件与状态」是开发用的组件对照页，不给用户看：只能用 --section=components 打开。
  ];

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    final ThemeData theme = Theme.of(context);
    final bool dark = theme.brightness == Brightness.dark;
    final Color railBg = dark ? const Color(0xFF0E0C14) : const Color(0xFFECF0F4);
    final Color activeBg = dark ? const Color(0xFF16242A) : const Color(0xFFD5F4F0);
    final Color activeInk = dark ? const Color(0xFF35E0D0) : const Color(0xFF0E8F84);
    final Color idleInk = dark ? const Color(0xFF9C97B5) : const Color(0xFF68798A);
    final Color faint = dark ? const Color(0xFF5E5A78) : const Color(0xFF9AABB9);

    return Container(
      width: 72,
      color: railBg,
      padding: const EdgeInsets.symmetric(vertical: 18),
      child: Column(
        children: <Widget>[
          Tooltip(
            message: 'Pen 账号切换器',
            waitDuration: const Duration(milliseconds: 300),
            child: PenMark(size: 34, badge: null, ink: dark ? Colors.white : const Color(0xFF14131C)),
          ),
          const SizedBox(height: 12),
          for (final (AppSection section, IconData icon, String label) in _items) ...<Widget>[
            const SizedBox(height: 8),
            Tooltip(
              message: _tooltip(state, section, label),
              waitDuration: const Duration(milliseconds: 300),
              child: _RailItem(
                icon: icon,
                active: state.section == section,
                activeBg: activeBg,
                activeInk: activeInk,
                idleInk: idleInk,
                onTap: () => state.go(section),
                // 运行中给一颗角标：图标栏只有 72px，徽标会把图标挤变形。
                dot: _dotColor(state, section),
              ),
            ),
          ],
          const Spacer(),
          Text(
            state.displayVersion,
            style: TextStyle(
              fontFamily: 'Consolas',
              fontSize: 9,
              color: faint,
              letterSpacing: 0.4,
            ),
          ),
        ],
      ),
    );
  }

  /// 该导航项右上角的运行角标颜色；null 表示不显示。
  /// 只有模拟网关和 MCP 代理有"运行/停止"状态，其余页面不显示。
  static Color? _dotColor(AppState state, AppSection section) {
    return switch (section) {
      AppSection.gateway => state.gateway.running ? const Color(0xFF35E0D0) : null,
      AppSection.mcp => state.mcp.running ? const Color(0xFF35E0D0) : null,
      // 注册是后台批次，跑的时候同样在导航上有信号。
      AppSection.registration => state.register.running ? const Color(0xFF35E0D0) : null,
      _ => null,
    };
  }

  static String _tooltip(AppState state, AppSection section, String label) {
    final bool running = switch (section) {
      AppSection.gateway => state.gateway.running,
      AppSection.mcp => state.mcp.running,
      _ => false,
    };
    return running ? '$label · 运行中' : label;
  }
}

class _RailItem extends StatefulWidget {
  const _RailItem({
    required this.icon,
    required this.active,
    required this.activeBg,
    required this.activeInk,
    required this.idleInk,
    required this.onTap,
    this.dot,
  });

  final IconData icon;
  final bool active;
  final Color activeBg;
  final Color activeInk;
  final Color idleInk;
  final VoidCallback onTap;

  /// 运行中的角标颜色，null 不显示。
  final Color? dot;

  @override
  State<_RailItem> createState() => _RailItemState();
}

class _RailItemState extends State<_RailItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final bool dark = Theme.of(context).brightness == Brightness.dark;
    final Color bg = widget.active
        ? widget.activeBg
        : (_hover ? (dark ? const Color(0xFF161520) : Colors.white) : Colors.transparent);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 120),
          width: 48,
          height: 48,
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(10),
            border: Border.all(
              color: widget.active ? widget.activeInk.withValues(alpha: 0.7) : Colors.transparent,
            ),
          ),
          child: Stack(
            alignment: Alignment.center,
            children: <Widget>[
              Icon(
                widget.icon,
                size: 20,
                color: widget.active ? widget.activeInk : widget.idleInk,
              ),
              if (widget.dot != null)
                Positioned(
                  right: 9,
                  top: 9,
                  child: Container(
                    width: 7,
                    height: 7,
                    decoration: BoxDecoration(
                      color: widget.dot,
                      shape: BoxShape.circle,
                      // 描一圈栏底色，贴在图标上也不会糊在一起
                      border: Border.all(color: bg == Colors.transparent ? (dark ? const Color(0xFF0E0C14) : const Color(0xFFECF0F4)) : bg, width: 1.5),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}