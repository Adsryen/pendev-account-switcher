import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../api/pen_service.dart';
import '../models/account.dart';
import '../shell/app_shell.dart';
import '../state/app_state.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 账号库：当前身份大卡 + 账号网格。这是整个产品的主屏。
class AccountsPage extends StatelessWidget {
  const AccountsPage({super.key});

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    return TechPage(
      title: '账号库',
      subtitle: '本地会话与 MCP 额度 · ${state.accounts.length} 个配置 · ${state.recordedCount} 个已记录 · ${state.serviceNote}',
      actions: <Widget>[
        _SearchBox(value: state.search, onChanged: state.setSearch),
        TechButton(
          label: '刷新当前额度',
          icon: Icons.refresh_rounded,
          variant: TechButtonVariant.tonal,
          height: 34,
          compact: true,
          onPressed: () async {
            if (state.serviceConnected) {
              await state.refreshCurrentUsage();
              if (context.mounted) _toast(context, '当前账号额度已刷新。');
            } else {
              state.refreshUsage();
              if (context.mounted) _toast(context, 'MCP 用量已刷新。');
            }
          },
        ),
        TechButton(
          label: '导入 / 导出',
          icon: Icons.import_export_rounded,
          variant: TechButtonVariant.tonal,
          height: 34,
          compact: true,
          onPressed: () => _showTransfer(context, state),
        ),
        TechButton(
          label: '记录当前账号',
          icon: Icons.bookmark_add_outlined,
          variant: TechButtonVariant.filled,
          height: 34,
          compact: true,
          onPressed: () {
            state.recordCurrent();
            _toast(context, '已保存当前账号的登录会话。');
          },
        ),
      ],
      child: LayoutBuilder(
        builder: (BuildContext context, BoxConstraints constraints) {
          final bool compact = constraints.maxWidth < 1020;
          final List<AccountSlot> slots = state.visibleAccounts;
          if (slots.isEmpty) {
            return EmptyState(
              title: state.accounts.isEmpty ? '账号库还没有配置' : '没有匹配的账号',
              subtitle: state.accounts.isEmpty
                  ? '先在 Pen 里登录一个账号，再点「记录当前账号」；或先建一个空配置。'
                  : '换个关键词试试，或清空搜索框。',
              icon: state.accounts.isEmpty ? Icons.inbox_outlined : Icons.search_off_rounded,
              height: 320,
              actions: <Widget>[
                TechButton(
                  label: '记录当前账号',
                  icon: Icons.bookmark_add_outlined,
                  variant: TechButtonVariant.filled,
                  height: 40,
                  onPressed: () => state.recordCurrent(),
                ),
                TechButton(
                  label: '新建配置',
                  icon: Icons.add,
                  variant: TechButtonVariant.tonal,
                  height: 40,
                  onPressed: () => _createAccount(context, state),
                ),
              ],
            );
          }
          final int columns = constraints.maxWidth > 1180 ? 3 : (constraints.maxWidth > 780 ? 2 : 1);
          return SingleChildScrollView(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: <Widget>[
                _IdentityHero(state: state, compact: compact),
                const SizedBox(height: 14),
                _AutoSwitchBar(state: state),
                const SizedBox(height: 14),
                _AccountGrid(slots: slots, columns: columns, state: state),
                const SizedBox(height: 14),
                _FootLine(state: state),
              ],
            ),
          );
        },
      ),
    );
  }

  static void _toast(BuildContext context, String message) {
    ScaffoldMessenger.of(context)
      ..clearSnackBars()
      ..showSnackBar(SnackBar(content: Text(message), duration: const Duration(seconds: 2)));
  }

  static Future<void> _showTransfer(BuildContext context, AppState state) async {
    await showDialog<void>(context: context, builder: (BuildContext dialogContext) => _TransferDialog(state: state));
  }

  static Future<void> _createAccount(BuildContext context, AppState state) async {
    final TextEditingController controller = TextEditingController();
    final String? name = await showDialog<String>(
      context: context,
      builder: (BuildContext dialogContext) => _NameDialog(controller: controller, title: '创建本地账号配置'),
    );
    if (name != null && name.trim().isNotEmpty) {
      state.createAccount(name);
      if (context.mounted) _toast(context, '配置已创建。点击卡片上的「切换」进入 Pen。');
    }
  }
}

class _SearchBox extends StatefulWidget {
  const _SearchBox({required this.value, required this.onChanged});

  final String value;
  final ValueChanged<String> onChanged;

  @override
  State<_SearchBox> createState() => _SearchBoxState();
}

class _SearchBoxState extends State<_SearchBox> {
  late final TextEditingController _controller = TextEditingController(text: widget.value);

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      width: 220,
      height: 34,
      padding: const EdgeInsets.symmetric(horizontal: 12),
      decoration: BoxDecoration(
        color: p.input,
        borderRadius: BorderRadius.circular(R.pill),
        border: Border.all(color: p.strokeCard),
      ),
      child: Row(
        children: <Widget>[
          Icon(Icons.search_rounded, size: 15, color: p.textDim),
          const SizedBox(width: 8),
          Expanded(
            child: TextField(
              controller: _controller,
              onChanged: widget.onChanged,
              style: TextStyle(
                fontFamily: T.sans,
                fontFamilyFallback: T.sansFallback,
                fontSize: 12,
                color: p.text,
              ),
              cursorColor: p.primary,
              decoration: InputDecoration(
                isDense: true,
                filled: false,
                border: InputBorder.none,
                enabledBorder: InputBorder.none,
                focusedBorder: InputBorder.none,
                contentPadding: EdgeInsets.zero,
                hintText: '搜索名称或邮箱',
                hintStyle: T.small(p.placeholder),
              ),
            ),
          ),
          if (widget.value.isNotEmpty)
            TechIconButton(
              icon: Icons.close_rounded,
              size: 20,
              color: p.textDim,
              onPressed: () {
                _controller.clear();
                widget.onChanged('');
              },
            ),
        ],
      ),
    );
  }
}

/// 当前身份大卡：首字牌 + 名称 + 额度大字 + 20 段电量 + 两个操作。
class _IdentityHero extends StatelessWidget {
  const _IdentityHero({required this.state, required this.compact});

  final AppState state;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final AccountSlot? active = state.activeAccount;
    if (active == null) {
      return const SizedBox.shrink();
    }
    final int used = active.used ?? 0;
    final int limit = active.limit ?? 20;

    final Widget avatar = Container(
      width: 100,
      height: 100,
      decoration: BoxDecoration(
        color: p.purpleContainer,
        borderRadius: BorderRadius.circular(R.hero),
        border: Border.all(color: p.primary.withValues(alpha: 0.75)),
      ),
      alignment: Alignment.center,
      child: Text(
        active.initial,
        style: TextStyle(
          fontFamily: T.sans,
          fontFamilyFallback: T.sansFallback,
          fontSize: 42,
          fontWeight: FontWeight.w700,
          color: p.primary,
          height: 1,
        ),
      ),
    );

    final Widget identity = Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: <Widget>[
        Row(
          children: <Widget>[
            Text('当前账号', style: T.monoLabel(p.primary, size: 10)),
            const SizedBox(width: 8),
            Text('共 ${state.accounts.length} 个槽位', style: T.monoLabel(p.textDim, size: 10)),
          ],
        ),
        const SizedBox(height: 6),
        Text(
          active.name,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(
            fontFamily: T.sans,
            fontFamilyFallback: T.sansFallback,
            fontSize: 26,
            fontWeight: FontWeight.w700,
            color: p.text,
            height: 1.15,
          ),
        ),
        const SizedBox(height: 4),
        Text(
          active.email ?? '尚未记录登录',
          style: T.monoText(p.textDim, size: 11.5),
        ),
        const SizedBox(height: 8),
        Row(
          children: <Widget>[
            TechChip(label: state.penRunning ? 'Pen 运行中' : 'Pen 已关闭', tone: TechChipTone.primary, mono: true),
            const SizedBox(width: 8),
            TechChip(label: '${state.accounts.length} 个槽位', tone: TechChipTone.outline, mono: true),
          ],
        ),
      ],
    );

    final Widget quota = Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: <Widget>[
        Text(
          active.hasQuota ? 'MCP 额度 · 每日' : (state.serviceConnected ? 'MCP 额度 · 待读取' : 'MCP 额度 · 不限'),
          style: T.monoLabel(p.textDim, size: 10),
        ),
        const SizedBox(height: 6),
        Row(
          crossAxisAlignment: CrossAxisAlignment.baseline,
          textBaseline: TextBaseline.alphabetic,
          children: <Widget>[
            Text(active.hasQuota ? '$used' : '—', style: T.heroNumber(p.primary)),
            const SizedBox(width: 6),
            Text(active.hasQuota ? '/$limit' : '', style: T.heroNumberSuffix(p.textFaint)),
          ],
        ),
        const SizedBox(height: 10),
        if (active.hasQuota)
          SizedBox(
            width: compact ? 300 : 400,
            child: QuotaMeter(
              used: used,
              limit: limit,
              barColor: p.primary,
              height: 14,
              gap: 5,
            ),
          )
        else
          SizedBox(width: compact ? 300 : 400, child: const TrackLine()),
        const SizedBox(height: 8),
        Text(
          active.hasQuota
              ? (active.nearLimit
                  ? '接近上限 · 用满后自动切到可用账号'
                  : '额度充足 · 用满后自动切换')
              : (state.serviceConnected ? '正在读取额度…' : '无限制额度 · 不参与自动轮换'),
          style: T.small(active.nearLimit ? p.warn : p.textSub),
        ),
        if (active.resetHint != null) ...<Widget>[
          const SizedBox(height: 4),
          Text('额度 ${active.resetHint!}', style: T.monoText(p.textFaint, size: 9.5)),
        ],
      ],
    );

    final Widget actions = Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: <Widget>[
        TechButton(
          label: '切换账号',
          icon: Icons.swap_horiz_rounded,
          variant: TechButtonVariant.filled,
          height: 44,
          onPressed: () => _openSwitcher(context, state),
        ),
        const SizedBox(height: 10),
        TechButton(
          label: '记录当前账号',
          icon: Icons.bookmark_add_outlined,
          variant: TechButtonVariant.outline,
          height: 44,
          onPressed: () => state.recordCurrent(),
        ),
        const SizedBox(height: 6),
        Text(
          state.autoSwitch ? '自动轮换 · 开' : '自动轮换 · 关',
          textAlign: TextAlign.center,
          style: T.monoText(p.textFaint, size: 9.5),
        ),
      ],
    );

    final Widget body = compact
        ? Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: <Widget>[
              Row(children: <Widget>[avatar, const SizedBox(width: 20), Expanded(child: identity)]),
              const SizedBox(height: 16),
              quota,
              const SizedBox(height: 16),
              actions,
            ],
          )
        : Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            children: <Widget>[
              avatar,
              const SizedBox(width: 22),
              Expanded(flex: 4, child: identity),
              const SizedBox(width: 20),
              quota,
              const SizedBox(width: 24),
              SizedBox(width: 210, child: actions),
            ],
          );

    return TechCard(
      radius: R.hero,
      cornerTicks: true,
      padding: const EdgeInsets.fromLTRB(22, 20, 22, 20),
      child: body,
    );
  }

  static Future<void> _openSwitcher(BuildContext context, AppState state) async {
    final List<AccountSlot> candidates = state.switchCandidates();
    if (candidates.isEmpty) return;
    final String? picked = await showDialog<String>(
      context: context,
      builder: (BuildContext dialogContext) => SimpleDialog(
        title: const Text('切换到哪个账号'),
        children: <Widget>[
          for (final AccountSlot slot in candidates)
            SimpleDialogOption(
              onPressed: () => Navigator.of(dialogContext).pop(slot.id),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: <Widget>[
                  Text('${slot.name}  ${slot.email ?? ''}'),
                  if (slot.hasQuota)
                    Text(
                      slot.isExhausted
                          ? '${slot.used}/${slot.limit} · 已用满'
                          : '${slot.used}/${slot.limit}${slot.resetHint == null ? '' : ' · ${slot.resetHint}'}',
                      style: Theme.of(dialogContext).textTheme.bodySmall,
                    ),
                ],
              ),
            ),
        ],
      ),
    );
    if (picked != null) {
      AccountSlot? target;
      for (final AccountSlot slot in state.accounts) {
        if (slot.id == picked) { target = slot; break; }
      }
      if (target == null) return;
      final AccountSlot chosen = target;
      if (!context.mounted) return;
      if (!await _AccountSwitch.confirm(context, state, chosen)) return;
      final bool ok = await state.switchTo(picked);
      if (context.mounted) {
        ScaffoldMessenger.of(context)
          ..clearSnackBars()
          ..showSnackBar(SnackBar(
              content: Text(ok
                  ? '已切换到 ${state.activeAccount?.name ?? ''}。'
                  : '切换失败：${state.switchError ?? '请稍后重试'}')));
      }
    }
  }
}

class _AutoSwitchBar extends StatelessWidget {
  const _AutoSwitchBar({required this.state});

  final AppState state;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final String refreshed = state.lastUsageRefresh == null
        ? '尚未刷新'
        : '上次刷新 ${TimeOfDay.fromDateTime(state.lastUsageRefresh!).format(context)}';
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        Row(
          children: <Widget>[
            TechSwitch(
              value: state.autoSwitch,
              onChanged: (bool value) => state.setAutoSwitch(value),
            ),
            const SizedBox(width: 10),
            Text('MCP 用满自动切换', style: T.body(p.text)),
            const Spacer(),
            Text(
              '每 60 秒自动刷新当前账号 · $refreshed',
              style: T.monoText(p.textFaint, size: 10),
            ),
          ],
        ),
        if (state.autoSwitchNote.isNotEmpty)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: Text(state.autoSwitchNote, style: T.small(p.textSub)),
          ),
      ],
    );
  }
}

class _AccountGrid extends StatelessWidget {
  const _AccountGrid({required this.slots, required this.columns, required this.state});

  final List<AccountSlot> slots;
  final int columns;
  final AppState state;

  @override
  Widget build(BuildContext context) {
    // 当前账号永远排第一，其次上一个账号，其余保持原顺序：
    // 真实账号名是长邮箱，光靠边框区分不出来，位置本身要能说明问题。
    final List<AccountSlot> ordered = <AccountSlot>[
      ...slots.where((AccountSlot a) => a.state == AccountState.active),
      ...slots.where((AccountSlot a) => a.state == AccountState.previous),
      ...slots.where((AccountSlot a) =>
          a.state != AccountState.active && a.state != AccountState.previous),
    ];
    final List<List<AccountSlot>> buckets = List<List<AccountSlot>>.generate(
      columns,
      (int i) => <AccountSlot>[],
    );
    for (int i = 0; i < ordered.length; i++) {
      buckets[i % columns].add(ordered[i]);
    }
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        for (int c = 0; c < columns; c++) ...<Widget>[
          if (c > 0) const SizedBox(width: 14),
          Expanded(
            child: Column(
              children: <Widget>[
                for (int i = 0; i < buckets[c].length; i++) ...<Widget>[
                  if (i > 0) const SizedBox(height: 14),
                  _AccountCard(slot: buckets[c][i], state: state),
                ],
              ],
            ),
          ),
        ],
      ],
    );
  }
}

/// 卡片右上角的小状态标签：当前账号 / 上一个。
class _StatePill extends StatelessWidget {
  const _StatePill({required this.label, required this.fg, required this.bg});

  final String label;
  final Color fg;
  final Color bg;

  @override
  Widget build(BuildContext context) {
    return Container(
      height: 20,
      padding: const EdgeInsets.symmetric(horizontal: 8),
      decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(R.pill)),
      alignment: Alignment.center,
      child: Text(label, style: T.monoLabel(fg, size: 9)),
    );
  }
}

/// 切号的统一入口：Pen 在跑时先确认（会重启 Pen），没跑就直接切。
class _AccountSwitch {
  const _AccountSwitch._();

  static Future<bool> confirm(BuildContext context, AppState state, AccountSlot target) async {
    if (!state.penRunning) return true;
    final bool? ok = await showDialog<bool>(
      context: context,
      builder: (BuildContext dialogContext) => AlertDialog(
        title: const Text('切换账号会重启 Pen'),
        content: Text('正在运行的 Pen 会被关掉，用「${target.name}」的会话重新启动，未保存的内容会中断。'),
        actions: <Widget>[
          TextButton(onPressed: () => Navigator.of(dialogContext).pop(false), child: const Text('取消')),
          FilledButton(onPressed: () => Navigator.of(dialogContext).pop(true), child: const Text('切换并重启')),
        ],
      ),
    );
    return ok ?? false;
  }
}

class _AccountCard extends StatefulWidget {
  const _AccountCard({required this.slot, required this.state});

  final AccountSlot slot;
  final AppState state;

  @override
  State<_AccountCard> createState() => _AccountCardState();
}

class _AccountCardState extends State<_AccountCard> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final AccountSlot slot = widget.slot;
    final bool active = slot.state == AccountState.active;
    final bool previous = slot.state == AccountState.previous;
    final bool near = slot.nearLimit;


    // 当前账号用三种信号叠起来：整卡青色调 + 2px 青边 + 头部「使用中」实心标签。
    final Color cardColor = active
        ? Color.alphaBlend(p.primary.withValues(alpha: 0.06), p.surface)
        : (_hover ? p.panel : p.surface);
    final Color cardBorder = active
        ? p.primary
        : previous
            ? p.purple.withValues(alpha: 0.55)
            : (_hover ? p.strokeInput : p.strokeCard);

    // 卡片本身不响应点击：切号会重启 Pen，必须由明确的按钮或菜单项触发。
    return MouseRegion(
      cursor: SystemMouseCursors.basic,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: AnimatedContainer(
          duration: const Duration(milliseconds: 120),
          decoration: BoxDecoration(
            color: cardColor,
            borderRadius: BorderRadius.circular(R.card),
            border: Border.all(color: cardBorder, width: active ? 2 : 1),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: <Widget>[
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 14, 12, 0),
                child: Row(
                  children: <Widget>[
                    Container(
                      width: 34,
                      height: 34,
                      decoration: BoxDecoration(
                        color: active ? p.primaryContainer : p.purpleContainer,
                        borderRadius: BorderRadius.circular(9),
                        border: Border.all(color: active ? p.primary : p.strokeCard),
                      ),
                      alignment: Alignment.center,
                      child: Text(
                        slot.initial,
                        style: TextStyle(
                          fontFamily: T.sans,
                          fontFamilyFallback: T.sansFallback,
                          fontSize: 14,
                          fontWeight: FontWeight.w700,
                          color: active ? p.onPrimaryContainer : p.onPurpleContainer,
                        ),
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: <Widget>[
                          Row(
                            children: <Widget>[
                              if (active) ...<Widget>[
                                _StatePill(label: '使用中', fg: p.onPrimary, bg: p.primary),
                                const SizedBox(width: 6),
                              ] else if (previous) ...<Widget>[
                                _StatePill(
                                    label: '上一个', fg: p.onSecondaryContainer, bg: p.secondaryContainer),
                                const SizedBox(width: 6),
                              ],
                              Flexible(
                                child: Text(
                                  slot.name,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: T.bodyStrong(active ? p.primary : p.text),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 2),
                          Text(
                            slot.email ?? '尚未记录登录',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: T.monoText(p.textDim, size: 9.5),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(width: 6),
                    if (!active && !previous)
                      Container(
                        width: 6,
                        height: 6,
                        margin: const EdgeInsets.only(right: 4),
                        decoration: BoxDecoration(
                          color: slot.hasSession ? p.purple : p.textFaint,
                          shape: BoxShape.circle,
                        ),
                      ),
                    _CardMenu(slot: slot, state: widget.state),
                  ],
                ),
              ),
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 12, 14, 0),
                child: Column(
                  children: <Widget>[
                    Row(
                      children: <Widget>[
                        Text(
                          active ? '额度 · 当前' : '额度',
                          style: T.monoLabel(p.textDim, size: 9),
                        ),
                        const Spacer(),
                        Text(
                          slot.hasQuota ? '${slot.used}/${slot.limit ?? 20}' : '—',
                          style: T.monoText(
                            active ? p.primary : p.onSecondaryContainer,
                            size: 11,
                            weight: FontWeight.w700,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 6),
                    if (slot.hasQuota)
                      QuotaMeter(
                        used: slot.used!,
                        limit: slot.limit ?? 20,
                        height: 10,
                        gap: 4,
                        barColor: active ? p.primary : p.purple,
                      )
                    else
                      const TrackLine(),
                    // 额度什么时候回满，直接写在额度条下面，省得去 pen.dev 里翻。
                    if (slot.resetHint != null) ...<Widget>[
                      const SizedBox(height: 6),
                      Text(
                        slot.resetHint!,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: T.monoText(near ? p.warn : p.textFaint, size: 9),
                      ),
                    ],
                  ],
                ),
              ),
              const SizedBox(height: 10),
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 0, 12, 12),
                child: Row(
                  children: <Widget>[
                    Expanded(
                      child: Text(
                        slot.note.isEmpty ? slot.quotaLabel : slot.note,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: T.monoText(p.textFaint, size: 9),
                      ),
                    ),
                    if (near)
                      Padding(
                        padding: const EdgeInsets.only(right: 8),
                        child: Icon(Icons.warning_amber_rounded, size: 12, color: p.warn),
                      ),
                    if (!active)
                      if (!slot.hasSession)
                        Text('无会话', style: T.monoLabel(p.textFaint, size: 10))
                      else
                        TechChipAction(
                          label: widget.state.switching ? '切换中…' : '切换',
                          onTap: widget.state.switching
                              ? null
                              : () async {
                                  if (!await _AccountSwitch.confirm(context, widget.state, slot)) return;
                                  final bool ok = await widget.state.switchTo(slot.id);
                                  if (!context.mounted) return;
                                  ScaffoldMessenger.of(context)
                                    ..clearSnackBars()
                                    ..showSnackBar(SnackBar(
                                        content: Text(ok
                                            ? '已切换到 ${widget.state.activeAccount?.name ?? ''}。'
                                            : '切换失败：${widget.state.switchError ?? '请稍后重试'}')));
                                },
                        ),
                  ],
                ),
              ),
            ],
          ),
        ),
    );
  }
}

class _CardMenu extends StatelessWidget {
  const _CardMenu({required this.slot, required this.state});

  final AccountSlot slot;
  final AppState state;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return PopupMenuButton<String>(
      tooltip: '更多',
      padding: EdgeInsets.zero,
      splashRadius: 14,
      color: p.input,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(R.nav),
        side: BorderSide(color: p.strokeInput),
      ),
      icon: Icon(Icons.more_horiz_rounded, size: 16, color: p.textDim),
      onSelected: (String value) async {
        switch (value) {
          case 'rename':
            final TextEditingController controller = TextEditingController(text: slot.name);
            final String? name = await showDialog<String>(
              context: context,
              builder: (BuildContext c) => _NameDialog(controller: controller, title: '编辑账号信息'),
            );
            if (name != null) await state.renameAccount(slot.id, name);
          case 'delete':
            final bool ok = await state.deleteAccount(slot.id);
            if (context.mounted) {
              ScaffoldMessenger.of(context)
                ..clearSnackBars()
                ..showSnackBar(SnackBar(content: Text(ok ? '账号已删除。' : '当前使用的账号不能删除。')));
            }
          case 'credential':
            if (context.mounted) _showCredential(context, slot, state);
          case 'copy':
            final ({String? content, String? fileName, int slots, bool keysDropped, String? error}) result =
                await state.exportAccountConfig(ids: <String>[slot.id]);
            if (result.content == null) {
              if (context.mounted) {
                ScaffoldMessenger.of(context)
                  ..clearSnackBars()
                  ..showSnackBar(SnackBar(content: Text('复制账号失败：${result.error ?? '请稍后重试'}')));
              }
              return;
            }
            await Clipboard.setData(ClipboardData(text: result.content!));
            if (context.mounted) {
              ScaffoldMessenger.of(context)
                ..clearSnackBars()
                ..showSnackBar(const SnackBar(content: Text('已复制账号配置，可在「导入 / 导出」里粘贴导入。')));
            }
        }
      },
      itemBuilder: (BuildContext context) => <PopupMenuEntry<String>>[
        _item(context, 'rename', '编辑账号', Icons.edit_outlined),
        _item(context, 'credential', '账号凭据', Icons.key_outlined),
        _item(context, 'copy', '复制账号', Icons.content_copy_rounded),
        _item(context, 'delete', '删除账号', Icons.delete_outline_rounded, danger: true),
      ],
    );
  }

  static PopupMenuItem<String> _item(BuildContext context, String value, String label, IconData icon,
      {bool danger = false}) {
    final Pal p = Pal.of(context);
    return PopupMenuItem<String>(
      value: value,
      height: 38,
      child: Row(
        children: <Widget>[
          Icon(icon, size: 15, color: danger ? p.error : p.textDim),
          const SizedBox(width: 10),
          Text(label, style: T.small(danger ? p.error : p.text)),
        ],
      ),
    );
  }

  static void _showCredential(BuildContext context, AccountSlot slot, AppState state) {
    showDialog<void>(
      context: context,
      builder: (BuildContext dialogContext) => _CredentialDialog(slot: slot, state: state),
    );
  }
}

/// 账号凭据弹窗：真正读取并显示/隐藏已保存密码，也能改密码或复制。
class _CredentialDialog extends StatefulWidget {
  const _CredentialDialog({required this.slot, required this.state});

  final AccountSlot slot;
  final AppState state;

  @override
  State<_CredentialDialog> createState() => _CredentialDialogState();
}

class _CredentialDialogState extends State<_CredentialDialog> {
  final TextEditingController _email = TextEditingController();
  final TextEditingController _password = TextEditingController();
  bool _loading = true;
  bool _saving = false;
  bool _obscure = true;
  bool _hasPassword = false;
  String? _message;
  bool _error = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    final ({AccountCredential? credential, String? error}) result = await widget.state.loadCredential(widget.slot.id);
    if (!mounted) return;
    setState(() {
      _loading = false;
      if (result.credential != null) {
        final AccountCredential c = result.credential!;
        _email.text = c.email ?? widget.slot.email ?? '';
        _password.text = c.password ?? '';
        _hasPassword = c.hasPassword;
      } else {
        _email.text = widget.slot.email ?? '';
        _hasPassword = false;
        _message = result.error;
        _error = result.error != null;
      }
    });
  }

  Future<void> _save() async {
    if (_saving || _loading) return;
    setState(() {
      _saving = true;
      _message = null;
      _error = false;
    });
    final String? value = _password.text.isEmpty ? null : _password.text;
    final ({bool ok, String? error}) result = await widget.state.saveAccountPassword(widget.slot.id, value);
    if (!mounted) return;
    setState(() {
      _saving = false;
      if (result.ok) {
        _hasPassword = value != null;
        _message = value == null ? '已清除保存的密码。' : '登录密码已保存。';
        _error = false;
      } else {
        _message = result.error ?? '保存失败';
        _error = true;
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return AlertDialog(
      title: Text('账号凭据 · ${widget.slot.name}', style: T.dialogTitle(p.text)),
      content: SizedBox(
        width: 440,
        child: _loading
            ? const Padding(
                padding: EdgeInsets.symmetric(vertical: 24),
                child: Center(child: Text('正在读取凭据…')),
              )
            : Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[
                  TechField(
                    label: '登录邮箱',
                    controller: _email,
                    mono: true,
                    enabled: false,
                    suffix: TechChipAction(
                      label: '复制',
                      onTap: _email.text.isEmpty ? null : () => copyText(context, _email.text, '邮箱'),
                    ),
                  ),
                  const SizedBox(height: 10),
                  TechField(
                    label: '登录密码 · 明文保存在本机账号库',
                    controller: _password,
                    mono: true,
                    obscure: _obscure,
                    hint: _hasPassword ? '' : '尚未保存密码',
                    suffix: TechChipAction(
                      label: _obscure ? '显示' : '隐藏',
                      onTap: () => setState(() => _obscure = !_obscure),
                    ),
                    onSubmitted: (_) => _save(),
                  ),
                  const SizedBox(height: 8),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: <Widget>[
                      TechButton(
                        label: '复制密码',
                        icon: Icons.content_copy_rounded,
                        variant: TechButtonVariant.tonal,
                        height: 32,
                        compact: true,
                        onPressed: _password.text.isEmpty ? null : () => copyText(context, _password.text, '密码'),
                      ),
                    ],
                  ),
                  if (_message != null) ...<Widget>[
                    const SizedBox(height: 8),
                    Text(_message!, style: T.small(_error ? p.error : p.textSub)),
                  ],
                ],
              ),
      ),
      actions: <Widget>[
        TechButton(label: '关闭', variant: TechButtonVariant.text, onPressed: () => Navigator.of(context).pop()),
        TechButton(
          label: _saving ? '保存中…' : '保存凭据',
          variant: TechButtonVariant.filled,
          onPressed: _saving || _loading ? null : _save,
        ),
      ],
    );
  }
}

class _FootLine extends StatelessWidget {
  const _FootLine({required this.state});

  final AppState state;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Row(
      children: <Widget>[
        Container(
          width: 7,
          height: 7,
          decoration: BoxDecoration(
            color: state.penRunning ? p.primary : p.textDim,
            shape: BoxShape.circle,
          ),
        ),
        const SizedBox(width: 8),
        Text(state.penRunning ? 'Pen 正在运行' : 'Pen 已关闭', style: T.small(p.textSub)),
        const Spacer(),
        Text(
          'WebDAV ${state.sync.enabled ? '已开启' : '已关闭'} · ${state.sync.lastSync}',
          style: T.monoText(p.textFaint, size: 10),
        ),
      ],
    );
  }
}

/// 命名/重命名弹窗。
class _NameDialog extends StatelessWidget {
  const _NameDialog({required this.controller, required this.title});

  final TextEditingController controller;
  final String title;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return AlertDialog(
      title: Text(title, style: T.dialogTitle(p.text)),
      content: SizedBox(
        width: 380,
        child: TechField(
          label: '配置名称',
          controller: controller,
          hint: '例如：个人、工作、客户演示',
          onSubmitted: (String value) => Navigator.of(context).pop(value),
        ),
      ),
      actions: <Widget>[
        TechButton(label: '取消', variant: TechButtonVariant.text, onPressed: () => Navigator.of(context).pop()),
        TechButton(
          label: '保存',
          variant: TechButtonVariant.filled,
          onPressed: () => Navigator.of(context).pop(controller.text),
        ),
      ],
    );
  }
}

/// 导入 / 导出账号：文件迁移、复制全部配置、粘贴配置导入。
class _TransferDialog extends StatefulWidget {
  const _TransferDialog({required this.state});

  final AppState state;

  @override
  State<_TransferDialog> createState() => _TransferDialogState();
}

class _TransferDialogState extends State<_TransferDialog> {
  final TextEditingController _passphrase = TextEditingController();
  final TextEditingController _pasted = TextEditingController();
  bool _busy = false;
  bool _obscure = true;
  bool _error = false;
  String _message = '';

  @override
  void dispose() {
    _passphrase.dispose();
    _pasted.dispose();
    super.dispose();
  }

  void _say(String message, {bool error = false}) {
    if (!mounted) return;
    setState(() {
      _message = message;
      _error = error;
    });
  }

  Future<void> _run(Future<void> Function() action) async {
    if (_busy) return;
    setState(() {
      _busy = true;
      _message = '';
      _error = false;
    });
    try {
      await action();
    } on Object catch (e) {
      _say('操作失败：$e', error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _copyAll() => _run(() async {
        final ({String? content, String? fileName, int slots, bool keysDropped, String? error}) result =
            await widget.state.exportAccountConfig(passphrase: _passphrase.text);
        if (result.content == null) {
          _say(result.error ?? '导出失败', error: true);
          return;
        }
        await Clipboard.setData(ClipboardData(text: result.content!));
        String message = '已复制 ${result.slots} 个账号的配置到剪贴板，可直接粘贴导入。';
        if (result.keysDropped) message += '开发者密钥未导出，需要重新录入。';
        _say(message);
      });

  Future<void> _exportFile() => _run(() async {
        final ({bool ok, bool canceled, String message}) result =
            await widget.state.exportAccountConfigFile(passphrase: _passphrase.text);
        _say(result.message, error: !result.ok && !result.canceled);
      });

  Future<void> _pasteFromClipboard() async {
    try {
      final ClipboardData? data = await Clipboard.getData(Clipboard.kTextPlain);
      if (!mounted) return;
      final String text = data?.text ?? '';
      setState(() {
        _pasted.text = text;
        _message = text.isEmpty ? '剪贴板里没有文本。' : '已粘贴到输入框，确认后点「导入粘贴的配置」。';
        _error = text.isEmpty;
      });
    } on Object catch (e) {
      _say('读取剪贴板失败：$e', error: true);
    }
  }

  Future<void> _importPasted() async {
    final String content = _pasted.text.trim();
    if (content.isEmpty) {
      _say('请先粘贴账号配置。', error: true);
      return;
    }
    await _run(() async {
      final ({bool ok, String message}) result =
          await widget.state.importAccountConfig(content, passphrase: _passphrase.text);
      if (!result.ok) {
        _say(result.message, error: true);
        return;
      }
      _pasted.clear();
      _say(result.message.isEmpty ? '导入完成。' : result.message);
    });
  }

  Future<void> _importFile() => _run(() async {
        final ({bool ok, bool canceled, String message}) result =
            await widget.state.importAccountConfigFile(passphrase: _passphrase.text);
        _say(result.message, error: !result.ok && !result.canceled);
      });

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return AlertDialog(
      title: Text('导入 / 导出账号', style: T.dialogTitle(p.text)),
      content: SizedBox(
        width: 520,
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: <Widget>[
              Text(
                '导出文件或配置包含账号名称、邮箱、登录密码和已保存会话；口令留空导出明文，填写后导入需要同一口令。开发者密钥不会导出。',
                style: T.small(p.textSub),
              ),
              const SizedBox(height: 12),
              TechField(
                label: '文件口令（可选）',
                controller: _passphrase,
                obscure: _obscure,
                mono: true,
                hint: '可留空；填写后导入需要同一口令',
                suffix: TechChipAction(
                  label: _obscure ? '显示' : '隐藏',
                  onTap: () => setState(() => _obscure = !_obscure),
                ),
              ),
              const SizedBox(height: 14),
              Text('导出', style: T.bodyStrong(p.text)),
              const SizedBox(height: 8),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: <Widget>[
                  TechButton(
                    label: '导出全部到文件',
                    icon: Icons.save_alt_rounded,
                    variant: TechButtonVariant.tonal,
                    height: 34,
                    compact: true,
                    onPressed: _busy ? null : _exportFile,
                  ),
                  TechButton(
                    label: '复制全部配置',
                    icon: Icons.content_copy_rounded,
                    variant: TechButtonVariant.text,
                    height: 34,
                    compact: true,
                    onPressed: _busy ? null : _copyAll,
                  ),
                ],
              ),
              const SizedBox(height: 14),
              Text('粘贴配置导入', style: T.bodyStrong(p.text)),
              const SizedBox(height: 6),
              Container(
                height: 118,
                padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
                decoration: BoxDecoration(
                  color: p.input,
                  borderRadius: BorderRadius.circular(R.field),
                  border: Border.all(color: p.strokeInput),
                ),
                child: TextField(
                  controller: _pasted,
                  maxLines: null,
                  expands: true,
                  style: T.monoText(p.text, size: 10.5),
                  cursorColor: p.primary,
                  decoration: InputDecoration(
                    isDense: true,
                    border: InputBorder.none,
                    hintText: '在此粘贴账号配置，例如账号卡片「复制账号」得到的内容',
                    hintStyle: T.small(p.placeholder),
                  ),
                ),
              ),
              const SizedBox(height: 8),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: <Widget>[
                  TechButton(
                    label: '从剪贴板粘贴',
                    icon: Icons.content_paste_rounded,
                    variant: TechButtonVariant.text,
                    height: 34,
                    compact: true,
                    onPressed: _busy ? null : _pasteFromClipboard,
                  ),
                  TechButton(
                    label: '导入粘贴的配置',
                    icon: Icons.file_download_outlined,
                    variant: TechButtonVariant.filled,
                    height: 34,
                    compact: true,
                    onPressed: _busy ? null : _importPasted,
                  ),
                  TechButton(
                    label: '导入账号文件',
                    icon: Icons.folder_open_rounded,
                    variant: TechButtonVariant.tonal,
                    height: 34,
                    compact: true,
                    onPressed: _busy ? null : _importFile,
                  ),
                ],
              ),
              if (_message.isNotEmpty) ...<Widget>[
                const SizedBox(height: 10),
                Text(_message, style: T.small(_error ? p.error : p.textSub)),
              ],
            ],
          ),
        ),
      ),
      actions: <Widget>[
        TechButton(label: '关闭', variant: TechButtonVariant.text, onPressed: () => Navigator.of(context).pop()),
      ],
    );
  }
}