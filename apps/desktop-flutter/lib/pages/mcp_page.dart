import 'dart:io';

import 'package:flutter/material.dart';

import '../shell/app_shell.dart';
import '../state/app_state.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 行内字段的换行阈值：内容宽度小于它就把「字段 + 按钮」从横排改成竖排，
/// 窄窗口（约 <900 的窗口）下不会把输入框挤成一条缝。
const double _inlineBreak = 760;

/// 拿不到局域网地址时给的默认主机（与状态里的演示地址保持一致）。
const String _fallbackLanHost = '192.168.0.134';

/// MCP 代理页：本机配置、监听与访问、目标文件策略、调用日志。
class McpPage extends StatefulWidget {
  const McpPage({super.key});

  @override
  State<McpPage> createState() => _McpPageState();
}

class _McpPageState extends State<McpPage> {
  final TextEditingController _portCtrl = TextEditingController();
  final TextEditingController _addressCtrl = TextEditingController();
  final TextEditingController _targetCtrl = TextEditingController();
  bool _seeded = false;
  bool _tokenVisible = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_seeded) return;
    _seeded = true;
    final McpState mcp = AppScope.of(context).mcp;
    _portCtrl.text = mcp.port;
    _addressCtrl.text = mcp.clientAddress;
    _targetCtrl.text = mcp.targetFile;
  }

  @override
  void dispose() {
    _portCtrl.dispose();
    _addressCtrl.dispose();
    _targetCtrl.dispose();
    super.dispose();
  }

  // ── 写回状态 ────────────────────────────────────────────────────────────

  void _selectListen(AppState state, bool listenAll) {
    setState(() {
      state.mcp.listenAll = listenAll;
      final String next = _endpoint(state.mcp);
      state.mcp.clientAddress = next;
      _addressCtrl.text = next;
    });
  }

  void _onPortChanged(AppState state, String value) {
    setState(() {
      state.mcp.port = value;
      final int? port = int.tryParse(value.trim());
      if (port != null && port > 0 && port < 65536) {
        final String next = _withPort(state.mcp.clientAddress, port);
        if (next != state.mcp.clientAddress) {
          state.mcp.clientAddress = next;
          _addressCtrl.text = next;
        }
      }
    });
  }

  void _onAddressChanged(AppState state, String value) {
    setState(() => state.mcp.clientAddress = value);
  }

  void _setFollowDocument(AppState state, bool follow) {
    setState(() => state.mcp.followDocument = follow);
  }

  /// 启动 / 停止：只有状态和意图一致时才真正切，避免误点把正在跑的代理停掉。
  void _toggleProxy(AppState state, {required bool start}) {
    if (start == state.mcp.running || state.mcp.busy) {
      _toast(start ? '代理已经在运行。' : '代理尚未启动。');
      return;
    }
    state.toggleMcp();
  }

  /// 生成 / 轮转令牌。状态层的令牌生成异常时只提示一句，不让整个窗口挂掉。
  void _rotateToken(AppState state, String done) {
    try {
      state.rotateMcpToken();
      _toast(done);
    } catch (_) {
      _toast('令牌生成失败，稍后重试。');
    }
  }

  void _redetect(AppState state) {
    final String port = _portCtrl.text.trim();
    setState(() {
      if (port.isNotEmpty) state.mcp.port = port;
      final String next = _endpoint(state.mcp);
      state.mcp.clientAddress = next;
      _addressCtrl.text = next;
    });
    _toast('已重新检测：客户端连接地址已刷新。');
  }

  Future<void> _pickTarget(AppState state) async {
    final String? picked = await showDialog<String>(
      context: context,
      builder: (BuildContext dialogContext) => _TargetFileDialog(initial: state.mcp.targetFile),
    );
    if (!mounted || picked == null) return;
    final String path = picked.trim();
    setState(() {
      state.mcp.targetFile = path;
      _targetCtrl.text = path;
    });
  }

  Future<void> _openLogDirectory() async {
    final String base =
        Platform.environment['LOCALAPPDATA'] ?? Platform.environment['APPDATA'] ?? '';
    final String sep = Platform.pathSeparator;
    final String dir = base.isEmpty ? 'logs' : '$base${sep}PenAccountSwitcher${sep}logs';
    try {
      final Directory directory = Directory(dir);
      if (!directory.existsSync()) directory.createSync(recursive: true);
      await Process.start('explorer.exe', <String>[directory.path], mode: ProcessStartMode.detached);
    } catch (_) {
      if (mounted) _toast('打开日志目录失败：$dir');
    }
  }

  void _toast(String message) {
    ScaffoldMessenger.of(context)
      ..clearSnackBars()
      ..showSnackBar(SnackBar(content: Text(message), duration: const Duration(seconds: 2)));
  }

  // ── 地址拼装 ────────────────────────────────────────────────────────────

  static String _lanHost(String address) {
    final Uri? uri = Uri.tryParse(address.trim());
    final String host = uri?.host ?? '';
    if (host.isEmpty || host == '127.0.0.1' || host == 'localhost' || host == '0.0.0.0') {
      return _fallbackLanHost;
    }
    return host;
  }

  static String _endpoint(McpState mcp) {
    final String host = mcp.listenAll ? _lanHost(mcp.clientAddress) : '127.0.0.1';
    final String port = mcp.port.trim().isEmpty ? '17834' : mcp.port.trim();
    return 'http://$host:$port/mcp';
  }

  static String _withPort(String address, int port) {
    final Uri? uri = Uri.tryParse(address.trim());
    if (uri == null || uri.host.isEmpty) return address;
    return Uri(
      scheme: uri.scheme.isEmpty ? 'http' : uri.scheme,
      host: uri.host,
      port: port,
      path: uri.path.isEmpty ? '/mcp' : uri.path,
    ).toString();
  }

  /// 本机配置：Pen 官方自带 MCP 程序（stdio），直接把客户端指到那个 exe。
  /// 这是「不代理、走本机」的用法，和下面的 http-mcp 代理是两件事。
  static String _configJson(McpState mcp) {
    final String command = mcp.command.isEmpty ? '<Pen 安装目录>\\resources\\app.asar.unpacked\\out\\mcp-server-windows-x64.exe' : mcp.command;
    final List<String> args = mcp.args.isEmpty ? const <String>['--app', 'desktop'] : mcp.args;
    return <String>[
      '{',
      '  "mcpServers": {',
      '    "pencil": {',
      '      "command": "${_escapeJson(command)}",',
      '      "args": [${args.map((String a) => '"${_escapeJson(a)}"').join(', ')}]',
      '    }',
      '  }',
      '}',
    ].join('\n');
  }

  /// 代理配置：客户端连我们起的 http-mcp 代理，需要带令牌。
  static String _proxyConfigJson(McpState mcp) => <String>[
        '{',
        '  "mcpServers": {',
        '    "pen-proxy": {',
        '      "type": "streamable-http",',
        '      "url": "${_endpoint(mcp)}",',
        '      "headers": { "Authorization": "Bearer ${mcp.token}" }',
        '    }',
        '  }',
        '}',
      ].join('\n');

  static String _escapeJson(String value) =>
      value.replaceAll('\\', '\\\\').replaceAll('"', '\\"');

  static String _aiBrief(McpState mcp) => <String>[
        '分成两种用法，别混：',
        '',
        '① 用 Pen 自带的 MCP 程序（stdio，不经过代理）：',
        _configJson(mcp),
        '',
        '② 用本机 http-mcp 代理（需要令牌，可给局域网/映射后的客户端）：',
        _proxyConfigJson(mcp),
        '',
        '令牌缺失或错误时，代理会直接返回 403。',
      ].join('\n');

  // ── 页面 ────────────────────────────────────────────────────────────────

  @override
  Widget build(BuildContext context) {
    final AppState state = AppScope.of(context);
    final McpState mcp = state.mcp;
    final String listen = mcp.listenAll ? '0.0.0.0' : '127.0.0.1';
    return TechPage(
      title: 'MCP 代理',
      subtitle: '把本机 MCP 服务交给局域网或映射后的客户端',
      actions: <Widget>[
        TechStatusPill(
          label: mcp.running ? '运行中 · $listen:${mcp.port}' : '已停止',
          tone: mcp.running ? TechChipTone.purple : TechChipTone.neutral,
          icon: mcp.running ? Icons.check_circle : Icons.pause_circle_outline,
        ),
      ],
      children: <Widget>[
        _localConfigCard(state),
        _proxyCard(state),
        _targetCard(state),
        _logCard(state),
      ],
    );
  }

  /// 卡一 · 本机配置：Pen 官方 MCP 程序（stdio）的启动配置，复制给客户端直接跑 exe。
  Widget _localConfigCard(AppState state) {
    final Pal p = Pal.of(context);
    final String json = _configJson(state.mcp);
    return TechSectionCard(
      title: '本机配置',
      tag: state.mcp.command.isEmpty ? 'Pen 官方 MCP · stdio' : 'Pen 官方 MCP · stdio · 已找到',
      children: <Widget>[
        _ConfigPreview(lines: json.split('\n')),
        if (state.mcp.command.isNotEmpty)
          Text('程序路径：${state.mcp.command}', style: T.monoText(p.textDim, size: 10)),
        Wrap(
          spacing: 10,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: <Widget>[
            TechButton(
              label: '复制配置',
              icon: Icons.content_copy_rounded,
              variant: TechButtonVariant.tonal,
              height: 40,
              compact: true,
              onPressed: () => copyText(context, json, '配置'),
            ),
            TechButton(
              label: '重新检测',
              icon: Icons.refresh_rounded,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: () => _redetect(state),
            ),
            TechButton(
              label: '复制 AI 说明',
              icon: Icons.description_outlined,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: () => copyText(context, _aiBrief(state.mcp), 'AI 说明'),
            ),
            Text(
              '复制桌面客户端的配置，或通过 HTTP 连接本机的 Pen。',
              style: T.small(p.textSub),
            ),
          ],
        ),
      ],
    );
  }

  /// 卡二 · MCP 代理：监听方式、端口、连接地址、令牌与启停。
  Widget _proxyCard(AppState state) {
    final McpState mcp = state.mcp;
    return TechSectionCard(
      title: 'MCP 代理',
      tag: '监听与访问',
      children: <Widget>[
        LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            final bool stacked = constraints.maxWidth < _inlineBreak;
            final Widget localOnly = TechRadioOption(
              selected: !mcp.listenAll,
              title: '127.0.0.1',
              subtitle: '只允许本机',
              onTap: () => _selectListen(state, false),
            );
            final Widget lanOption = TechRadioOption(
              selected: mcp.listenAll,
              title: '0.0.0.0',
              subtitle: '允许局域网与映射',
              onTap: () => _selectListen(state, true),
            );
            if (stacked) {
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[localOnly, const SizedBox(height: 10), lanOption],
              );
            }
            return Row(
              children: <Widget>[
                Expanded(child: localOnly),
                const SizedBox(width: 10),
                Expanded(child: lanOption),
              ],
            );
          },
        ),
        LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            final bool stacked = constraints.maxWidth < _inlineBreak;
            final Widget port = TechField(
              label: '监听端口',
              controller: _portCtrl,
              hint: '17834',
              mono: true,
              onChanged: (String value) => _onPortChanged(state, value),
            );
            final Widget address = TechField(
              label: '客户端连接地址',
              controller: _addressCtrl,
              hint: 'http://192.168.0.134:17834/mcp',
              mono: true,
              onChanged: (String value) => _onAddressChanged(state, value),
            );
            if (stacked) {
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[port, const SizedBox(height: 12), address],
              );
            }
            return Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                SizedBox(width: 180, child: port),
                const SizedBox(width: 12),
                Expanded(child: address),
              ],
            );
          },
        ),
        _tokenRow(mcp.token),
        TechSwitchRow(
          title: '程序运行后自动启动 MCP 代理',
          subtitle: '本地服务启动后自动拉起代理，另一台设备的客户端免手动开启',
          value: mcp.autoStart,
          onChanged: (bool value) => state.setMcpAutoStart(value),
        ),
        Wrap(
          spacing: 10,
          runSpacing: 8,
          children: <Widget>[
            // 启动 / 停止按状态互斥：正在跑时只给「停止代理」，没跑时只给「启动代理」。
            TechButton(
              label: mcp.running ? '停止代理' : '启动代理',
              icon: mcp.running ? Icons.stop_rounded : Icons.play_arrow_rounded,
              variant: mcp.running ? TechButtonVariant.text : TechButtonVariant.filled,
              height: 40,
              compact: true,
              onPressed: () => _toggleProxy(state, start: !mcp.running),
            ),
            // 令牌没生成时是「生成」，已有就是「轮转」，同样不同时出现两个。
            TechButton(
              label: mcp.token.trim().isEmpty ? '生成令牌' : '轮转令牌',
              icon: mcp.token.trim().isEmpty ? Icons.autorenew_rounded : Icons.sync_rounded,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: () => _rotateToken(
                state,
                mcp.token.trim().isEmpty ? '已生成新的访问令牌，客户端需要重新同步。' : '已轮转令牌，旧令牌立即失效。',
              ),
            ),
            TechButton(
              label: '复制令牌',
              icon: Icons.content_copy_rounded,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: mcp.token.trim().isEmpty ? null : () => copyText(context, state.mcp.token, '令牌'),
            ),
            // http-mcp 的客户端配置：带上地址和令牌，粘贴即可用。
            TechButton(
              label: '复制配置',
              icon: Icons.content_copy_rounded,
              variant: TechButtonVariant.tonal,
              height: 40,
              compact: true,
              onPressed: () => copyText(context, _proxyConfigJson(state.mcp), '代理配置'),
            ),
          ],
        ),
      ],
    );
  }

  /// 访问令牌：等宽、单行省略，右侧切换明文与掩码。
  Widget _tokenRow(String token) {
    final Pal p = Pal.of(context);
    final String shown = _tokenVisible ? token : '•' * 32;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: <Widget>[
        Text('访问令牌', style: T.small(p.textSub)),
        const SizedBox(height: 6),
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 14),
          decoration: BoxDecoration(
            color: p.input,
            borderRadius: BorderRadius.circular(R.field),
            border: Border.all(color: p.strokeInput),
          ),
          child: Row(
            children: <Widget>[
              Expanded(
                child: Text(
                  shown,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: T.monoText(p.text, size: 12.5),
                ),
              ),
              const SizedBox(width: 8),
              TechChipAction(
                label: _tokenVisible ? '隐藏' : '显示',
                onTap: () => setState(() => _tokenVisible = !_tokenVisible),
              ),
            ],
          ),
        ),
      ],
    );
  }

  /// 卡三 · 目标文件策略：跟随当前文档或锁定单个 .pen 文件。
  Widget _targetCard(AppState state) {
    final Pal p = Pal.of(context);
    final bool follow = state.mcp.followDocument;
    return TechSectionCard(
      title: '目标文件策略',
      tag: 'Pencil 工具落点',
      children: <Widget>[
        LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            final bool stacked = constraints.maxWidth < _inlineBreak;
            final Widget followOption = TechRadioOption(
              selected: follow,
              title: '跟随文档',
              subtitle: '跟随 Pen 当前文档',
              onTap: () => _setFollowDocument(state, true),
            );
            final Widget fixedOption = TechRadioOption(
              selected: !follow,
              title: '固定文件',
              subtitle: '固定 .pen 文件',
              onTap: () => _setFollowDocument(state, false),
            );
            if (stacked) {
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[followOption, const SizedBox(height: 10), fixedOption],
              );
            }
            return Row(
              children: <Widget>[
                Expanded(child: followOption),
                const SizedBox(width: 10),
                Expanded(child: fixedOption),
              ],
            );
          },
        ),
        LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            final bool stacked = constraints.maxWidth < _inlineBreak;
            final Widget fileField = TechField(
              label: '固定目标文件',
              controller: _targetCtrl,
              hint: 'D:/design/app.pen',
              mono: true,
              enabled: !follow,
              onChanged: (String value) => setState(() => state.mcp.targetFile = value),
            );
            final Widget pick = TechButton(
              label: '选择文件',
              icon: Icons.folder_open_rounded,
              variant: TechButtonVariant.tonal,
              height: 40,
              compact: true,
              onPressed: follow ? null : () => _pickTarget(state),
            );
            if (stacked) {
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[
                  fileField,
                  const SizedBox(height: 10),
                  Align(alignment: Alignment.centerRight, child: pick),
                ],
              );
            }
            return Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: <Widget>[
                Expanded(child: fileField),
                const SizedBox(width: 12),
                pick,
              ],
            );
          },
        ),
        Text(
          '固定后，代理会把所有接受 uri 的工具锁定到该文件。',
          style: T.small(p.textSub),
        ),
      ],
    );
  }

  /// 卡四 · 调用日志：时间 / 来源 / 请求 / 状态 / 耗时。
  Widget _logCard(AppState state) {
    final Pal p = Pal.of(context);
    final List<McpCall> calls = state.mcp.calls;
    return TechSectionCard(
      title: '调用日志',
      tag: '实时',
      children: <Widget>[
        TechLogPanel(
          height: 200,
          children: calls.isEmpty
              ? <Widget>[Text('还没有调用记录', style: T.small(p.textDim))]
              : <Widget>[for (final McpCall call in calls) _CallLogRow(call: call)],
        ),
        Wrap(
          spacing: 10,
          runSpacing: 8,
          children: <Widget>[
            TechButton(
              label: '清空日志',
              icon: Icons.delete_sweep_rounded,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: state.clearMcpLog,
            ),
            TechButton(
              label: '打开日志目录',
              icon: Icons.folder_open_rounded,
              variant: TechButtonVariant.text,
              height: 40,
              compact: true,
              onPressed: () => _openLogDirectory(),
            ),
          ],
        ),
      ],
    );
  }
}

/// 96 高的配置预览块（等宽五行）。
class _ConfigPreview extends StatelessWidget {
  const _ConfigPreview({required this.lines});

  final List<String> lines;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final TextStyle style = T.monoText(p.textSub, size: 11).copyWith(height: 1.15);
    // 高度跟着行数走：stdio 配置有 8 行，写死 96 会把 args 那行裁掉。
    final double height = (lines.length * 16.0) + 24;
    return Container(
      height: height,
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: p.panel,
        borderRadius: BorderRadius.circular(R.field),
        border: Border.all(color: p.strokeInput),
      ),
      child: SingleChildScrollView(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            for (int i = 0; i < lines.length; i++) ...<Widget>[
              if (i > 0) const SizedBox(height: 3),
              Text(
                lines[i],
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: style,
              ),
            ],
          ],
        ),
      ),
    );
  }
}

/// 一条调用记录：五列定宽，状态码按成功/失败上色。
class _CallLogRow extends StatelessWidget {
  const _CallLogRow({required this.call});

  final McpCall call;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final TextStyle dim = T.monoText(p.textSub, size: 11);
    return Row(
      children: <Widget>[
        SizedBox(
          width: 62,
          child: Text(call.time, maxLines: 1, overflow: TextOverflow.ellipsis, style: dim),
        ),
        const SizedBox(width: 12),
        SizedBox(
          width: 116,
          child: Text(call.remote, maxLines: 1, overflow: TextOverflow.ellipsis, style: dim),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Text(
            call.method,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: T.monoText(p.text, size: 11),
          ),
        ),
        const SizedBox(width: 12),
        SizedBox(
          width: 44,
          child: Text(
            call.status,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: T.monoText(
              call.ok ? p.purple : p.error,
              size: 11,
              weight: FontWeight.w700,
            ),
          ),
        ),
        const SizedBox(width: 12),
        SizedBox(
          width: 56,
          child: Text(call.duration, maxLines: 1, overflow: TextOverflow.ellipsis, style: dim),
        ),
      ],
    );
  }
}

/// 选择固定目标文件：本机没有文件选择依赖，用手填路径的对话框落盘。
class _TargetFileDialog extends StatefulWidget {
  const _TargetFileDialog({required this.initial});

  final String initial;

  @override
  State<_TargetFileDialog> createState() => _TargetFileDialogState();
}

class _TargetFileDialogState extends State<_TargetFileDialog> {
  late final TextEditingController _controller = TextEditingController(text: widget.initial);

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return AlertDialog(
      title: Text('固定 .pen 文件', style: T.dialogTitle(p.text)),
      content: SizedBox(
        width: 420,
        child: TechField(
          label: '文件绝对路径',
          controller: _controller,
          hint: 'D:/design/app.pen',
          mono: true,
          onSubmitted: (String value) => Navigator.of(context).pop(value),
        ),
      ),
      actions: <Widget>[
        TechButton(
          label: '取消',
          variant: TechButtonVariant.text,
          height: 40,
          onPressed: () => Navigator.of(context).pop(),
        ),
        TechButton(
          label: '确定',
          variant: TechButtonVariant.filled,
          height: 40,
          onPressed: () => Navigator.of(context).pop(_controller.text),
        ),
      ],
    );
  }
}