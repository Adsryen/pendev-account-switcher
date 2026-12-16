import 'dart:async';

import 'package:flutter/material.dart';

import '../api/pen_service.dart';
import '../shell/tray_bridge.dart';
import '../models/account.dart';
import 'ui_preferences.dart';

/// 侧栏可切换的页面。
enum AppSection { accounts, gateway, mcp, registration, settings, components }

/// 模拟网关的界面状态。
class GatewayState {
  bool running = false;
  bool autoStart = false;
  bool takenOver = false;
  bool busy = false;
  String api = 'openai-responses';
  String baseUrl = 'https://api.example.com/v1';
  String key = '';
  String model = 'gpt-5-codex';
  String port = '18777';
  String token = 'PDG-8F21C4A90B7D5E63F0A1B7C3';
  String statusLine = '网关已停止';
  List<String> models = <String>['gpt-5-codex', 'gpt-5', 'claude-4-sonnet'];
  String takeoverNote = '未接管 · 接管前会自动备份当前配置';
}

/// MCP 调用记录。
class McpCall {
  const McpCall(this.time, this.remote, this.method, this.status, this.duration, {required this.ok});

  final String time;
  final String remote;
  final String method;
  final String status;
  final String duration;
  final bool ok;
}

/// MCP 代理的界面状态。
class McpState {
  bool running = false;
  bool listenAll = true;
  bool autoStart = false;
  bool busy = false;
  bool followDocument = true;
  String port = '17834';
  String clientAddress = 'http://192.168.0.134:17834/mcp';
  String token = '9C10715754093C28975F28E5ECA262F9F5C4ECE36137E296C4541022EA174EF8';
  String targetFile = '';
  // Pen 官方 MCP 程序（stdio）：本机配置就是指向这个 exe。
  String command = '';
  List<String> args = <String>[];
  String statusLine = '运行中 · 127.0.0.1:17834';
  final List<McpCall> calls = <McpCall>[
    const McpCall('14:41:02', '127.0.0.1', 'POST /mcp', '200', '38 ms', ok: true),
    const McpCall('14:41:05', '192.168.0.134', 'POST /mcp', '200', '61 ms', ok: true),
    const McpCall('14:36:44', '47.108.74.231', 'POST /mcp', '403', '1 ms', ok: false),
    const McpCall('14:36:47', '47.108.74.231', 'POST /mcp', '403', '1 ms', ok: false),
    const McpCall('14:30:11', '192.168.0.134', 'POST /mcp', '200', '142 ms', ok: true),
  ];
}

/// 自动注册的界面状态。
class RegisterState {
  bool headless = true;
  bool running = false;
  bool detecting = false;
  int count = 3;
  int completed = 0;
  double progress = 0;
  String apiUrl = 'https://mail.example.com/api';
  String adminKey = '';
  String sitePassword = '';
  String domain = 'example.invalid';
  String displayName = 'Nova Chen';
  String password = 'Kx7-Rt2m-Qv9p';
  String? currentEmail;
  String statusLine = '尚未开始';
  final List<String> domains = <String>['example.invalid', 'mail.example.invalid', 'temp.example.invalid'];
}

/// 版本更新的界面状态。
class UpdateState {
  String current = '';
  String kind = 'portable';
  String? latest;
  bool hasUpdate = false;
  String? portableUrl;
  String? installerUrl;
  String? releaseUrl;

  /// idle / checking / downloading / installing / failed
  String stage = 'idle';
  String message = '尚未检查更新。';
  int progress = 0;
  String? error;

  bool get busy => stage == 'downloading' || stage == 'installing';
  bool get checking => stage == 'checking';

  /// 安装版：确认后走 MSI；否则走便携替换。
  bool get installed => kind == 'installed';

  /// 安装方式：决定确认更新后走 MSI 还是解压替换。
  String get kindLabel => kind == 'installed' ? '安装版' : '便携版';
}

/// WebDAV 同步的界面状态。
class SyncState {
  bool enabled = true;
  bool autoSync = true;
  bool running = false;
  String direction = '双向合并';
  String conflict = '两边都保留';
  int interval = 15;
  String server = 'https://dav.example.com/remote.php/dav/files/me';
  String user = 'adsryen';
  String password = '';
  String directory = 'pendev-account-switcher';
  String passphrase = '';
  String lastSync = '今天 14:32';
  String result = '上次同步：上传 2 项，下载 1 项，冲突 0 项';
  final List<LogEntry> log = <LogEntry>[
    const LogEntry('14:32:01', '连接正常，开始比对数据。'),
    const LogEntry('14:32:02', '槽位「工作账号」只有元数据不同：采用远端版本。'),
    const LogEntry('14:32:03', '已上传 1886 字节到远端。'),
    const LogEntry('14:32:04', '槽位「测试账号」本机没有会话文件，采用远端版本。'),
    const LogEntry('14:32:04', '同步完成：上传 2 项，下载 1 项，冲突 0 项'),
  ];
}

/// 全局界面状态。真实程序里这些数据来自 C# 侧服务，这里先用同构的演示数据把
/// 交互与布局跑通，接服务时只要把方法体换成 IPC 调用即可。
class AppState extends ChangeNotifier {
  AppState() {
    _recomputeStates();
  }

  /// 离线（没连服务）时兜底显示的产品版本；连上服务后以服务回报的版本为准。
  static const String version = 'v0.1.6';
  static const String build = 'r24';

  /// 服务回报的版本，连上后填。
  String? serviceVersion;

  /// 界面统一用这个显示版本：服务在就用服务版本，否则用内置常量。
  String get displayVersion => serviceVersion == null ? version : 'v$serviceVersion';

  AppSection section = AppSection.accounts;
  ThemeMode themeMode = UiPreferences.readThemeMode() ?? ThemeMode.dark;

  /// 主题单独走一个 ValueNotifier：切主题只重建 MaterialApp，不牵动整棵树。
  final ValueNotifier<ThemeMode> themeModeListenable =
      ValueNotifier<ThemeMode>(UiPreferences.readThemeMode() ?? ThemeMode.dark);
  bool penRunning = false;
  bool autoSwitch = true;
  String search = '';

  final GatewayState gateway = GatewayState();
  final McpState mcp = McpState();
  final RegisterState register = RegisterState();
  final SyncState sync = SyncState();
  final UpdateState update = UpdateState();

  final List<LogEntry> gatewayLog = <LogEntry>[
    const LogEntry('14:02:11', '网关已停止'),
    const LogEntry('14:03:20', '启动网关 · 监听 127.0.0.1:18777'),
    const LogEntry('14:03:21', '接管成功：models.json 与 agent-auth 已指向本机网关'),
    const LogEntry('14:05:42', 'POST /v1/responses 200 · 1240 ms · 上游 api.example.com'),
  ];

  final List<LogEntry> registerLog = <LogEntry>[
    const LogEntry('14:21:02', '正在创建临时邮箱'),
    const LogEntry('14:21:04', '邮箱已创建：zt3k9d@example.invalid'),
    const LogEntry('14:21:06', '设备码已创建，正在后台启动 Chrome。'),
    const LogEntry('14:21:31', '已收到登录邮件，正在确认登录方式。'),
    const LogEntry('14:21:38', '登录链接已生效。'),
    const LogEntry('14:21:52', '正在填写姓名并设置账号密码'),
    const LogEntry('14:22:10', '第 1 / 3 个账号已保存。'),
  ];

  List<AccountSlot> accounts = <AccountSlot>[
    const AccountSlot(
      id: 'work',
      name: '工作账号',
      email: 'work@example.invalid',
      quotaLabel: 'MCP 活跃日',
      used: 18,
      limit: 20,
      note: '昨天 21:40 切换',
      state: AccountState.active,
    ),
    const AccountSlot(
      id: 'personal',
      name: '个人账号',
      email: 'personal@example.invalid',
      quotaLabel: 'MCP 活跃日',
      used: 6,
      limit: 20,
      note: '12 分钟前用过',
    ),
    const AccountSlot(
      id: 'test',
      name: '测试账号',
      email: 'test@example.invalid',
      quotaLabel: 'MCP 活跃 3 天',
      note: '3 天前用过',
    ),
    const AccountSlot(
      id: 'demo',
      name: '客户演示',
      email: 'demo@example.invalid',
      quotaLabel: 'MCP 活跃日',
      used: 11,
      limit: 20,
      note: '上周用于演示',
    ),
    const AccountSlot(
      id: 'backup',
      name: '备用配置',
      quotaLabel: 'MCP 用量',
      note: '登录后可记录会话',
      state: AccountState.localOnly,
    ),
    const AccountSlot(
      id: 'staging',
      name: '临时环境',
      email: 'staging@example.invalid',
      quotaLabel: 'MCP 用量',
      note: '验证完即可删除',
      state: AccountState.localOnly,
    ),
  ];

  String? _activeId = 'work';
  String? _previousId = 'personal';

  /// 本地服务桥接。连上时账号数据来自真实账号库，连不上就退回演示数据。
  final PenServiceClient service = PenServiceClient();
  bool serviceConnected = false;
  bool _disposed = false;
  String serviceNote = '演示数据';

  /// 注册是服务端的后台任务，轮询必须挂在状态层：注册页被切走后
  /// 页面自己的定时器会一起注销，账号库就再也看不到新账号了。
  Timer? _registrationPoll;
  bool _registrationReading = false;
  bool _mcpAutoStartPolling = false;

  /// 当前账号额度的定时刷新：只刷 active 一个，不连带其它账号。
  Timer? _usagePoll;
  bool _usageRefreshing = false;
  bool _usageAllLoaded = false;
  bool _switching = false;
  String? _autoSwitchAttemptedFor;

  /// 最近一次额度刷新的时间与状态提示。
  DateTime? lastUsageRefresh;
  String? switchError;
  String autoSwitchNote = '';

  /// 探测握手文件并拉一次真实快照；服务没起来会尝试自己拉起。
  Future<void> connectService() async {
    if (!await service.ensureService()) {
      serviceConnected = false;
      serviceNote = '未连接本地服务 · 演示数据';
      notifyListeners();
      return;
    }
    _usageAllLoaded = false;
    await refreshFromService();
  }

  /// 从服务重读账号库；失败时只改状态提示，不打断界面。
  Future<void> refreshFromService() async {
    final ServiceSnapshot? snapshot = await service.snapshot();
    if (snapshot == null) {
      serviceConnected = false;
      serviceNote = '本地服务无响应';
      _usagePoll?.cancel();
      _usagePoll = null;
      notifyListeners();
      return;
    }
    serviceConnected = true;
    serviceVersion = snapshot.version;
    serviceNote = '本地服务 · v${snapshot.version}';
    penRunning = snapshot.penRunning;
    autoSwitch = snapshot.autoSwitch;
    if (_activeId != snapshot.activeId) {
      _autoSwitchAttemptedFor = null;
      autoSwitchNote = '';
    }
    _activeId = snapshot.activeId;
    _previousId = snapshot.previousId;
    // 重读账号库会重建槽位，先把上一次的额度缓存带上，避免卡片瞬间变回「—」。
    final Map<String, AccountSlot> cached = <String, AccountSlot>{
      for (final AccountSlot slot in accounts) slot.id: slot,
    };
    accounts = snapshot.accounts
        .map((ServiceAccount account) => _toSlot(account, cached[account.id]))
        .toList(growable: false);
    notifyListeners();
    _ensureUsagePolling();
    // 首次连上把全部账号刷一遍；之后只定时刷当前账号，不反复打全部。
    if (!_usageAllLoaded) {
      _usageAllLoaded = true;
      unawaited(_applyUsage());
    } else {
      unawaited(refreshCurrentUsage());
    }
    unawaited(_hydrateRuntime());
    unawaited(_pushTray());
  }

  /// 拉一次网关 / MCP 的真实状态并写入界面模型。
  Future<void> _hydrateRuntime() async {
    final GatewayStatus? g = await service.gateway();
    if (g != null) _applyGateway(g);
    final McpStatus? m = await service.mcp();
    if (m != null) _applyMcp(m);
    if (m != null && m.autoStart && !m.running) unawaited(_pollMcpAutoStart());
    final HandoffStatus? handoff = await service.handoff();
    if (handoff != null) _applyHandoff(handoff);
    final SyncStatus? s = await service.sync();
    if (s != null) _applySync(s);
    final UpdateStatus? u = await service.update();
    // 下载/安装途中别被后台刷新覆盖成旧状态。
    if (u != null && !update.busy && !update.checking) _applyUpdateStatus(u);
    final ({RegistrationConfigView config, RegistrationStatus state})? reg = await service.registration();
    if (reg != null) {
      _applyRegistrationConfig(reg.config);
      _applyRegistrationStatus(reg.state);
    }
    notifyListeners();
  }

  Future<void> _refreshMcpStatus() async {
    final McpStatus? status = await service.mcp();
    if (status == null) return;
    _applyMcp(status);
    if (status.autoStart && !status.running) unawaited(_pollMcpAutoStart());
    notifyListeners();
  }

  /// 服务刚启动时自启代理在后台进行，界面这边多跟几秒，别把「正在启动」显示成「已停止」。
  Future<void> _pollMcpAutoStart() async {
    if (_mcpAutoStartPolling) return;
    _mcpAutoStartPolling = true;
    try
    {
      for (int i = 0; i < 6; i++)
      {
        await Future<void>.delayed(const Duration(milliseconds: 700));
        if (_disposed || !serviceConnected) return;
        if (mcp.running || !mcp.autoStart) return;
        final McpStatus? status = await service.mcp();
        if (status == null) return;
        _applyMcp(status);
        notifyListeners();
        if (status.running) return;
      }
    }
    finally
    {
      _mcpAutoStartPolling = false;
    }
  }

  void _applyRegistrationConfig(RegistrationConfigView config) {
    if (config.apiBase.isNotEmpty && register.apiUrl != config.apiBase) register.apiUrl = config.apiBase;
    if (config.domain != null && config.domain!.isNotEmpty) register.domain = config.domain!;
    register.headless = config.headless;
    if (config.accountCount > 0) register.count = config.accountCount;
  }

  void _applyRegistrationStatus(RegistrationStatus status) {
    register.running = status.running;
    if (status.stage.isNotEmpty) register.statusLine = status.stage;
    if (status.total > 0) register.count = status.total;
    register.completed = status.completed;
    register.progress = status.total > 0 ? status.completed / status.total : 0;
    if (status.currentEmail != null) register.currentEmail = status.currentEmail;
    registerLog
      ..clear()
      ..addAll(status.log.map(_parseLogLine));
    // 批次结束时服务端会回一句入库核对结果，比阶段文案更有用。
    if (!status.running && status.result != null && status.result!.isNotEmpty) register.statusLine = status.result!;
    if (status.error != null && status.error!.isNotEmpty) register.statusLine = '失败：${status.error}';
    _syncRegistrationPolling();
  }

  /// 只要服务端还在跑批量注册就保持轮询，停下来就注销。
  void _syncRegistrationPolling() {
    if (!serviceConnected || !register.running) {
      _registrationPoll?.cancel();
      _registrationPoll = null;
      return;
    }
    _registrationPoll ??= Timer.periodic(const Duration(seconds: 2), (_) {
      unawaited(refreshRegistration());
    });
  }

  /// 服务端日志行是 "HH:mm:ss  内容"，拆成界面的 [LogEntry]。
  static LogEntry _parseLogLine(String line) {
    final int split = line.indexOf('  ');
    if (split == 10) return LogEntry(line.substring(0, 8), line.substring(10));
    return LogEntry(_clock(), line);
  }

  static String _clock() {
    final DateTime now = DateTime.now();
    String two(int v) => v.toString().padLeft(2, '0');
    return '${two(now.hour)}:${two(now.minute)}:${two(now.second)}';
  }

  /// 注册进行中由状态层的定时器调用，拉最新阶段与日志。
  /// 每成功一个账号，服务端已经把它写进了账号库；这里同步把账号库重读一遍，
  /// 否则账号库页停在注册前的快照，看起来就像「注册完成却没有入库」。
  Future<void> refreshRegistration() async {
    if (!serviceConnected || _registrationReading) return;
    _registrationReading = true;
    try {
      final int savedBefore = register.completed;
      final bool wasRunning = register.running;
      final ({RegistrationConfigView config, RegistrationStatus state})? r = await service.registration();
      if (r == null) return;
      _applyRegistrationStatus(r.state);
      final bool savedMore = register.completed > savedBefore;
      final bool finished = wasRunning && !register.running;
      if (savedMore || finished) {
        await refreshFromService();
        return;
      }
      notifyListeners();
    } finally {
      _registrationReading = false;
    }
  }

  void _applyHandoff(HandoffStatus status) {
    gateway.takenOver = status.takenOver;
    gateway.takeoverNote = status.takenOver
        ? '已接管 · 指向本机网关（${status.providerId ?? 'Pen 内置 agent'}）'
        : (status.detail ?? '未接管 · 接管前会自动备份当前配置');
  }

  void _applySync(SyncStatus status) {
    sync.enabled = status.enabled;
    if (status.serverUrl != null && status.serverUrl!.isNotEmpty) sync.server = status.serverUrl!;
    if (status.userName != null) sync.user = status.userName!;
    if (status.remoteDirectory.isNotEmpty) sync.directory = status.remoteDirectory;
    sync.interval = status.intervalMinutes;
    sync.autoSync = status.autoSync;
    sync.direction = const <String>['双向合并', '只上传本机', '只下载远端'][status.direction.clamp(0, 2)];
    sync.conflict = const <String>['两边都保留', '以本机为准', '以远端为准'][status.policy.clamp(0, 2)];
    if (status.lastSyncUtc != null) {
      final DateTime? at = DateTime.tryParse(status.lastSyncUtc!);
      if (at != null) {
        final DateTime local = at.toLocal();
        sync.lastSync =
            '今天 ${local.hour.toString().padLeft(2, '0')}:${local.minute.toString().padLeft(2, '0')}';
      }
    }
  }

  /// 把界面上的同步字段打包成请求体；空口令不发送，避免把已存的密码/口令清掉。
  Map<String, Object?> syncBody() {
    final Map<String, Object?> body = <String, Object?>{
      'enabled': sync.enabled,
      'serverUrl': sync.server,
      'userName': sync.user,
      'remoteDirectory': sync.directory,
      'direction': const <String>['双向合并', '只上传本机', '只下载远端'].indexOf(sync.direction).clamp(0, 2),
      'policy': const <String>['两边都保留', '以本机为准', '以远端为准'].indexOf(sync.conflict).clamp(0, 2),
      'autoSync': sync.autoSync,
      'intervalMinutes': sync.interval,
    };
    if (sync.password.isNotEmpty) body['password'] = sync.password;
    if (sync.passphrase.isNotEmpty) body['passphrase'] = sync.passphrase;
    return body;
  }

  void _applyGateway(GatewayStatus status) {
    gateway.running = status.running;
    gateway.port = '${status.port}';
    gateway.api = status.api.isEmpty ? gateway.api : status.api;
    if (status.baseUrl != null) gateway.baseUrl = status.baseUrl!;
    if (status.model != null) gateway.model = status.model!;
    if (status.token != null) gateway.token = status.token!;
    gateway.autoStart = status.autoStart;
    gateway.statusLine = status.running ? '网关运行中 · ${status.endpoint}' : '网关已停止';
  }

  void _applyMcp(McpStatus status) {
    mcp.running = status.running;
    mcp.listenAll = status.listenAll;
    mcp.port = '${status.port}';
    mcp.autoStart = status.autoStart;
    if (status.clientAddress != null) mcp.clientAddress = status.clientAddress!;
    if (status.token != null) mcp.token = status.token!;
    if (status.targetFile != null) mcp.targetFile = status.targetFile!;
    if (status.command != null) mcp.command = status.command!;
    if (status.args.isNotEmpty) mcp.args = status.args;
    mcp.statusLine = status.running ? '运行中 · ${status.endpoint}' : '已停止';
  }

  /// 把「当前账号 + MCP 剩余天数」推给托盘，并塞入可快速切换的账号列表。
  Future<void> _pushTray() async {
    final AccountSlot? active = activeAccount;
    if (active == null) {
      await TrayBridge.update(tooltip: 'Pen 账号切换器', accounts: const <TrayAccountEntry>[]);
      return;
    }
    final int? remain = active.hasQuota ? (active.limit ?? 0) - (active.used ?? 0) : null;
    final String tooltip = remain == null
        ? '${active.name} · MCP 额度未知'
        : '${active.name} · MCP 剩余 $remain 天';
    final List<TrayAccountEntry> items = accounts
        .where((AccountSlot a) => a.hasSession)
        .map((AccountSlot a) {
      final int? left = a.hasQuota ? (a.limit ?? 0) - (a.used ?? 0) : null;
      final String label = left == null ? a.name : '${a.name} · 剩 $left 天';
      return TrayAccountEntry(
        id: a.id,
        label: a.state == AccountState.active ? '● $label' : label,
        active: a.state == AccountState.active,
      );
    }).toList(growable: false);
    await TrayBridge.update(tooltip: tooltip, accounts: items);
  }

  /// 托盘菜单选中的账号：走与界面一致的切号路径。
  Future<void> switchFromTray(String id) async {
    if (id == _activeId) return;
    await switchTo(id);
  }

  /// 拉一次额度并合并到当前账号列表（仅首次连接时用，平时只刷当前账号）。
  Future<void> _applyUsage() async {
    final Map<String, UsageInfo>? usage = await service.usage();
    if (usage == null) return;
    _mergeUsageMap(usage);
    lastUsageRefresh = DateTime.now();
    notifyListeners();
    // 额度回来后托盘提示才有「剩余 N 天」，这里补推一次。
    unawaited(_pushTray());
    await _evaluateAutoSwitch();
  }

  /// 定时刷新当前账号的额度：只查 active 这一个账号。
  Future<void> refreshCurrentUsage() async {
    if (!serviceConnected || _usageRefreshing) return;
    final String? id = _activeId;
    if (id == null || id.isEmpty) return;
    _usageRefreshing = true;
    try {
      final Map<String, UsageInfo>? usage = await service.accountUsage(id);
      if (usage == null) return;
      _mergeUsageMap(usage);
      lastUsageRefresh = DateTime.now();
      notifyListeners();
      unawaited(_pushTray());
      await _evaluateAutoSwitch();
    } finally {
      _usageRefreshing = false;
    }
  }

  void _mergeUsageMap(Map<String, UsageInfo> usage) {
    accounts = accounts.map((AccountSlot slot) {
      final UsageInfo? info = usage[slot.id];
      if (info == null || !info.hasQuota) return slot;
      return slot.copyWith(
        used: info.used,
        limit: info.limit,
        resetAt: info.resetAt,
        quotaLabel: 'MCP 活跃日',
      );
    }).toList(growable: false);
  }

  /// 定时器挂在状态层，切页面、收进托盘都继续刷；断开服务就注销。
  void _ensureUsagePolling() {
    if (!serviceConnected) {
      _usagePoll?.cancel();
      _usagePoll = null;
      return;
    }
    _usagePoll ??= Timer.periodic(const Duration(seconds: 60), (_) {
      unawaited(refreshCurrentUsage());
    });
  }

  static AccountSlot _toSlot(ServiceAccount account, [AccountSlot? previous]) {
    final AccountState state = switch (account.state) {
      'active' => AccountState.active,
      'previous' => AccountState.previous,
      'recorded' => AccountState.recorded,
      _ => AccountState.localOnly,
    };
    return AccountSlot(
      id: account.id,
      name: account.name,
      email: account.email,
      quotaLabel: previous?.quotaLabel ?? 'MCP 用量',
      used: previous?.used,
      limit: previous?.limit,
      resetAt: previous?.resetAt,
      note: account.hasPassword ? '已保存登录密码' : (account.hasSession ? '已记录会话' : '尚未记录登录'),
      state: state,
    );
  }

  String? get activeId => _activeId;
  String? get previousId => _previousId;
  bool get switching => _switching;

  AccountSlot? get activeAccount {
    for (final AccountSlot slot in accounts) {
      if (slot.id == _activeId) return slot;
    }
    return accounts.isEmpty ? null : accounts.first;
  }

  List<AccountSlot> get visibleAccounts {
    final String q = search.trim().toLowerCase();
    if (q.isEmpty) return accounts;
    return accounts
        .where((AccountSlot a) =>
            a.name.toLowerCase().contains(q) || (a.email ?? '').toLowerCase().contains(q))
        .toList(growable: false);
  }

  int get recordedCount => accounts.where((AccountSlot a) => a.hasSession).length;

  void _recomputeStates() {
    accounts = accounts.map((AccountSlot a) {
      final AccountState state = a.id == _activeId
          ? AccountState.active
          : a.id == _previousId
              ? AccountState.previous
              : a.hasSession
                  ? AccountState.recorded
                  : AccountState.localOnly;
      return a.copyWith(state: state);
    }).toList();
  }

  // ── 通用 ────────────────────────────────────────────────────────────────

  void go(AppSection next) {
    if (section == next) return;
    section = next;
    // 切回账号库时重读一次：注册、同步、切号都可能在这之外改过账号库。
    if (next == AppSection.accounts && serviceConnected) {
      unawaited(refreshFromService());
    }
    if (next == AppSection.mcp && serviceConnected) {
      unawaited(_refreshMcpStatus());
    }
    notifyListeners();
  }

  /// 页面直接改了可变模型字段（例如网关地址）后主动刷新。
  void notify() => notifyListeners();

  void setThemeMode(ThemeMode mode) {
    themeMode = mode;
    themeModeListenable.value = mode;
    // 记住选择：下次启动直接用它，不再回到默认深色。
    UiPreferences.writeThemeMode(mode);
    notifyListeners();
  }

  void setSearch(String value) {
    search = value;
    notifyListeners();
  }

  Future<void> setAutoSwitch(bool value) async {
    autoSwitch = value;
    _autoSwitchAttemptedFor = null;
    autoSwitchNote = value ? '已开启：当前账号用满后自动切到还有额度的账号' : '';
    notifyListeners();
    if (!serviceConnected) return;
    final ({bool ok, String? error}) result = await service.saveAutoSwitch(value);
    if (!result.ok) {
      autoSwitch = !value;
      autoSwitchNote = '自动切换开关保存失败：${result.error ?? '本地服务无响应'}';
      notifyListeners();
      return;
    }
    if (value) await _evaluateAutoSwitch();
  }

  // ── 账号库 ──────────────────────────────────────────────────────────────

  String _now() {
    final DateTime n = DateTime.now();
    String two(int v) => v.toString().padLeft(2, '0');
    return '${two(n.hour)}:${two(n.minute)}:${two(n.second)}';
  }

  /// 切换账号：服务模式下必须等账号库真正切完才算成功。
  /// 失败时保留原当前账号并记录原因，不能先改本地状态假装切了。
  Future<bool> switchTo(String id) async {
    if (id == _activeId) return true;
    if (_switching) return false;
    if (serviceConnected) {
      _switching = true;
      switchError = null;
      try {
        final ({bool ok, String? error}) result = await service.switchTo(id);
        if (!result.ok) {
          switchError = result.error ?? '本地服务无响应';
          notifyListeners();
          return false;
        }
        await refreshFromService();
        return true;
      } finally {
        _switching = false;
      }
    }
    _previousId = _activeId;
    _activeId = id;
    _recomputeStates();
    notifyListeners();
    return true;
  }

  /// 候选账号排序：还有剩余额度、已用天数小于上限的优先；
  /// 其中重置日期越近越靠前（快重置的先用，别等它重置把额度浪费掉）；
  /// 没有重置时间的排后面，再按剩余天数多、已用天数少排序。
  int compareSwitchCandidates(AccountSlot a, AccountSlot b) {
    final DateTime? ra = a.resetAt;
    final DateTime? rb = b.resetAt;
    if (ra != null && rb != null) {
      final int c = ra.compareTo(rb);
      if (c != 0) return c;
    } else if (ra != null) {
      return -1;
    } else if (rb != null) {
      return 1;
    }
    if (a.remainingQuota != b.remainingQuota) return b.remainingQuota.compareTo(a.remainingQuota);
    return (a.used ?? 0).compareTo(b.used ?? 0);
  }

  /// 只有当前账号彻底用满（剩余额度为 0）才允许自动切换。
  /// 还有任何剩余额度（包括剩余 50% 以上）都不切换、也不弹确认框。
  bool shouldAutoSwitch(AccountSlot active) => autoSwitch && active.isExhausted;

  /// 当前账号用满后要切到哪个账号；没有可用账号返回 null。
  AccountSlot? pickAutoSwitchTarget([AccountSlot? current]) {
    final AccountSlot? active = current ?? activeAccount;
    final List<AccountSlot> candidates = accounts
        .where((AccountSlot a) =>
            a.id != (active?.id ?? _activeId) &&
            a.hasSession &&
            a.hasQuota &&
            a.hasRemainingQuota)
        .toList(growable: false);
    if (candidates.isEmpty) return null;
    candidates.sort(compareSwitchCandidates);
    return candidates.first;
  }

  /// 当前账号还有剩余额度的切换候选（账号库切换对话框按推荐顺序展示）。
  List<AccountSlot> switchCandidates() {
    final List<AccountSlot> candidates =
        accounts.where((AccountSlot a) => a.id != _activeId).toList(growable: false);
    candidates.sort((AccountSlot a, AccountSlot b) {
      // 有会话且还有额度的排前面，其余保持账号库原顺序。
      final bool aUsable = a.hasSession && a.hasRemainingQuota;
      final bool bUsable = b.hasSession && b.hasRemainingQuota;
      if (aUsable != bUsable) return aUsable ? -1 : 1;
      if (aUsable && bUsable) return compareSwitchCandidates(a, b);
      return 0;
    });
    return candidates;
  }

  Future<void> _evaluateAutoSwitch() async {
    if (!autoSwitch || !serviceConnected || _switching) return;
    final AccountSlot? active = activeAccount;
    if (active == null) return;
    if (!shouldAutoSwitch(active)) {
      _autoSwitchAttemptedFor = null;
      // 当前账号又恢复可用（或原本就还有额度）时，清掉上一轮「已切换」提示，
      // 否则会像在催用户切账号。
      if (autoSwitchNote.isNotEmpty) {
        autoSwitchNote = '';
        notifyListeners();
      }
      return;
    }
    if (_autoSwitchAttemptedFor == active.id) return;
    if (register.running) return;
    final AccountSlot? target = pickAutoSwitchTarget(active);
    if (target == null) {
      _autoSwitchAttemptedFor = active.id;
      autoSwitchNote = '当前账号额度已用满，但没有可切换的账号。';
      notifyListeners();
      return;
    }
    _autoSwitchAttemptedFor = active.id;
    autoSwitchNote = '当前账号额度已用满，正在自动切换到 ${target.name}…';
    notifyListeners();
    final bool ok = await switchTo(target.id);
    if (ok) {
      autoSwitchNote = '上一个账号额度已用满，已自动切换到 ${target.name}。';
    } else {
      autoSwitchNote = '自动切换失败：${switchError ?? '请稍后重试'}';
    }
    notifyListeners();
  }

  Future<void> recordCurrent() async {
    if (serviceConnected && await service.recordCurrent()) {
      await refreshFromService();
      return;
    }
    final AccountSlot? active = activeAccount;
    if (active == null) return;
    final int index = accounts.indexOf(active);
    accounts[index] = active.copyWith(
      email: active.email ?? '${active.id}@example.invalid',
      note: '刚刚记录',
      quotaLabel: active.quotaLabel,
    );
    _recomputeStates();
    notifyListeners();
  }

  bool createAccount(String name) {
    final String trimmed = name.trim();
    if (trimmed.isEmpty) return false;
    final String id = 'slot-${DateTime.now().microsecondsSinceEpoch}';
    accounts = <AccountSlot>[
      ...accounts,
      AccountSlot(id: id, name: trimmed, quotaLabel: 'MCP 用量', note: '尚未记录登录', state: AccountState.localOnly),
    ];
    _recomputeStates();
    notifyListeners();
    return true;
  }

  Future<bool> renameAccount(String id, String name) async {
    final String trimmed = name.trim();
    if (trimmed.isEmpty) return false;
    if (serviceConnected && await service.rename(id, trimmed)) {
      await refreshFromService();
      return true;
    }
    accounts = accounts
        .map((AccountSlot a) => a.id == id ? a.copyWith(name: trimmed) : a)
        .toList(growable: false);
    _recomputeStates();
    notifyListeners();
    return true;
  }

  Future<bool> deleteAccount(String id) async {
    if (id == _activeId) return false;
    if (serviceConnected && await service.delete(id)) {
      await refreshFromService();
      return true;
    }
    accounts = accounts.where((AccountSlot a) => a.id != id).toList(growable: false);
    if (_previousId == id) _previousId = null;
    _recomputeStates();
    notifyListeners();
    return true;
  }

  // ── 账号凭据与导入导出 ──────────────────────────────────────────────────

  Future<({AccountCredential? credential, String? error})> loadCredential(String id) async {
    if (!serviceConnected) return (credential: null, error: '未连接本地服务');
    return service.credential(id);
  }

  Future<({bool ok, String? error})> saveAccountPassword(String id, String? password) async {
    if (!serviceConnected) return (ok: false, error: '未连接本地服务');
    final ({bool ok, String? error}) result = await service.savePassword(id, password);
    if (result.ok) await refreshFromService();
    return result;
  }

  Future<({String? content, String? fileName, int slots, bool keysDropped, String? error})> exportAccountConfig(
      {List<String>? ids, String? passphrase}) async {
    if (!serviceConnected) {
      return (content: null, fileName: null, slots: 0, keysDropped: false, error: '未连接本地服务');
    }
    return service.exportAccounts(ids: ids, passphrase: passphrase);
  }

  Future<({bool ok, String message})> importAccountConfig(String content, {String? passphrase}) async {
    if (!serviceConnected) return (ok: false, message: '未连接本地服务');
    final ({bool ok, int added, int updated, String summary, String? error}) result =
        await service.importAccounts(content, passphrase: passphrase);
    if (!result.ok) return (ok: false, message: result.error ?? '导入失败');
    await refreshFromService();
    return (ok: true, message: result.summary);
  }

  Future<({bool ok, bool canceled, String message})> exportAccountConfigFile(
      {List<String>? ids, String? passphrase}) async {
    if (!serviceConnected) return (ok: false, canceled: false, message: '未连接本地服务');
    final ({bool ok, bool canceled, String? path, String? fileName, int slots, bool keysDropped, String? error}) result =
        await service.exportAccountsToFile(ids: ids, passphrase: passphrase);
    if (result.canceled) return (ok: false, canceled: true, message: '已取消导出。');
    if (!result.ok) return (ok: false, canceled: false, message: result.error ?? '导出失败');
    String message = '已导出 ${result.slots} 个账号到 ${result.fileName ?? result.path ?? '文件'}。';
    if (result.keysDropped) message += '开发者密钥未导出，需要重新录入。';
    return (ok: true, canceled: false, message: message);
  }

  Future<({bool ok, bool canceled, String message})> importAccountConfigFile({String? passphrase}) async {
    if (!serviceConnected) return (ok: false, canceled: false, message: '未连接本地服务');
    final ({bool ok, bool canceled, int added, int updated, String summary, String? error}) result =
        await service.importAccountsFromFile(passphrase: passphrase);
    if (result.canceled) return (ok: false, canceled: true, message: '已取消导入。');
    if (!result.ok) return (ok: false, canceled: false, message: result.error ?? '导入失败');
    await refreshFromService();
    return (ok: true, canceled: false, message: result.summary);
  }

  void refreshUsage() {
    // 演示：把每条额度在 ±1 内轻微抖动，模拟刷新结果。
    accounts = accounts.map((AccountSlot a) {
      if (a.used == null) return a;
      final int next = (a.used! + (DateTime.now().microsecond % 3) - 1).clamp(0, a.limit ?? 20);
      return a.copyWith(used: next);
    }).toList(growable: false);
    _recomputeStates();
    notifyListeners();
  }

  // ── 模拟网关 ────────────────────────────────────────────────────────────

  Future<void> toggleGateway() async {
    if (gateway.busy) return;
    if (serviceConnected) {
      gateway.busy = true;
      gateway.statusLine = gateway.running ? '正在停止…' : '正在启动…';
      notifyListeners();
      final GatewayStatus? status = gateway.running
          ? await service.stopGateway()
          : await service.startGateway(
              port: int.tryParse(gateway.port),
              api: gateway.api,
              baseUrl: gateway.baseUrl,
              model: gateway.model,
              autoStart: gateway.autoStart,
            );
      gateway.busy = false;
      if (status != null) {
        _applyGateway(status);
        gatewayLog.add(LogEntry(_now(), gateway.running ? '网关已启动 · ${status.endpoint}' : '网关已停止'));
      } else {
        gateway.statusLine = '操作失败：本地服务无响应';
      }
      notifyListeners();
      return;
    }
    gateway.busy = true;
    gateway.statusLine = gateway.running ? '正在停止…' : '正在启动…';
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 500));
    gateway.running = !gateway.running;
    gateway.busy = false;
    gateway.statusLine = gateway.running ? '网关运行中 · 127.0.0.1:${gateway.port}' : '网关已停止';
    gatewayLog.add(LogEntry(_now(), gateway.running ? '启动网关 · 监听 127.0.0.1:${gateway.port}' : '网关已停止'));
    notifyListeners();
  }

  void rotateGatewayToken() {
    if (serviceConnected) {
      unawaited(() async {
        final GatewayStatus? status = await service.rotateGatewayToken();
        if (status == null) return;
        _applyGateway(status);
        gatewayLog.add(LogEntry(_now(), '已生成新的网关令牌'));
        notifyListeners();
      }());
      return;
    }
    final int seed = DateTime.now().millisecondsSinceEpoch;
    final String hex = '${seed.toRadixString(16).toUpperCase()}8F21C4A90B7D';
    gateway.token = 'PDG-${hex.substring(0, 20)}';
    gatewayLog.add(LogEntry(_now(), '已生成新的网关令牌；接管时需要重新接管一次。'));
    notifyListeners();
  }

  Future<void> testUpstream() async {
    if (gateway.busy) return;
    if (serviceConnected) {
      gateway.busy = true;
      gateway.statusLine = '正在测试上游…';
      notifyListeners();
      final ({bool ok, String message, List<String> models})? probe =
          await service.gatewayTest(baseUrl: gateway.baseUrl, key: gateway.key);
      gateway.busy = false;
      gateway.statusLine = probe == null ? '测试失败：本地服务无响应' : probe.message;
      gatewayLog.add(LogEntry(_now(), gateway.statusLine));
      notifyListeners();
      return;
    }
    gateway.busy = true;
    gateway.statusLine = '正在测试上游…';
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 700));
    gateway.busy = false;
    gateway.statusLine = '上游可用 · HTTP 200';
    gatewayLog.add(LogEntry(_now(), '上游可用 · HTTP 200'));
    notifyListeners();
  }

  /// 拉取上游模型清单，顺带把第一个填进「模型」。
  Future<void> fetchModels() async {
    if (gateway.busy) return;
    if (serviceConnected) {
      gateway.busy = true;
      gateway.statusLine = '正在拉取模型…';
      notifyListeners();
      final ({bool ok, String message, List<String> models})? probe =
          await service.gatewayModels(baseUrl: gateway.baseUrl, key: gateway.key);
      gateway.busy = false;
      if (probe == null) {
        gateway.statusLine = '拉取失败：本地服务无响应';
      } else {
        gateway.statusLine = probe.message;
        if (probe.models.isNotEmpty) {
          gateway.models = probe.models;
          gateway.model = probe.models.first;
        }
        gatewayLog.add(LogEntry(_now(), probe.message));
      }
      notifyListeners();
      return;
    }
    // 没有服务时给出固定的示意清单，别假装联网成功。
    gateway.models = const <String>['gpt-5-codex', 'gpt-5', 'claude-4-sonnet'];
    gateway.statusLine = '演示数据 · 未连接本地服务';
    notifyListeners();
  }

  void setGatewayTakenOver(bool value) {
    if (serviceConnected) {
      unawaited(() async {
        final HandoffStatus? status = value ? await service.takeover() : await service.restoreHandoff();
        if (status == null) {
          gateway.takeoverNote = '操作失败：本地服务无响应';
        } else {
          _applyHandoff(status);
          gatewayLog.add(LogEntry(_now(), value ? '接管：${status.detail ?? '完成'}' : '还原：${status.detail ?? '完成'}'));
        }
        notifyListeners();
      }());
      return;
    }
    gateway.takenOver = value;
    gateway.takeoverNote = value
        ? '已接管 · 备份：models.json.bak / agent-auth.bak（${DateTime.now().toString().substring(0, 16)}）'
        : '未接管 · 接管前会自动备份当前配置';
    gatewayLog.add(LogEntry(_now(), value ? '接管成功：models.json 与 agent-auth 已指向本机网关' : '还原成功：已写回接管前的备份'));
    notifyListeners();
  }

  // ── MCP ────────────────────────────────────────────────────────────────

  Future<void> toggleMcp() async {
    if (mcp.busy) return;
    if (serviceConnected) {
      mcp.busy = true;
      mcp.statusLine = mcp.running ? '正在停止…' : '正在启动…';
      notifyListeners();
      final McpStatus? status = mcp.running
          ? await service.stopMcp()
          : await service.startMcp(
              listenAll: mcp.listenAll,
              port: int.tryParse(mcp.port),
              clientAddress: mcp.clientAddress,
              targetFile: mcp.targetFile.isEmpty ? null : mcp.targetFile,
              autoStart: mcp.autoStart,
            );
      mcp.busy = false;
      if (status != null) {
        _applyMcp(status);
      } else {
        mcp.statusLine = '操作失败：本地服务无响应';
      }
      notifyListeners();
      return;
    }
    mcp.busy = true;
    mcp.statusLine = mcp.running ? '正在停止…' : '正在启动…';
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 450));
    mcp.running = !mcp.running;
    mcp.busy = false;
    mcp.statusLine = mcp.running
        ? '运行中 · ${mcp.listenAll ? '0.0.0.0' : '127.0.0.1'}:${mcp.port}'
        : '已停止';
    notifyListeners();
  }

  void rotateMcpToken() {
    if (serviceConnected) {
      unawaited(() async {
        final McpStatus? status = await service.rotateMcpToken();
        if (status == null) return;
        _applyMcp(status);
        notifyListeners();
      }());
      return;
    }
    final int seed = DateTime.now().millisecondsSinceEpoch;
    // 令牌固定 64 位十六进制：时间戳只有 11 位左右，补足长度再截断，
    // 否则 substring 越界会抛 RangeError。
    final String hex = '${seed.toRadixString(16)}9C10715754093C28975F28E5ECA262F9F5C4ECE36137E296C45';
    mcp.token = hex.padRight(64, '0').substring(0, 64).toUpperCase();
    notifyListeners();
  }

  void clearMcpLog() {
    mcp.calls.clear();
    notifyListeners();
  }

  /// 切换「程序运行后自动启动 MCP 代理」：本地先反映，连着服务就立刻落盘。
  /// 打开时如果代理当前没在跑，顺手按新配置拉起来，不用等下次重启程序。
  Future<void> setMcpAutoStart(bool value) async {
    mcp.autoStart = value;
    notifyListeners();
    if (!serviceConnected) return;
    final McpStatus? status = await service.saveMcpConfig(<String, Object?>{'autoStart': value});
    if (status == null) {
      // 落盘失败就回滚界面，别让开关和磁盘状态不一致。
      mcp.autoStart = !value;
      mcp.statusLine = '自启开关保存失败：本地服务无响应';
      notifyListeners();
      return;
    }
    _applyMcp(status);
    notifyListeners();
    if (!value || mcp.running || mcp.busy) return;
    mcp.busy = true;
    mcp.statusLine = '正在按自启设置启动…';
    notifyListeners();
    final McpStatus? started = await service.startMcp(
      listenAll: mcp.listenAll,
      port: int.tryParse(mcp.port),
      clientAddress: mcp.clientAddress,
      targetFile: mcp.targetFile.isEmpty ? null : mcp.targetFile,
      autoStart: true,
    );
    mcp.busy = false;
    if (started != null) {
      _applyMcp(started);
    } else {
      mcp.statusLine = '自启已开启，但代理启动失败，请检查端口或 Pen MCP 程序';
    }
    notifyListeners();
  }

  // ── 版本更新 ────────────────────────────────────────────────────────────

  /// 查一次 GitHub Releases；结果里的安装方式决定「立即更新」怎么落地。
  Future<void> checkUpdate() async {
    if (!serviceConnected) {
      update
        ..stage = 'failed'
        ..error = '未连接本地服务，无法检查更新。'
        ..message = '未连接本地服务，无法检查更新。';
      notifyListeners();
      return;
    }
    update
      ..stage = 'checking'
      ..error = null
      ..message = '正在检查 GitHub Releases…';
    notifyListeners();
    final ({UpdateStatus? status, String? error}) result = await service.checkUpdate();
    if (result.status != null) {
      _applyUpdateStatus(result.status!);
    } else if (result.error != null) {
      update
        ..stage = 'failed'
        ..error = result.error
        ..message = '检查失败：${result.error}';
    }
    notifyListeners();
  }

  /// 用户确认后开始下载并安装：服务端负责下载与覆盖，界面这里只跟进度。
  Future<void> applyUpdate() async {
    if (!serviceConnected || update.busy) return;
    final ({UpdateStatus? status, String? error}) result = await service.applyUpdate();
    if (result.status != null) {
      _applyUpdateStatus(result.status!);
    } else if (result.error != null) {
      update
        ..stage = 'failed'
        ..error = result.error
        ..message = '更新失败：${result.error}';
    }
    notifyListeners();
  }

  /// 下载/安装途中由设置页定时调用，拿最新进度。
  Future<void> refreshUpdate() async {
    if (!serviceConnected) return;
    final UpdateStatus? status = await service.update();
    if (status == null) return;
    _applyUpdateStatus(status);
    notifyListeners();
  }

  /// 关于页里的链接：交给系统浏览器打开（服务端只放行官方 https 页面）。
  Future<bool> openExternal(String url) async {
    if (!serviceConnected) return false;
    return service.openExternal(url);
  }

  void _applyUpdateStatus(UpdateStatus status) {
    update
      ..current = status.current.isEmpty ? (serviceVersion ?? '') : status.current
      ..kind = status.kind
      ..latest = status.latest
      ..hasUpdate = status.hasUpdate
      ..portableUrl = status.portableUrl
      ..installerUrl = status.installerUrl
      ..releaseUrl = status.releaseUrl
      ..stage = status.stage
      ..message = status.message
      ..progress = status.progress
      ..error = status.error;
  }

  // ── 自动注册 ────────────────────────────────────────────────────────────

  Future<void> startRegistration() async {
    if (register.running) return;
    if (serviceConnected) {
      register.running = true;
      register.statusLine = '正在启动注册…';
      notifyListeners();
      final RegistrationStatus? status = await service.startRegistration(<String, Object?>{
        'apiBase': register.apiUrl,
        'domain': register.domain,
        'headless': register.headless,
        'accountCount': register.count,
      });
      if (status == null) {
        register.running = false;
        register.statusLine = '启动失败：本地服务无响应';
      } else {
        _applyRegistrationStatus(status);
        if (status.error != null && status.error!.isNotEmpty) register.running = false;
      }
      notifyListeners();
      return;
    }
    register.running = true;
    register.completed = 0;
    register.progress = 0;
    register.statusLine = '注册中 · 0 / ${register.count}';
    registerLog.add(LogEntry(_now(), '开始注册第 1/${register.count} 个账号。'));
    notifyListeners();
    for (int i = 1; i <= register.count; i++) {
      if (!register.running) break;
      register.statusLine = '注册中 · $i / ${register.count}';
      register.currentEmail = 'pen${DateTime.now().millisecond}$i@${register.domain}';
      registerLog.add(LogEntry(_now(), '正在创建临时邮箱'));
      notifyListeners();
      await Future<void>.delayed(const Duration(milliseconds: 600));
      if (!register.running) break;
      registerLog.add(LogEntry(_now(), '邮箱已创建：${register.currentEmail}'));
      notifyListeners();
      await Future<void>.delayed(const Duration(milliseconds: 600));
      if (!register.running) break;
      registerLog.add(LogEntry(_now(), '登录链接已生效。'));
      notifyListeners();
      await Future<void>.delayed(const Duration(milliseconds: 600));
      register.completed = i;
      register.progress = i / register.count;
      registerLog.add(LogEntry(_now(), '第 $i / ${register.count} 个账号已保存。'));
      notifyListeners();
    }
    if (register.running) {
      register.running = false;
      register.statusLine = '已完成 ${register.completed} 个';
      registerLog.add(LogEntry(_now(), '批量注册完成，共保存 ${register.completed} 个账号。'));
    }
    notifyListeners();
  }

  void cancelRegistration() {
    if (!register.running) return;
    if (serviceConnected) {
      unawaited(() async {
        final RegistrationStatus? status = await service.cancelRegistration();
        if (status != null) _applyRegistrationStatus(status);
        register.running = false;
        notifyListeners();
      }());
      return;
    }
    register.running = false;
    register.statusLine = '已取消 · 已保存 ${register.completed} 个';
    registerLog.add(LogEntry(_now(), '注册流程已取消，已保存 ${register.completed} 个账号。'));
    notifyListeners();
  }

  void regenerateIdentity() {
    const List<String> names = <String>['Nova Chen', 'Iris Vale', 'Kai Mori', 'Lena Ortiz', 'Theo Park'];
    const String chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789';
    final int seed = DateTime.now().millisecondsSinceEpoch;
    register.displayName = names[seed % names.length];
    String chunk(int offset) {
      final StringBuffer buffer = StringBuffer();
      for (int i = 0; i < 4; i++) {
        buffer.write(chars[(seed + offset + i * 13) % chars.length]);
      }
      return buffer.toString();
    }

    register.password = '${chunk(0)}-${chunk(7)}-${chunk(19)}';
    notifyListeners();
  }

  Future<void> detectDomains() async {
    if (register.detecting) return;
    if (serviceConnected) {
      register.detecting = true;
      register.statusLine = '正在检测可用域名…';
      notifyListeners();
      final ({bool ok, String message, List<String> domains})? result = await service.registrationDomains();
      register.detecting = false;
      if (result == null) {
        register.statusLine = '检测失败：本地服务无响应';
      } else if (result.ok && result.domains.isNotEmpty) {
        register.domains
          ..clear()
          ..addAll(result.domains);
        register.domain = result.domains.first;
        register.statusLine = '检测到 ${result.domains.length} 个可用域名';
      } else {
        register.statusLine = result.message.isEmpty ? '没有可用的邮箱后缀' : result.message;
      }
      notifyListeners();
      return;
    }
    register.detecting = true;
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 600));
    register.detecting = false;
    register.domain = register.domains.first;
    notifyListeners();
  }

  // ── 同步 ────────────────────────────────────────────────────────────────

  Future<void> runSync() async {
    if (sync.running) return;
    if (serviceConnected) {
      sync.running = true;
      sync.result = '正在同步…';
      notifyListeners();
      final ({String message, bool ok, String summary})? report = await service.syncRun(syncBody());
      sync.running = false;
      if (report == null) {
        sync.result = '同步失败：本地服务无响应';
      } else if (report.ok) {
        final DateTime n = DateTime.now();
        sync.lastSync =
            '今天 ${n.hour.toString().padLeft(2, '0')}:${n.minute.toString().padLeft(2, '0')}';
        sync.result = report.summary.isEmpty ? '同步完成' : report.summary;
        sync.log.add(LogEntry(_now(), sync.result));
      } else {
        sync.result = report.message;
        sync.log.add(LogEntry(_now(), '同步失败：${report.message}'));
      }
      notifyListeners();
      return;
    }
    if (sync.running) return;
    sync.running = true;
    sync.result = '正在同步…';
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 700));
    sync.running = false;
    final DateTime n = DateTime.now();
    sync.lastSync = '今天 ${n.hour.toString().padLeft(2, '0')}:${n.minute.toString().padLeft(2, '0')}';
    sync.result = '上次同步：上传 2 项，下载 1 项，冲突 0 项';
    sync.log.add(LogEntry(_now(), '同步完成：上传 2 项，下载 1 项，冲突 0 项'));
    notifyListeners();
  }

  Future<void> testSync() async {
    if (sync.running) return;
    if (serviceConnected) {
      sync.running = true;
      sync.result = '正在测试连接…';
      notifyListeners();
      final ({String message, bool ok})? probe = await service.syncTest(syncBody());
      sync.running = false;
      if (probe == null) {
        sync.result = '连接测试失败：本地服务无响应';
      } else {
        sync.result = probe.ok ? '连接成功，远端已有同步数据。' : probe.message;
        sync.log.add(LogEntry(_now(), probe.ok ? '连接测试通过' : '连接测试失败：${probe.message}'));
      }
      notifyListeners();
      return;
    }
    if (sync.running) return;
    sync.running = true;
    sync.result = '正在测试连接…';
    notifyListeners();
    await Future<void>.delayed(const Duration(milliseconds: 500));
    sync.running = false;
    sync.result = '连接成功，远端已有同步数据。';
    sync.log.add(LogEntry(_now(), '连接成功，远端已有同步数据。'));
    notifyListeners();
  }

  /// 页面注销后仍可能有异步请求回来（额度、日志轮询），这里统一挡掉，
  /// 否则 ChangeNotifier 会在 dispose 之后被通知，测试里表现为 "failed after it had already completed"。
  @override
  void notifyListeners() {
    if (_disposed) return;
    super.notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _registrationPoll?.cancel();
    _registrationPoll = null;
    _usagePoll?.cancel();
    _usagePoll = null;
    service.dispose();
    themeModeListenable.dispose();
    super.dispose();
  }
}

/// 让所有页面用 `AppScope.of(context)` 拿到同一份状态。
class AppScope extends InheritedNotifier<AppState> {
  const AppScope({super.key, required AppState state, required super.child})
      : super(notifier: state);

  static AppState of(BuildContext context) {
    final AppScope? scope = context.dependOnInheritedWidgetOfExactType<AppScope>();
    assert(scope != null, 'AppScope 未挂载');
    return scope!.notifier!;
  }
}