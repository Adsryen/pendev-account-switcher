/// 账号库数据模型。字段与桌面版 `profiles.json` 的槽位一一对应，
/// 只是这里多带了「用量」这类来自 MCP 接口的展示态。
library;

/// 槽位在界面上的身份。
enum AccountState {
  /// 当前正在使用
  active,

  /// 上一个使用过的
  previous,

  /// 会话已记录，但当前没在用
  recorded,

  /// 只有本地配置，还没有登录会话
  localOnly,
}

class AccountSlot {
  const AccountSlot({
    required this.id,
    required this.name,
    this.email,
    this.quotaLabel = 'MCP 用量',
    this.used,
    this.limit,
    this.resetAt,
    this.note = '',
    this.state = AccountState.recorded,
  });

  final String id;
  final String name;
  final String? email;

  /// 额度标签，例如「MCP 活跃日」「MCP 活跃 3 天」「MCP 用量」。
  final String quotaLabel;

  /// 已用天数；null 表示无限制或暂无数据。
  final int? used;

  /// 上限，默认 20。
  final int? limit;

  /// 额度重置时间（接口给的是 UTC，这里转成本地时区后保存）；null 表示接口没给。
  final DateTime? resetAt;

  /// 卡片脚注（上次切换时间、说明）。
  final String note;

  final AccountState state;

  bool get hasQuota => used != null && (limit ?? 0) > 0;

  /// 额度有上限且已用天数到了上限；无限量或数据缺失不算用满。
  bool get isExhausted => hasQuota && used! >= (limit ?? 0);

  /// 还有剩余额度（已用天数小于上限）。
  bool get hasRemainingQuota => hasQuota && used! < (limit ?? 0);

  /// 剩余天数，用于自动切换时的候选排序。
  int get remainingQuota => hasRemainingQuota ? (limit ?? 0) - used! : 0;

  bool get hasSession => email != null && email!.contains('@');

  /// 首字：中文取第一个字，英文名取首字母。
  String get initial {
    final String trimmed = name.trim();
    if (trimmed.isEmpty) return '?';
    return trimmed.substring(0, 1).toUpperCase();
  }

  String get quotaValue {
    if (used == null) return '暂无数据';
    if (used == 0 && (limit ?? 0) == 0) return '无限制';
    return '$used / ${limit ?? 20}';
  }

  /// 卡片上那一行重置提示；没有重置时间就不显示。
  /// 临近重置时给「今天/明天」，远一点给日期加剩余天数，省得用户自己算。
  String? get resetHint {
    final DateTime? at = resetAt;
    if (at == null) return null;
    final DateTime local = at.toLocal();
    final DateTime now = DateTime.now();
    final int days = DateTime(local.year, local.month, local.day)
        .difference(DateTime(now.year, now.month, now.day))
        .inDays;
    if (days < 0) return '已于 ${local.month} 月 ${local.day} 日重置';
    if (days == 0) return '今天重置';
    if (days == 1) return '明天重置';
    return '${local.month} 月 ${local.day} 日重置 · 还剩 $days 天';
  }

  /// 接近上限（>=80%）时界面要给出预警色和切换提示。
  bool get nearLimit => hasQuota && used! / (limit ?? 20) >= 0.8;

  AccountSlot copyWith({
    String? name,
    String? email,
    String? quotaLabel,
    int? used,
    int? limit,
    DateTime? resetAt,
    String? note,
    AccountState? state,
  }) {
    return AccountSlot(
      id: id,
      name: name ?? this.name,
      email: email ?? this.email,
      quotaLabel: quotaLabel ?? this.quotaLabel,
      used: used ?? this.used,
      limit: limit ?? this.limit,
      resetAt: resetAt ?? this.resetAt,
      note: note ?? this.note,
      state: state ?? this.state,
    );
  }
}

/// 一条日志：[time] + [message]，[tone] 用来给状态码上色。
class LogEntry {
  const LogEntry(this.time, this.message, {this.tone});

  final String time;
  final String message;
  final LogTone? tone;
}

enum LogTone { ok, warn, error }