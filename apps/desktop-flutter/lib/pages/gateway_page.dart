import 'package:flutter/material.dart';

import '../models/account.dart';
import '../shell/app_shell.dart';
import '../state/app_state.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 模拟网关：上游模型 API、接管 Pen 内置 agent、接入配置、运行日志。
class GatewayPage extends StatefulWidget {
  const GatewayPage({super.key});

  @override
  State<GatewayPage> createState() => _GatewayPageState();
}

class _GatewayPageState extends State<GatewayPage> {
  final TextEditingController _baseUrl = TextEditingController();
  final TextEditingController _key = TextEditingController();
  final TextEditingController _model = TextEditingController();
  final TextEditingController _port = TextEditingController();
  bool _obscureKey = true;
  bool _initialised = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_initialised) return;
    final GatewayState gw = AppScope.of(context).gateway;
    _baseUrl.text = gw.baseUrl;
    _key.text = gw.key;
    _model.text = gw.model;
    _port.text = gw.port;
    _initialised = true;
  }

  @override
  void dispose() {
    _baseUrl.dispose();
    _key.dispose();
    _model.dispose();
    _port.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    final GatewayState gw = state.gateway;
    final Pal p = Pal.of(context);

    return TechPage(
      title: '模拟网关',
      subtitle: '把 Pen 内置 agent 的模型出口接到本机网关',
      actions: <Widget>[
        TechStatusPill(
          label: gw.running ? '运行中 · 127.0.0.1:${gw.port}' : '网关已停止',
          tone: gw.running ? TechChipTone.primary : TechChipTone.neutral,
          icon: gw.running ? Icons.check_circle_outline : Icons.circle_outlined,
        ),
      ],
      children: <Widget>[
        TechSectionCard(
          title: '上游模型 API',
          tag: '可选默认值',
          children: <Widget>[
            _twoUp(
              TechDropdown<String>(
                label: '协议',
                value: gw.api,
                mono: true,
                items: const <String>['openai-responses', 'openai-completions', 'anthropic-messages'],
                hintOf: (String v) => switch (v) {
                  'openai-responses' => 'Responses API（Pen 默认）',
                  'openai-completions' => '兼容 Chat Completions',
                  _ => 'Anthropic Messages',
                },
                onSelected: (String v) {
                  gw.api = v;
                  state.notify();
                },
              ),
              TechField(
                label: '上游地址',
                controller: _baseUrl,
                mono: true,
                hint: 'https://api.example.com/v1',
                onChanged: (String v) => gw.baseUrl = v,
              ),
            ),
            _twoUp(
              TechField(
                label: 'API 密钥',
                controller: _key,
                mono: true,
                obscure: _obscureKey,
                hint: 'sk-...',
                suffix: TechChipAction(
                  label: _obscureKey ? '显示' : '隐藏',
                  onTap: () => setState(() => _obscureKey = !_obscureKey),
                ),
                onChanged: (String v) => gw.key = v,
              ),
              Row(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: <Widget>[
                  Expanded(
                    child: TechField(
                      label: '模型',
                      controller: _model,
                      mono: true,
                      hint: 'gpt-5-codex',
                      onChanged: (String v) => gw.model = v,
                    ),
                  ),
                ],
              ),
            ),
            TechSwitchRow(
              title: '程序运行后自动启动网关',
              subtitle: '没配默认上游时只服务自带模型请求头的调用方',
              value: gw.autoStart,
              onChanged: (bool v) {
                gw.autoStart = v;
                state.notify();
              },
            ),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechButton(
                  label: gw.busy ? '处理中…' : (gw.running ? '停止网关' : '启动网关'),
                  icon: gw.running ? Icons.stop_rounded : Icons.play_arrow_rounded,
                  variant: gw.running ? TechButtonVariant.tonal : TechButtonVariant.filled,
                  onPressed: gw.busy ? null : () => state.toggleGateway(),
                ),
                TechButton(
                  label: '测试上游',
                  icon: Icons.wifi_tethering_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: gw.busy ? null : () => state.testUpstream(),
                ),
                TechButton(
                  label: '拉取模型',
                  icon: Icons.refresh_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: gw.busy ? null : () => state.fetchModels(),
                ),
                Text(gw.statusLine, style: T.small(p.textSub)),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '接管 Pen 内置 Agent',
          tag: '一键',
          children: <Widget>[
            Text(
              '接管会改写 ~/.pencil/models.json 与 ~/.pencil/agent-auth，指向本机网关；'
              'Pen 每次 spawn 都会重新读取，不需要重启。还原即写回接管前的备份。',
              style: T.small(p.textSub),
            ),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechButton(
                  label: gw.takenOver ? '重新接管' : '一键接管',
                  icon: Icons.swap_horiz_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: () => state.setGatewayTakenOver(true),
                ),
                TechButton(
                  label: '还原',
                  icon: Icons.history_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: gw.takenOver ? () => state.setGatewayTakenOver(false) : null,
                ),
                Text(gw.takeoverNote, style: T.small(p.textSub)),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '接入配置',
          tag: '本机网关',
          children: <Widget>[
            _twoUp(
              TechField(
                label: '网关端口',
                controller: _port,
                mono: true,
                onChanged: (String v) => gw.port = v.trim().isEmpty ? '18777' : v.trim(),
              ),
              TechField(
                label: '网关令牌',
                controller: TextEditingController(text: gw.token),
                mono: true,
                obscure: true,
                suffix: TechChipAction(
                  label: '复制',
                  onTap: () => copyText(context, gw.token, '网关令牌'),
                ),
              ),
            ),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              children: <Widget>[
                TechButton(
                  label: '生成令牌',
                  icon: Icons.autorenew_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: state.rotateGatewayToken,
                ),
                TechButton(
                  label: '复制令牌',
                  icon: Icons.content_copy_rounded,
                  variant: TechButtonVariant.text,
                  onPressed: () => copyText(context, gw.token, '网关令牌'),
                ),
                TechButton(
                  label: '复制 MCP 配置',
                  icon: Icons.content_copy_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: () => copyText(
                    context,
                    '{\n  "name": "pen-gateway",\n  "transport": "http",\n'
                        '  "url": "http://127.0.0.1:${gw.port}/v1",\n'
                        '  "headers": { "Authorization": "Bearer ${gw.token}" }\n}',
                    'MCP 接入配置',
                  ),
                ),
                TechButton(
                  label: '复制 curl',
                  icon: Icons.terminal_rounded,
                  variant: TechButtonVariant.tonal,
                  onPressed: () => copyText(
                    context,
                    'curl -s http://127.0.0.1:${gw.port}/v1/models -H "Authorization: Bearer ${gw.token}"',
                    'curl 自检命令',
                  ),
                ),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '运行日志',
          tag: '实时',
          children: <Widget>[
            TechLogPanel(
              height: 176,
              children: <Widget>[
                for (final LogEntry entry in state.gatewayLog.reversed)
                  TechLogLine(time: entry.time, message: entry.message),
              ],
            ),
            Text('日志只保留最近 300 行，清空不影响已接管配置', style: T.caption(p.textSub)),
          ],
        ),
      ],
    );
  }

  /// 两栏字段：宽度不够时自动竖排，避免窄窗口挤压。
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
            Expanded(flex: 4, child: left),
            const SizedBox(width: S.x3),
            Expanded(flex: 5, child: right),
          ],
        );
      },
    );
  }
}