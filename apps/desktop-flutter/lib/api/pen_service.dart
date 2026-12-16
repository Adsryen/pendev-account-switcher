import 'dart:convert';
import 'dart:io';

/// 与本地 C# 服务的桥接。服务地址与令牌来自握手文件，用户不需要手工配置。
///
/// 服务不存在时这里返回 null / false，界面继续用演示数据跑，不阻塞 UI。
class ServiceSnapshot {
  const ServiceSnapshot({
    required this.accounts,
    required this.activeId,
    required this.previousId,
    required this.penRunning,
    required this.autoSwitch,
    required this.version,
  });

  final List<ServiceAccount> accounts;
  final String activeId;
  final String? previousId;
  final bool penRunning;
  final bool autoSwitch;
  final String version;
}

class ServiceAccount {
  const ServiceAccount({
    required this.id,
    required this.name,
    required this.email,
    required this.hasSession,
    required this.hasPassword,
    required this.state,
  });

  final String id;
  final String name;
  final String? email;
  final bool hasSession;
  final bool hasPassword;
  final String state;
}

/// 同步配置（不含密码/口令明文）。
class SyncStatus {
  const SyncStatus({
    required this.enabled,
    this.serverUrl,
    this.userName,
    required this.hasPassword,
    required this.remoteDirectory,
    required this.hasPassphrase,
    required this.direction,
    required this.policy,
    required this.autoSync,
    required this.intervalMinutes,
    this.lastSyncUtc,
    required this.configured,
  });

  final bool enabled;
  final String? serverUrl;
  final String? userName;
  final bool hasPassword;
  final String remoteDirectory;
  final bool hasPassphrase;
  final int direction;
  final int policy;
  final bool autoSync;
  final int intervalMinutes;
  final String? lastSyncUtc;
  final bool configured;
}

/// 网关接管状态。
class HandoffStatus {
  const HandoffStatus({required this.takenOver, this.providerId, this.baseUrl, this.detail});

  final bool takenOver;
  final String? providerId;
  final String? baseUrl;
  final String? detail;
}

/// 自动注册的配置与运行状态。
class RegistrationConfigView {
  const RegistrationConfigView({
    required this.apiBase,
    this.domain,
    required this.randomDomain,
    required this.headless,
    required this.accountCount,
    required this.hasAdminKey,
    required this.hasSitePassword,
  });

  final String apiBase;
  final String? domain;
  final bool randomDomain;
  final bool headless;
  final int accountCount;
  final bool hasAdminKey;
  final bool hasSitePassword;
}

class RegistrationStatus {
  const RegistrationStatus({
    required this.running,
    required this.stage,
    this.currentEmail,
    required this.total,
    required this.completed,
    this.result,
    this.error,
    required this.log,
  });

  final bool running;
  final String stage;
  final String? currentEmail;
  final int total;
  final int completed;
  final String? result;
  final String? error;
  final List<String> log;
}

/// 版本更新：检查结果 + 自动更新的进度。
class UpdateStatus {
  const UpdateStatus({
    required this.current,
    required this.kind,
    this.latest,
    required this.hasUpdate,
    this.portableUrl,
    this.installerUrl,
    this.releaseUrl,
    required this.stage,
    required this.message,
    required this.progress,
    this.error,
  });

  final String current;

  /// installed / portable：决定确认更新后走 MSI 还是解压替换。
  final String kind;
  final String? latest;
  final bool hasUpdate;
  final String? portableUrl;
  final String? installerUrl;
  final String? releaseUrl;

  /// idle / checking / downloading / installing / failed
  final String stage;
  final String message;
  final int progress;
  final String? error;

  bool get installed => kind == 'installed';

  bool get busy => stage == 'downloading' || stage == 'installing';
}

/// 单个账号的凭据（账号凭据弹窗用）。
class AccountCredential {
  const AccountCredential({
    required this.id,
    required this.name,
    this.email,
    this.password,
    required this.hasPassword,
    this.keyLabel,
    required this.hasKey,
  });

  final String id;
  final String name;
  final String? email;
  final String? password;
  final bool hasPassword;
  final String? keyLabel;
  final bool hasKey;
}

class ServiceHandle {
  const ServiceHandle({required this.port, required this.token});

  final int port;
  final String token;

  String get baseUrl => 'http://127.0.0.1:$port';
}

/// 单个账号的 MCP 额度。
class UsageInfo {
  const UsageInfo({required this.used, required this.limit, required this.state, this.detail, this.resetAt});

  final int used;
  final int limit;

  /// available / exhausted / none / failed / loading
  final String state;
  final String? detail;

  /// 额度重置时间；服务端拿不到就为 null。
  final DateTime? resetAt;

  bool get hasQuota => limit > 0;
}

/// 模拟网关状态。
class GatewayStatus {
  const GatewayStatus({
    required this.running,
    required this.endpoint,
    required this.port,
    required this.api,
    this.baseUrl,
    this.model,
    this.token,
    required this.autoStart,
  });

  final bool running;
  final String endpoint;
  final int port;
  final String api;
  final String? baseUrl;
  final String? model;
  final String? token;
  final bool autoStart;
}

/// MCP 代理状态。
class McpStatus {
  const McpStatus({
    required this.running,
    required this.endpoint,
    required this.listenAll,
    required this.port,
    this.clientAddress,
    this.token,
    this.targetFile,
    this.command,
    this.args = const <String>[],
    required this.available,
    this.message,
    this.autoStart = false,
  });

  final bool running;
  final String endpoint;
  final bool listenAll;
  final int port;
  final String? clientAddress;
  final String? token;
  final String? targetFile;
  final String? command;
  final List<String> args;
  final bool available;
  final String? message;

  /// 程序运行后自动启动代理（服务端 mcp-proxy.json 里的开关）。
  final bool autoStart;
}

class PenServiceClient {
  PenServiceClient({this.timeout = const Duration(seconds: 3)});

  final Duration timeout;
  ServiceHandle? _handle;
  final HttpClient _http = HttpClient()..connectionTimeout = const Duration(seconds: 2);

  bool get connected => _handle != null;

  /// 握手文件位置与服务端 `PenService.DiscoveryPath` 一致。
  static File get discoveryFile {
    final String local = Platform.environment['LOCALAPPDATA'] ??
        '${Platform.environment['USERPROFILE']}\\AppData\\Local';
    return File('$local\\PenAccountSwitcher\\service.json');
  }

  /// 读取握手文件并做一次 health 探测；失败返回 false，并保留旧连接状态。
  Future<bool> ensureService() async {
    if (await probe()) return true;
    // 服务没起来就自己拉起来：先看显式覆盖，再看与前端同目录、安装目录。
    for (final String path in _serviceCandidates()) {
      if (!File(path).existsSync()) continue;
      try {
        await Process.start(path, const <String>['--serve'], mode: ProcessStartMode.detached);
      } on Object {
        continue;
      }
      for (int i = 0; i < 25; i++) {
        await Future<void>.delayed(const Duration(milliseconds: 300));
        if (await probe()) return true;
      }
    }
    return probe();
  }

  static List<String> _serviceCandidates() {
    final List<String> candidates = <String>[];
    final String? override = Platform.environment['PEN_SWITCHER_EXE'];
    if (override != null && override.isNotEmpty) candidates.add(override);
    final String exeDir = File(Platform.resolvedExecutable).parent.path;
    candidates.add('$exeDir\\PenAccountSwitcher.exe');
    candidates.add('$exeDir\\..\\PenAccountSwitcher.exe');
    final String? local = Platform.environment['LOCALAPPDATA'];
    if (local != null) {
      candidates.add('$local\\Programs\\PenAccountSwitcher\\PenAccountSwitcher.exe');
      candidates.add('$local\\PenAccountSwitcher\\PenAccountSwitcher.exe');
    }
    return candidates;
  }

  Future<bool> probe() async {
    final File file = discoveryFile;
    if (!file.existsSync()) {
      _handle = null;
      return false;
    }
    try {
      final Map<String, dynamic> raw =
          jsonDecode(await file.readAsString()) as Map<String, dynamic>;
      final int? port = (raw['port'] as num?)?.toInt();
      final String? token = raw['token'] as String?;
      if (port == null || token == null) {
        _handle = null;
        return false;
      }
      _handle = ServiceHandle(port: port, token: token);
      final Map<String, dynamic>? health = await _get('/api/health');
      if (health == null || health['ok'] != true) {
        // 握手文件在但服务已经没了（上次异常退出）：清掉，免得下次又读到死端口。
        _handle = null;
        try {
          file.deleteSync();
        } on Object {
          // 删不掉不影响后续探测与自启。
        }
        return false;
      }
      return true;
    } on Object {
      _handle = null;
      return false;
    }
  }

  Future<ServiceSnapshot?> snapshot() async {
    final Map<String, dynamic>? json = await _get('/api/accounts');
    if (json == null) return null;
    final List<dynamic> rawAccounts = (json['accounts'] as List<dynamic>?) ?? <dynamic>[];
    return ServiceSnapshot(
      version: (json['version'] as String?) ?? '',
      penRunning: json['penRunning'] == true,
      autoSwitch: json['autoSwitchWhenExhausted'] == true,
      activeId: (json['activeId'] as String?) ?? '',
      previousId: _emptyToNull(json['previousId'] as String?),
      accounts: rawAccounts
          .whereType<Map<String, dynamic>>()
          .map((Map<String, dynamic> a) => ServiceAccount(
                id: (a['id'] as String?) ?? '',
                name: (a['name'] as String?) ?? '',
                email: a['email'] as String?,
                hasSession: a['hasSession'] == true,
                hasPassword: a['hasPassword'] == true,
                state: (a['state'] as String?) ?? 'localOnly',
              ))
          .toList(growable: false),
    );
  }

  /// 逐账号额度。服务端会为每个账号单独请求，失败账号降级成 none/failed。
  /// 额度是多次外部请求，超时给得比普通接口宽。
  Future<Map<String, UsageInfo>?> usage() async {
    final Map<String, dynamic>? json = await _get('/api/usage', timeout: const Duration(seconds: 30));
    return _usageFrom(json);
  }

  /// 只刷新当前账号的额度：定时刷新只打这一个，不牵连其它账号。
  Future<Map<String, UsageInfo>?> accountUsage(String id) async {
    final ({Map<String, dynamic>? data, String? error}) result = await _postDetailed(
      '/api/usage/account',
      <String, Object?>{'id': id},
      timeout: const Duration(seconds: 30),
    );
    return _usageFrom(result.data);
  }

  static Map<String, UsageInfo>? _usageFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    final List<dynamic> items = (json['items'] as List<dynamic>?) ?? <dynamic>[];
    final Map<String, UsageInfo> result = <String, UsageInfo>{};
    for (final dynamic raw in items) {
      if (raw is! Map<String, dynamic>) continue;
      final String? id = raw['id'] as String?;
      if (id == null) continue;
      result[id] = UsageInfo(
        used: (raw['used'] as num?)?.toInt() ?? 0,
        limit: (raw['limit'] as num?)?.toInt() ?? 0,
        state: (raw['state'] as String?) ?? 'none',
        detail: raw['detail'] as String?,
        resetAt: DateTime.tryParse((raw['resetAt'] as String?) ?? '')?.toLocal(),
      );
    }
    return result;
  }

  Future<bool> recordCurrent() async => await _post('/api/accounts/record', <String, Object?>{}) != null;

  /// 切换账号。失败时把服务端给出的原因（比如 Pen 没退出、配置冲突）带回来，
  /// 不能把 409 当成成功，否则界面显示切了、账号库其实没动。
  Future<({bool ok, String? error})> switchTo(String id) async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/accounts/switch', <String, Object?>{'id': id}, timeout: const Duration(seconds: 40));
    return (ok: result.data != null, error: result.error);
  }

  /// 保存「额度用满自动切换」开关。
  Future<({bool ok, String? error})> saveAutoSwitch(bool value) async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/settings', <String, Object?>{'autoSwitch': value});
    return (ok: result.data != null, error: result.error);
  }

  /// 账号凭据（邮箱与登录密码），只在打开凭据弹窗时读取。
  Future<({AccountCredential? credential, String? error})> credential(String id) async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/accounts/credential', <String, Object?>{'id': id});
    if (result.data == null) return (credential: null, error: result.error ?? '读取凭据失败');
    final Map<String, dynamic> j = result.data!;
    return (
      credential: AccountCredential(
        id: (j['id'] as String?) ?? id,
        name: (j['name'] as String?) ?? '',
        email: j['email'] as String?,
        password: j['password'] as String?,
        hasPassword: j['hasPassword'] == true,
        keyLabel: j['keyLabel'] as String?,
        hasKey: j['hasKey'] == true,
      ),
      error: null,
    );
  }

  /// 保存或清除（传 null）登录密码。
  Future<({bool ok, String? error})> savePassword(String id, String? password) async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/accounts/password', <String, Object?>{'id': id, 'password': password});
    return (ok: result.data != null, error: result.error);
  }

  /// 把账号打包成可复制的配置文本（AccountArchive JSON 信封）。
  Future<({String? content, String? fileName, int slots, bool keysDropped, String? error})> exportAccounts(
      {List<String>? ids, String? passphrase}) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (ids != null) body['ids'] = ids;
    if (passphrase != null && passphrase.isNotEmpty) body['passphrase'] = passphrase;
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/accounts/export', body, timeout: const Duration(seconds: 60));
    if (result.data == null) {
      return (content: null, fileName: null, slots: 0, keysDropped: false, error: result.error ?? '导出失败');
    }
    final Map<String, dynamic> j = result.data!;
    return (
      content: j['content'] as String?,
      fileName: j['fileName'] as String?,
      slots: (j['slots'] as num?)?.toInt() ?? 0,
      keysDropped: j['keysDropped'] == true,
      error: null,
    );
  }

  /// 导入粘贴的账号配置文本，按邮箱合并。
  Future<({bool ok, int added, int updated, String summary, String? error})> importAccounts(String content,
      {String? passphrase}) async {
    final Map<String, Object?> body = <String, Object?>{'content': content};
    if (passphrase != null) body['passphrase'] = passphrase;
    final ({Map<String, dynamic>? data, String? error}) result = await _postDetailed(
      '/api/accounts/import',
      body,
      timeout: const Duration(seconds: 60),
    );
    if (result.data == null) {
      return (ok: false, added: 0, updated: 0, summary: '', error: result.error ?? '导入失败');
    }
    final Map<String, dynamic> j = result.data!;
    return (
      ok: true,
      added: (j['added'] as num?)?.toInt() ?? 0,
      updated: (j['updated'] as num?)?.toInt() ?? 0,
      summary: (j['summary'] as String?) ?? '',
      error: null,
    );
  }

  /// 通过系统保存对话框导出到 .pendev 文件（对话框由本地服务弹出）。
  Future<({bool ok, bool canceled, String? path, String? fileName, int slots, bool keysDropped, String? error})>
      exportAccountsToFile({List<String>? ids, String? passphrase}) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (ids != null) body['ids'] = ids;
    if (passphrase != null && passphrase.isNotEmpty) body['passphrase'] = passphrase;
    final ({Map<String, dynamic>? data, String? error}) result = await _postDetailed(
      '/api/accounts/export/file',
      body,
      timeout: const Duration(minutes: 10),
    );
    if (result.data == null) {
      return (ok: false, canceled: false, path: null, fileName: null, slots: 0, keysDropped: false, error: result.error ?? '导出失败');
    }
    final Map<String, dynamic> j = result.data!;
    return (
      ok: j['ok'] == true,
      canceled: j['canceled'] == true,
      path: j['path'] as String?,
      fileName: j['fileName'] as String?,
      slots: (j['slots'] as num?)?.toInt() ?? 0,
      keysDropped: j['keysDropped'] == true,
      error: j['ok'] == true ? null : (j['error'] as String?),
    );
  }

  /// 通过系统打开对话框导入 .pendev 文件。
  Future<({bool ok, bool canceled, int added, int updated, String summary, String? error})> importAccountsFromFile(
      {String? passphrase}) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (passphrase != null) body['passphrase'] = passphrase;
    final ({Map<String, dynamic>? data, String? error}) result = await _postDetailed(
      '/api/accounts/import/file',
      body,
      timeout: const Duration(minutes: 10),
    );
    if (result.data == null) {
      return (ok: false, canceled: false, added: 0, updated: 0, summary: '', error: result.error ?? '导入失败');
    }
    final Map<String, dynamic> j = result.data!;
    return (
      ok: j['ok'] == true,
      canceled: j['canceled'] == true,
      added: (j['added'] as num?)?.toInt() ?? 0,
      updated: (j['updated'] as num?)?.toInt() ?? 0,
      summary: (j['summary'] as String?) ?? '',
      error: j['ok'] == true ? null : (j['error'] as String?),
    );
  }

  Future<bool> rename(String id, String name) async =>
      await _post('/api/accounts/rename', <String, Object?>{'id': id, 'name': name}) != null;

  Future<bool> delete(String id) async => await _post('/api/accounts/delete', <String, Object?>{'id': id}) != null;

  /// Guid.Empty 在服务端表示「没有上一个账号」，这里统一成 null。
  static String? _emptyToNull(String? value) {
    if (value == null) return null;
    return value.replaceAll('-', '').replaceAll('0', '').isEmpty ? null : value;
  }

  Future<GatewayStatus?> gateway() async => _gatewayFrom(await _get('/api/gateway'));

  Future<GatewayStatus?> startGateway({int? port, String? api, String? baseUrl, String? model, bool? autoStart}) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (port != null) body['port'] = port;
    if (api != null) body['api'] = api;
    if (baseUrl != null) body['baseUrl'] = baseUrl;
    if (model != null) body['model'] = model;
    if (autoStart != null) body['autoStart'] = autoStart;
    return _gatewayFrom(await _post('/api/gateway/start', body));
  }

  Future<GatewayStatus?> stopGateway() async => _gatewayFrom(await _post('/api/gateway/stop', const <String, Object?>{}));

  Future<GatewayStatus?> rotateGatewayToken() async => _gatewayFrom(await _post('/api/gateway/token', const <String, Object?>{}));

  /// 测试上游：返回 ok / message，可选带上模型清单。
  Future<({bool ok, String message, List<String> models})?> gatewayTest({String? baseUrl, String? key}) =>
      _gatewayProbe('/api/gateway/test', baseUrl, key);

  Future<({bool ok, String message, List<String> models})?> gatewayModels({String? baseUrl, String? key}) =>
      _gatewayProbe('/api/gateway/models', baseUrl, key);

  Future<({bool ok, String message, List<String> models})?> _gatewayProbe(
      String path, String? baseUrl, String? key) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (baseUrl != null && baseUrl.isNotEmpty) body['baseUrl'] = baseUrl;
    if (key != null && key.isNotEmpty) body['key'] = key;
    final Map<String, dynamic>? json = await _post(path, body, timeout: const Duration(seconds: 25));
    if (json == null) return null;
    final List<dynamic> raw = (json['models'] as List<dynamic>?) ?? <dynamic>[];
    return (
      ok: json['ok'] == true,
      message: (json['message'] as String?) ?? '',
      models: raw.whereType<String>().toList(growable: false),
    );
  }

  /// 向临时邮箱服务要可用后缀。
  Future<({bool ok, String message, List<String> domains})?> registrationDomains() async {
    final Map<String, dynamic>? json = await _get('/api/registration/domains', timeout: const Duration(seconds: 30));
    if (json == null) return null;
    final List<dynamic> raw = (json['domains'] as List<dynamic>?) ?? <dynamic>[];
    return (
      ok: json['ok'] == true,
      message: (json['message'] as String?) ?? '',
      domains: raw.whereType<String>().toList(growable: false),
    );
  }

  Future<McpStatus?> mcp() async => _mcpFrom(await _get('/api/mcp'));

  Future<McpStatus?> startMcp({bool? listenAll, int? port, String? clientAddress, String? targetFile, bool? autoStart}) async {
    final Map<String, Object?> body = <String, Object?>{};
    if (listenAll != null) body['listenAll'] = listenAll;
    if (port != null) body['port'] = port;
    if (clientAddress != null) body['clientAddress'] = clientAddress;
    if (targetFile != null) body['targetFile'] = targetFile;
    if (autoStart != null) body['autoStart'] = autoStart;
    return _mcpFrom(await _post('/api/mcp/start', body, timeout: const Duration(seconds: 40)));
  }

  /// 只更新代理配置（目前是自启开关），不触发启停。
  Future<McpStatus?> saveMcpConfig(Map<String, Object?> body) async =>
      _mcpFrom(await _post('/api/mcp/config', body));

  Future<McpStatus?> stopMcp() async => _mcpFrom(await _post('/api/mcp/stop', const <String, Object?>{}));

  Future<McpStatus?> rotateMcpToken() async => _mcpFrom(await _post('/api/mcp/token', const <String, Object?>{}));

  Future<HandoffStatus?> handoff() async => _handoffFrom(await _get('/api/handoff'));

  Future<HandoffStatus?> takeover() async => _handoffFrom(await _post('/api/handoff/takeover', const <String, Object?>{}));

  /// 注册：配置 + 运行状态一起返回。
  Future<({RegistrationConfigView config, RegistrationStatus state})?> registration() async {
    final Map<String, dynamic>? json = await _get('/api/registration');
    if (json == null) return null;
    final Object? rawConfig = json['config'];
    final Object? rawState = json['state'];
    if (rawConfig is! Map<String, dynamic> || rawState is! Map<String, dynamic>) return null;
    return (
      config: RegistrationConfigView(
        apiBase: (rawConfig['apiBase'] as String?) ?? '',
        domain: rawConfig['domain'] as String?,
        randomDomain: rawConfig['randomDomain'] == true,
        headless: rawConfig['headless'] == true,
        accountCount: (rawConfig['accountCount'] as num?)?.toInt() ?? 1,
        hasAdminKey: rawConfig['hasAdminKey'] == true,
        hasSitePassword: rawConfig['hasSitePassword'] == true,
      ),
      state: _registrationStateFrom(rawState),
    );
  }

  Future<RegistrationStatus?> startRegistration(Map<String, Object?> body) async =>
      _statusFrom(await _post('/api/registration/start', body, timeout: const Duration(seconds: 30)));

  Future<RegistrationStatus?> cancelRegistration() async =>
      _statusFrom(await _post('/api/registration/cancel', const <String, Object?>{}));

  // ── 版本更新 ────────────────────────────────────────────────────────────

  Future<UpdateStatus?> update() async => _updateFrom(await _get('/api/update'));

  /// 检查更新要访问 GitHub，超时放宽；失败原因要带回界面，所以走带错误信息的 POST。
  Future<({UpdateStatus? status, String? error})> checkUpdate() async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/update/check', const <String, Object?>{}, timeout: const Duration(seconds: 60));
    if (result.data == null) return (status: null, error: result.error);
    return (status: _updateFrom(result.data), error: result.error);
  }

  /// 确认更新：服务下载安装包并在进程退出后完成覆盖，立即回一个进度状态。
  Future<({UpdateStatus? status, String? error})> applyUpdate() async {
    final ({Map<String, dynamic>? data, String? error}) result =
        await _postDetailed('/api/update/apply', const <String, Object?>{});
    if (result.data == null) return (status: null, error: result.error);
    return (status: _updateFrom(result.data), error: result.error);
  }

  /// 关于页里的链接交给系统浏览器，协议与站点由服务端统一校验。
  Future<bool> openExternal(String url) async =>
      await _post('/api/open', <String, Object?>{'url': url}) != null;

  static UpdateStatus? _updateFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    return UpdateStatus(
      current: (json['current'] as String?) ?? '',
      kind: (json['kind'] as String?) ?? 'portable',
      latest: json['latest'] as String?,
      hasUpdate: json['hasUpdate'] == true,
      portableUrl: json['portableUrl'] as String?,
      installerUrl: json['installerUrl'] as String?,
      releaseUrl: json['releaseUrl'] as String?,
      stage: (json['stage'] as String?) ?? 'idle',
      message: (json['message'] as String?) ?? '',
      progress: (json['progress'] as num?)?.toInt() ?? 0,
      error: json['error'] as String?,
    );
  }

  static RegistrationStatus? _statusFrom(Map<String, dynamic>? json) =>
      json == null ? null : _registrationStateFrom(json);

  static RegistrationStatus _registrationStateFrom(Map<String, dynamic> json) {
    final List<dynamic> log = (json['log'] as List<dynamic>?) ?? <dynamic>[];
    return RegistrationStatus(
      running: json['running'] == true,
      stage: (json['stage'] as String?) ?? '',
      currentEmail: json['currentEmail'] as String?,
      total: (json['total'] as num?)?.toInt() ?? 0,
      completed: (json['completed'] as num?)?.toInt() ?? 0,
      result: json['result'] as String?,
      error: json['error'] as String?,
      log: log.whereType<String>().toList(growable: false),
    );
  }

  Future<HandoffStatus?> restoreHandoff() async =>
      _handoffFrom(await _post('/api/handoff/restore', const <String, Object?>{}));

  static HandoffStatus? _handoffFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    // 接管/还原接口把状态放在 state 里，查询接口直接返回状态本身。
    final Object? raw = json['state'] ?? json;
    if (raw is! Map<String, dynamic>) return null;
    return HandoffStatus(
      takenOver: raw['takenOver'] == true,
      providerId: raw['providerId'] as String?,
      baseUrl: raw['baseUrl'] as String?,
      detail: raw['detail'] as String?,
    );
  }

  Future<SyncStatus?> sync() async => _syncFrom(await _get('/api/sync'));

  Future<SyncStatus?> saveSync(Map<String, Object?> body) async =>
      _syncFrom(await _post('/api/sync', body));

  /// 连接测试与同步都可能跑十几秒，超时放宽。
  Future<({bool ok, String message})?> syncTest(Map<String, Object?> body) async {
    final Map<String, dynamic>? json =
        await _post('/api/sync/test', body, timeout: const Duration(seconds: 60));
    if (json == null) return null;
    return (ok: json['ok'] == true, message: (json['message'] as String?) ?? '');
  }

  Future<({bool ok, String message, String summary})?> syncRun(Map<String, Object?> body) async {
    final Map<String, dynamic>? json =
        await _post('/api/sync/run', body, timeout: const Duration(seconds: 120));
    if (json == null) return null;
    return (
      ok: json['ok'] == true,
      message: (json['message'] as String?) ?? '',
      summary: (json['summary'] as String?) ?? '',
    );
  }

  Future<List<String>> syncLog() async {
    final Map<String, dynamic>? json = await _get('/api/sync/log');
    final List<dynamic> lines = (json?['lines'] as List<dynamic>?) ?? <dynamic>[];
    return lines.whereType<String>().toList(growable: false);
  }

  static SyncStatus? _syncFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    return SyncStatus(
      enabled: json['enabled'] == true,
      serverUrl: json['serverUrl'] as String?,
      userName: json['userName'] as String?,
      hasPassword: json['hasPassword'] == true,
      remoteDirectory: (json['remoteDirectory'] as String?) ?? '',
      hasPassphrase: json['hasPassphrase'] == true,
      direction: (json['direction'] as num?)?.toInt() ?? 0,
      policy: (json['policy'] as num?)?.toInt() ?? 0,
      autoSync: json['autoSync'] == true,
      intervalMinutes: (json['intervalMinutes'] as num?)?.toInt() ?? 15,
      lastSyncUtc: json['lastSyncUtc'] as String?,
      configured: json['configured'] == true,
    );
  }

  static GatewayStatus? _gatewayFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    return GatewayStatus(
      running: json['running'] == true,
      endpoint: (json['endpoint'] as String?) ?? '',
      port: (json['port'] as num?)?.toInt() ?? 0,
      api: (json['api'] as String?) ?? '',
      baseUrl: json['baseUrl'] as String?,
      model: json['model'] as String?,
      token: json['token'] as String?,
      autoStart: json['autoStart'] == true,
    );
  }

  static McpStatus? _mcpFrom(Map<String, dynamic>? json) {
    if (json == null) return null;
    return McpStatus(
      running: json['running'] == true,
      endpoint: (json['endpoint'] as String?) ?? '',
      listenAll: json['listenAll'] == true,
      port: (json['port'] as num?)?.toInt() ?? 0,
      clientAddress: json['clientAddress'] as String?,
      token: json['token'] as String?,
      targetFile: json['targetFile'] as String?,
      command: json['command'] as String?,
      args: ((json['arguments'] as List<dynamic>?) ?? <dynamic>[]).whereType<String>().toList(growable: false),
      available: json['available'] == true,
      message: json['message'] as String?,
      autoStart: json['autoStart'] == true,
    );
  }

  Future<Map<String, dynamic>?> _get(String path, {Duration? timeout}) async {
    final ServiceHandle? handle = _handle;
    if (handle == null) return null;
    final Duration limit = timeout ?? this.timeout;
    try {
      final HttpClientRequest request =
          await _http.getUrl(Uri.parse('${handle.baseUrl}$path')).timeout(limit);
      request.headers.set('X-Pen-Token', handle.token);
      final HttpClientResponse response = await request.close().timeout(limit);
      final String body = await response.transform(utf8.decoder).join().timeout(limit);
      if (response.statusCode != 200) return null;
      final Object? decoded = jsonDecode(body);
      return decoded is Map<String, dynamic> ? decoded : null;
    } on Object {
      return null;
    }
  }

  /// 与 [_post] 一样，但把 409 里的错误文本带回来：更新失败的原因要让用户看到。
  Future<({Map<String, dynamic>? data, String? error})> _postDetailed(String path, Map<String, Object?> payload,
      {Duration? timeout}) async {
    final ServiceHandle? handle = _handle;
    if (handle == null) return (data: null, error: '未连接本地服务');
    final Duration limit = timeout ?? this.timeout;
    try {
      final HttpClientRequest request =
          await _http.postUrl(Uri.parse('${handle.baseUrl}$path')).timeout(limit);
      request.headers.set('X-Pen-Token', handle.token);
      request.headers.contentType = ContentType.json;
      // 必须显式给 Content-Length：Dart 的 write 默认走 chunked，
      // 本地服务只按 Content-Length 读 body，不然 POST 请求体会被当成空。
      final List<int> bytes = utf8.encode(jsonEncode(payload));
      request.contentLength = bytes.length;
      request.add(bytes);
      final HttpClientResponse response = await request.close().timeout(limit);
      final String body = await response.transform(utf8.decoder).join().timeout(limit);
      Object? decoded;
      try {
        decoded = jsonDecode(body);
      } on FormatException {
        decoded = null;
      }
      final Map<String, dynamic>? json = decoded is Map<String, dynamic> ? decoded : null;
      if (response.statusCode != 200) {
        return (data: null, error: (json?['error'] as String?) ?? '服务返回 HTTP ${response.statusCode}');
      }
      return (data: json, error: null);
    } on Object catch (e) {
      return (data: null, error: '请求本地服务失败：$e');
    }
  }

  Future<Map<String, dynamic>?> _post(String path, Map<String, Object?> payload,
      {Duration? timeout}) async {
    final ServiceHandle? handle = _handle;
    if (handle == null) return null;
    final Duration limit = timeout ?? this.timeout;
    try {
      final HttpClientRequest request =
          await _http.postUrl(Uri.parse('${handle.baseUrl}$path')).timeout(limit);
      request.headers.set('X-Pen-Token', handle.token);
      request.headers.contentType = ContentType.json;
      // 必须显式给 Content-Length：Dart 的 write 默认走 chunked，
      // 本地服务只按 Content-Length 读 body，不然 POST 请求体会被当成空。
      final List<int> bytes = utf8.encode(jsonEncode(payload));
      request.contentLength = bytes.length;
      request.add(bytes);
      final HttpClientResponse response = await request.close().timeout(limit);
      final String body = await response.transform(utf8.decoder).join().timeout(limit);
      if (response.statusCode != 200) return null;
      final Object? decoded = jsonDecode(body);
      return decoded is Map<String, dynamic> ? decoded : null;
    } on Object {
      return null;
    }
  }

  void dispose() => _http.close(force: true);
}