import 'dart:async';

import 'package:flutter/material.dart';

import '../models/account.dart';
import '../shell/app_shell.dart';
import '../state/app_state.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 自动注册：临时邮箱配置、Chrome 批量参数、过程与日志。
class RegistrationPage extends StatefulWidget {
  const RegistrationPage({super.key});

  @override
  State<RegistrationPage> createState() => _RegistrationPageState();
}

class _RegistrationPageState extends State<RegistrationPage> {
  final TextEditingController _api = TextEditingController();
  final TextEditingController _adminKey = TextEditingController();
  final TextEditingController _sitePassword = TextEditingController();
  final TextEditingController _domain = TextEditingController();
  final TextEditingController _name = TextEditingController();
  final TextEditingController _password = TextEditingController();
  bool _obscureKey = true;
  bool _obscureSite = true;
  bool _obscurePassword = true;
  bool _initialised = false;
  Timer? _poll;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_initialised) return;
    final RegisterState reg = AppScope.of(context).register;
    _api.text = reg.apiUrl;
    _adminKey.text = reg.adminKey;
    _sitePassword.text = reg.sitePassword;
    _domain.text = reg.domain;
    _name.text = reg.displayName;
    _password.text = reg.password;
    _initialised = true;
  }

  /// 服务连上后配置是从磁盘 read 出来的：把输入框同步一次（值相等就不动，避免打断输入）。
  void _adoptServiceValues(RegisterState reg, bool connected) {
    if (_api.text != reg.apiUrl) _api.text = reg.apiUrl;
    if (_domain.text != reg.domain) _domain.text = reg.domain;
    // 服务模式下名称与密码由后端为每个账号生成，输入框不该显示一份假的占位凭据。
    if (connected) {
      if (_name.text.isNotEmpty) _name.text = '';
      if (_password.text.isNotEmpty) _password.text = '';
    }
  }

  /// 服务模式下注册是后台任务，页面每 2 秒拉一次阶段与日志。
  /// 不能只在 running 时轮询：注册可能是别处发起的，页面得先看到 running 变真。
  void _ensurePolling(AppState state) {
    if (!state.serviceConnected) {
      _poll?.cancel();
      _poll = null;
      return;
    }
    _poll ??= Timer.periodic(const Duration(seconds: 2), (_) => state.refreshRegistration());
  }

  @override
  void dispose() {
    _poll?.cancel();
    _api.dispose();
    _adminKey.dispose();
    _sitePassword.dispose();
    _domain.dispose();
    _name.dispose();
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    final RegisterState reg = state.register;
    _ensurePolling(state);
    _adoptServiceValues(reg, state.serviceConnected);
    final Pal p = Pal.of(context);

    return TechPage(
      title: '自动注册',
      subtitle: '用临时邮箱批量注册 Pen 账号，完成后自动归档到账号库',
      actions: <Widget>[
        TechStatusPill(
          label: reg.statusLine,
          tone: reg.running
              ? TechChipTone.primary
              : (reg.completed > 0 ? TechChipTone.primary : TechChipTone.neutral),
          icon: reg.running ? Icons.autorenew_rounded : Icons.pending_outlined,
        ),
      ],
      children: <Widget>[
        TechSectionCard(
          title: '临时邮箱',
          tag: 'API',
          children: <Widget>[
            TechField(
              label: 'API 地址',
              controller: _api,
              mono: true,
              hint: 'https://mail.example.com/api',
              onChanged: (String v) => reg.apiUrl = v,
            ),
            _twoUp(
              TechField(
                label: '管理员密钥（可留空）',
                controller: _adminKey,
                mono: true,
                obscure: _obscureKey,
                suffix: TechChipAction(
                  label: _obscureKey ? '显示' : '隐藏',
                  onTap: () => setState(() => _obscureKey = !_obscureKey),
                ),
                onChanged: (String v) => reg.adminKey = v,
              ),
              TechField(
                label: '站点密码（可留空）',
                controller: _sitePassword,
                mono: true,
                obscure: _obscureSite,
                suffix: TechChipAction(
                  label: _obscureSite ? '显示' : '隐藏',
                  onTap: () => setState(() => _obscureSite = !_obscureSite),
                ),
                onChanged: (String v) => reg.sitePassword = v,
              ),
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: <Widget>[
                Expanded(
                  child: TechDropdown<String>(
                    label: '邮箱域名',
                    value: reg.domain,
                    mono: true,
                    items: reg.domains,
                    hintOf: (String v) => '可用',
                    onSelected: (String v) {
                      reg.domain = v;
                      _domain.text = v;
                      state.notify();
                    },
                  ),
                ),
                const SizedBox(width: S.x3),
                TechButton(
                  label: reg.detecting ? '检测中…' : '检测域名',
                  icon: Icons.dns_outlined,
                  variant: TechButtonVariant.tonal,
                  onPressed: reg.detecting ? null : () => state.detectDomains(),
                ),
              ],
            ),
            Text('每次注册随机使用一个邮箱后缀；检测会列出服务端可用域名。', style: T.small(p.textSub)),
          ],
        ),
        TechSectionCard(
          title: 'Chrome 注册',
          tag: '批量',
          children: <Widget>[
            TechSwitchRow(
              title: '无头运行 Chrome',
              subtitle: '后台自动完成注册；关掉会显示窗口，可随时接管',
              value: reg.headless,
              onChanged: (bool v) {
                reg.headless = v;
                state.notify();
              },
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: <Widget>[
                SizedBox(
                  width: 260,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: <Widget>[
                      Text('注册账号数量', style: T.small(p.textSub)),
                      const SizedBox(height: 6),
                      TechStepper(
                        value: reg.count,
                        min: 1,
                        max: 20,
                        onChanged: (int v) {
                          reg.count = v;
                          state.notify();
                        },
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: S.x3),
                Expanded(
                  child: Padding(
                    padding: const EdgeInsets.only(bottom: 12),
                    child: Text('1 – 20，每个账号都会生成新的显示名称与强密码', style: T.small(p.textSub)),
                  ),
                ),
              ],
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: <Widget>[
                Expanded(
                  child: TechField(
                    label: '注册显示名称',
                    controller: _name,
                    hint: state.serviceConnected ? '由服务为每个账号自动生成' : 'Nova Chen',
                    enabled: !state.serviceConnected,
                    onChanged: (String v) => reg.displayName = v,
                  ),
                ),
                const SizedBox(width: S.x3),
                TechButton(
                  label: '重新生成',
                  icon: Icons.autorenew_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: state.serviceConnected
                      ? null
                      : () {
                          state.regenerateIdentity();
                          _name.text = reg.displayName;
                          _password.text = reg.password;
                        },
                ),
              ],
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: <Widget>[
                Expanded(
                  child: TechField(
                    label: '注册账号密码',
                    controller: _password,
                    mono: true,
                    obscure: _obscurePassword,
                    enabled: !state.serviceConnected,
                    hint: state.serviceConnected ? '由服务生成并随账号入库' : null,
                    suffix: TechChipAction(
                      label: _obscurePassword ? '显示' : '隐藏',
                      onTap: () => setState(() => _obscurePassword = !_obscurePassword),
                    ),
                    onChanged: (String v) => reg.password = v,
                  ),
                ),
                const SizedBox(width: S.x3),
                TechButton(
                  label: '复制密码',
                  icon: Icons.content_copy_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: state.serviceConnected ? null : () => copyText(context, reg.password, '账号密码'),
                ),
              ],
            ),
            if (state.serviceConnected)
              Text('服务模式：显示名称与强密码由服务为每个账号生成，注册完成后随账号一起入库，这里的输入框只是预览。',
                  style: T.small(p.textSub)),
            Text('完成后将会话和登录密码加入账号库；Pen 已关闭时会直接成为当前会话。', style: T.small(p.textSub)),
          ],
        ),
        TechSectionCard(
          title: '过程与完成',
          tag: '自动归档',
          children: <Widget>[
            Row(
              children: <Widget>[
                Expanded(
                  child: Text(
                    '当前邮箱：${reg.currentEmail ?? '尚未开始'}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: T.monoText(p.text, size: 11.5),
                  ),
                ),
                const SizedBox(width: 10),
                Text(
                  '第 ${reg.completed} / ${reg.count} 个账号',
                  style: T.monoText(p.textSub, size: 11.5),
                ),
              ],
            ),
            ClipRRect(
              borderRadius: BorderRadius.circular(4),
              child: Container(
                height: 8,
                color: p.input,
                child: Align(
                  alignment: Alignment.centerLeft,
                  child: FractionallySizedBox(
                    widthFactor: reg.progress.clamp(0.0, 1.0),
                    child: Container(color: p.primary),
                  ),
                ),
              ),
            ),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechButton(
                  label: reg.running ? '注册中…' : '开始注册',
                  icon: Icons.play_arrow_rounded,
                  variant: reg.running ? TechButtonVariant.disabled : TechButtonVariant.filled,
                  onPressed: reg.running ? null : () => state.startRegistration(),
                ),
                TechButton(
                  label: '取消',
                  icon: Icons.close_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: reg.running ? state.cancelRegistration : null,
                ),
                TechButton(
                  label: '保存配置',
                  icon: Icons.save_outlined,
                  variant: TechButtonVariant.text,
                  onPressed: () => copyText(context, reg.apiUrl, '临时邮箱配置'),
                ),
                Text('批量任务运行期间可以自由切换侧边栏页面', style: T.small(p.textSub)),
              ],
            ),
            TechLogPanel(
              height: 170,
              children: <Widget>[
                for (final LogEntry entry in state.registerLog.reversed)
                  TechLogLine(time: entry.time, message: entry.message),
              ],
            ),
          ],
        ),
      ],
    );
  }

  Widget _twoUp(Widget left, Widget right) {
    return LayoutBuilder(
      builder: (BuildContext context, BoxConstraints constraints) {
        if (constraints.maxWidth < 720) {
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: <Widget>[left, const SizedBox(height: S.x3), right],
          );
        }
        return Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Expanded(child: left),
            const SizedBox(width: S.x3),
            Expanded(child: right),
          ],
        );
      },
    );
  }
}