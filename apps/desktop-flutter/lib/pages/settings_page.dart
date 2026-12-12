import 'package:flutter/material.dart';

import '../models/account.dart';
import '../shell/app_shell.dart';
import '../state/app_state.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 设置与关于：外观 / 同步 / 版本三个标签。
class SettingsPage extends StatefulWidget {
  const SettingsPage({super.key});

  @override
  State<SettingsPage> createState() => _SettingsPageState();
}

class _SettingsPageState extends State<SettingsPage> {
  static const List<String> _tabs = <String>['外观', '同步', '版本与关于'];

  int _tab = 1;
  bool _checked = false;
  bool _obscurePassword = true;
  bool _obscurePassphrase = true;

  final TextEditingController _server = TextEditingController();
  final TextEditingController _user = TextEditingController();
  final TextEditingController _password = TextEditingController();
  final TextEditingController _directory = TextEditingController();
  final TextEditingController _passphrase = TextEditingController();
  bool _initialised = false;

  final ScrollController _scroll = ScrollController();

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_initialised) return;
    final SyncState sync = AppScope.of(context).sync;
    _server.text = sync.server;
    _user.text = sync.user;
    _password.text = sync.password;
    _directory.text = sync.directory;
    _passphrase.text = sync.passphrase;
    _initialised = true;
  }

  @override
  void dispose() {
    _server.dispose();
    _user.dispose();
    _password.dispose();
    _directory.dispose();
    _passphrase.dispose();
    _scroll.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    // 服务连上后配置是从磁盘 hydrate 进来的：把控制器同步一次。
    // 用户输入时 onChanged 会写回 state，两边始终相等，所以这里不会打断输入。
    _adoptServiceValues(state);
    return TechPage(
      title: '设置与关于',
      subtitle: '外观、跨机同步与版本信息',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          _tabBar(),
          const SizedBox(height: 6),
          Expanded(
            child: Scrollbar(
              controller: _scroll,
              thumbVisibility: true,
              child: SingleChildScrollView(
                controller: _scroll,
                padding: const EdgeInsets.only(right: 6, bottom: 8),
                child: switch (_tab) {
                  0 => _appearanceTab(state),
                  1 => _syncTab(state),
                  _ => _aboutTab(state),
                },
              ),
            ),
          ),
        ],
      ),
    );
  }

  /// 把服务端 hydrate 来的同步配置写进输入框（只在值不同的时候写，避免打断输入）。
  void _adoptServiceValues(AppState state) {
    if (_server.text != state.sync.server) _server.text = state.sync.server;
    if (_user.text != state.sync.user) _user.text = state.sync.user;
    if (_directory.text != state.sync.directory) _directory.text = state.sync.directory;
  }

  Widget _tabBar() {
    final Pal p = Pal.of(context);
    return Padding(
      padding: const EdgeInsets.only(top: 6),
      child: Row(
        children: <Widget>[
          for (int i = 0; i < _tabs.length; i++) ...<Widget>[
            if (i > 0) const SizedBox(width: S.x6),
            MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                onTap: () => setState(() => _tab = i),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: <Widget>[
                    Padding(
                      padding: const EdgeInsets.only(bottom: 8),
                      child: Text(
                        _tabs[i],
                        style: _tab == i
                            ? T.bodyStrong(p.primary)
                            : T.body(p.textSub),
                      ),
                    ),
                    Container(
                      height: 2,
                      width: 64,
                      decoration: BoxDecoration(
                        color: _tab == i ? p.primary : Colors.transparent,
                        borderRadius: BorderRadius.circular(1),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }

  // ── 同步 ────────────────────────────────────────────────────────────────

  Widget _syncTab(AppState state) {
    final SyncState sync = state.sync;
    final Pal p = Pal.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: <Widget>[
        TechSectionCard(
          title: 'WebDAV 服务器',
          tag: 'vault.pendev',
          children: <Widget>[
            TechField(
              label: '服务器地址',
              controller: _server,
              mono: true,
              hint: 'https://dav.example.com/remote.php/dav/files/me',
              onChanged: (String v) => sync.server = v,
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                SizedBox(
                  width: 340,
                  child: TechField(
                    label: '用户名',
                    controller: _user,
                    onChanged: (String v) => sync.user = v,
                  ),
                ),
                const SizedBox(width: S.x3),
                Expanded(
                  child: TechField(
                    label: '密码',
                    controller: _password,
                    mono: true,
                    obscure: _obscurePassword,
                    suffix: TechChipAction(
                      label: _obscurePassword ? '显示' : '隐藏',
                      onTap: () => setState(() => _obscurePassword = !_obscurePassword),
                    ),
                    onChanged: (String v) => sync.password = v,
                  ),
                ),
              ],
            ),
            TechField(
              label: '远端目录',
              controller: _directory,
              mono: true,
              hint: 'pendev-account-switcher',
              onChanged: (String v) => sync.directory = v,
            ),
            TechField(
              label: '同步口令',
              controller: _passphrase,
              mono: true,
              obscure: _obscurePassphrase,
              suffix: TechChipAction(
                label: _obscurePassphrase ? '显示' : '隐藏',
                onTap: () => setState(() => _obscurePassphrase = !_obscurePassphrase),
              ),
              onChanged: (String v) => sync.passphrase = v,
            ),
            Text('口令只存在本机，用于加密上传内容；换机器同步时必须填写同一个口令。', style: T.small(p.textSub)),
          ],
        ),
        const SizedBox(height: 14),
        TechSectionCard(
          title: '同步设置',
          children: <Widget>[
            LayoutBuilder(
              builder: (BuildContext context, BoxConstraints constraints) {
                final List<Widget> fields = <Widget>[
                  TechDropdown<String>(
                    label: '同步方向',
                    value: sync.direction,
                    items: const <String>['双向合并', '只上传本机', '只下载远端'],
                    hintOf: (String v) => switch (v) {
                      '双向合并' => '两边都改过的槽位交给冲突策略',
                      '只上传本机' => '远端会被本机覆盖',
                      _ => '以远端为唯一来源',
                    },
                    onSelected: (String v) {
                      sync.direction = v;
                      state.notify();
                    },
                  ),
                  TechDropdown<String>(
                    label: '冲突处理',
                    value: sync.conflict,
                    items: const <String>['两边都保留', '以本机为准', '以远端为准'],
                    onSelected: (String v) {
                      sync.conflict = v;
                      state.notify();
                    },
                  ),
                  TechDropdown<int>(
                    label: '间隔',
                    value: '${sync.interval} 分钟',
                    items: const <int>[5, 15, 30, 60],
                    hintOf: (int v) => '每 $v 分钟',
                    onSelected: (int v) {
                      sync.interval = v;
                      state.notify();
                    },
                  ),
                ];
                if (constraints.maxWidth < 760) {
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: <Widget>[
                      for (int i = 0; i < fields.length; i++) ...<Widget>[
                        if (i > 0) const SizedBox(height: S.x3),
                        fields[i],
                      ],
                    ],
                  );
                }
                return Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    Expanded(child: fields[0]),
                    const SizedBox(width: S.x3),
                    Expanded(child: fields[1]),
                    const SizedBox(width: S.x3),
                    SizedBox(width: 180, child: fields[2]),
                  ],
                );
              },
            ),
            TechSwitchRow(
              title: '启用 WebDAV 同步',
              subtitle: '关闭后保留地址与账号，不再上传',
              value: sync.enabled,
              onChanged: (bool v) {
                sync.enabled = v;
                state.notify();
              },
            ),
            TechSwitchRow(
              title: '按间隔自动同步',
              subtitle: '切到本标签后才会后台运行',
              value: sync.autoSync,
              onChanged: (bool v) {
                sync.autoSync = v;
                state.notify();
              },
            ),
          ],
        ),
        const SizedBox(height: 14),
        TechSectionCard(
          title: '操作',
          tag: '上次同步 ${sync.lastSync}',
          children: <Widget>[
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechButton(
                  label: '测试连接',
                  icon: Icons.wifi_tethering_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: sync.running ? null : () => state.testSync(),
                ),
                TechButton(
                  label: sync.running ? '同步中…' : '立即同步',
                  icon: Icons.sync_rounded,
                  variant: sync.running ? TechButtonVariant.disabled : TechButtonVariant.filled,
                  onPressed: sync.running ? null : () => state.runSync(),
                ),
                Text(sync.result, style: T.small(p.textSub)),
              ],
            ),
          ],
        ),
        const SizedBox(height: 14),
        TechSectionCard(
          title: '同步日志',
          tag: '实时',
          children: <Widget>[
            TechLogPanel(
              height: 140,
              children: <Widget>[
                for (final LogEntry entry in sync.log.reversed)
                  TechLogLine(time: entry.time, message: entry.message),
              ],
            ),
          ],
        ),
      ],
    );
  }

  // ── 外观 ────────────────────────────────────────────────────────────────

  Widget _appearanceTab(AppState state) {
    final Pal p = Pal.of(context);
    final ThemeMode current = state.themeMode;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: <Widget>[
        TechSectionCard(
          title: '外观主题',
          tag: '跟随系统 / 浅色 / 深色',
          children: <Widget>[
            Text('切换后主窗口、弹窗、输入框与日志框一起生效；选择会记住。', style: T.small(p.textSub)),
            Row(
              children: <Widget>[
                Expanded(
                  child: _ThemeCard(
                    label: '跟随系统',
                    preview: p.input,
                    selected: current == ThemeMode.system,
                    accent: p.primary,
                    onTap: () => state.setThemeMode(ThemeMode.system),
                  ),
                ),
                const SizedBox(width: S.x3),
                Expanded(
                  child: _ThemeCard(
                    label: '浅色',
                    // 预览块本身就是被预览的界面，这里的白是内容而不是主题 token。
                    preview: const Color(0xFFFFFFFF),
                    selected: current == ThemeMode.light,
                    accent: p.primary,
                    onTap: () => state.setThemeMode(ThemeMode.light),
                  ),
                ),
                const SizedBox(width: S.x3),
                Expanded(
                  child: _ThemeCard(
                    label: '深色',
                    preview: const Color(0xFF101A22),
                    selected: current == ThemeMode.dark,
                    accent: p.primary,
                    onTap: () => state.setThemeMode(ThemeMode.dark),
                  ),
                ),
              ],
            ),
          ],
        ),
        const SizedBox(height: 14),
        TechSectionCard(
          title: '版本信息',
          children: <Widget>[
            Row(
              children: <Widget>[
                Text(AppState.version, style: T.monoText(p.text, size: 12.5, weight: FontWeight.w700)),
                const SizedBox(width: 10),
                Text('构建号 ${AppState.build} · Windows x64 自包含 · Flutter 客户端', style: T.small(p.textSub)),
              ],
            ),
          ],
        ),
      ],
    );
  }

  // ── 版本与关于 ──────────────────────────────────────────────────────────

  Widget _aboutTab(AppState state) {
    final Pal p = Pal.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: <Widget>[
        TechSectionCard(
          title: '版本更新',
          tag: '${AppState.version} · ${AppState.build}',
          children: <Widget>[
            Text(
              _checked ? '当前已是最新版本。' : '通过 GitHub Releases 检查稳定版本。',
              style: T.small(p.textSub),
            ),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              children: <Widget>[
                TechButton(
                  label: '检查更新',
                  icon: Icons.refresh_rounded,
                  variant: TechButtonVariant.filled,
                  onPressed: () => setState(() => _checked = true),
                ),
                TechButton(
                  label: '下载便携 ZIP',
                  icon: Icons.download_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: () => copyText(context, 'PenAccountSwitcher-0.0.6-r12-win-x64-portable.zip', '文件名'),
                ),
                TechButton(
                  label: '下载安装 MSI',
                  icon: Icons.download_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: () => copyText(context, 'PenAccountSwitcher-0.0.6-r12-win-x64-setup.msi', '文件名'),
                ),
              ],
            ),
          ],
        ),
        const SizedBox(height: 14),
        TechSectionCard(
          title: 'Pen 账号切换器',
          tag: 'Windows · 开源',
          children: <Widget>[
            Wrap(
              spacing: 20,
              runSpacing: 8,
              children: <Widget>[
                for (final String link in <String>['作者 · Adsryen', '开源仓库 ↗', '发行记录 ↗'])
                  MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      onTap: () => copyText(context, 'https://github.com/Adsryen/pendev-account-switcher', '仓库地址'),
                      child: Text(link, style: T.bodyStrong(p.primary)),
                    ),
                  ),
              ],
            ),
            Text(
              '账号库保存在本机 ~/.pencil，开发者密钥由 Windows DPAPI 加密；WebDAV 同步只搬运账号库文件。',
              style: T.small(p.textSub),
            ),
          ],
        ),
      ],
    );
  }
}

class _ThemeCard extends StatelessWidget {
  const _ThemeCard({
    required this.label,
    required this.preview,
    required this.selected,
    required this.accent,
    required this.onTap,
  });

  final String label;
  final Color preview;
  final bool selected;
  final Color accent;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        onTap: onTap,
        child: Container(
          height: 104,
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: p.panel,
            borderRadius: BorderRadius.circular(R.field),
            border: Border.all(
              color: selected ? accent : p.strokeLine,
              width: selected ? 2 : 1,
            ),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: <Widget>[
              Container(
                height: 44,
                decoration: BoxDecoration(
                  color: preview,
                  borderRadius: BorderRadius.circular(R.chip),
                  border: Border.all(color: p.strokeLine),
                ),
                child: Padding(
                  padding: const EdgeInsets.all(8),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: <Widget>[
                      Container(
                        width: 56,
                        height: 8,
                        decoration: BoxDecoration(
                          color: selected ? accent : p.hairline,
                          borderRadius: BorderRadius.circular(4),
                        ),
                      ),
                      const SizedBox(height: 6),
                      Container(
                        width: 90,
                        height: 6,
                        decoration: BoxDecoration(
                          color: p.hairline,
                          borderRadius: BorderRadius.circular(3),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              const Spacer(),
              Row(
                children: <Widget>[
                  Expanded(
                    child: Text(
                      label,
                      style: selected ? T.smallStrong(p.text) : T.small(p.text),
                    ),
                  ),
                  Icon(
                    selected ? Icons.radio_button_checked : Icons.radio_button_unchecked,
                    size: 16,
                    color: selected ? accent : p.textDim,
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}