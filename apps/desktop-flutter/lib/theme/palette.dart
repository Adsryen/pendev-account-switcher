import 'package:flutter/material.dart';

/// 科技版配色。深色是主色板，浅色只做同构映射，保证切主题时对比度仍然成立。
@immutable
class Pal {
  const Pal({
    required this.bg,
    required this.rail,
    required this.surface,
    required this.panel,
    required this.input,
    required this.strokeCard,
    required this.strokeLine,
    required this.strokeInput,
    required this.hairline,
    required this.text,
    required this.textSub,
    required this.textDim,
    required this.textFaint,
    required this.placeholder,
    required this.primary,
    required this.onPrimary,
    required this.primaryContainer,
    required this.onPrimaryContainer,
    required this.secondaryContainer,
    required this.onSecondaryContainer,
    required this.purple,
    required this.purpleContainer,
    required this.onPurpleContainer,
    required this.warn,
    required this.error,
    required this.errorChip,
    required this.onErrorChip,
    required this.track,
    required this.toastBg,
    required this.toastFg,
    required this.scrim,
  });

  /// 页面底
  final Color bg;

  /// 左侧导航条
  final Color rail;

  /// 卡片 / 面板
  final Color surface;

  /// 卡片内部再嵌一层（日志框、代码块、选项块）
  final Color panel;

  /// 输入框
  final Color input;

  /// 卡片描边
  final Color strokeCard;

  /// 结构线（更弱）
  final Color strokeLine;

  /// 输入框描边
  final Color strokeInput;

  /// 分隔线 / 刻度空槽
  final Color hairline;

  /// 正文
  final Color text;

  /// 次级文案
  final Color textSub;

  /// 更弱的说明与图标
  final Color textDim;

  /// 极弱（版本号、上限数字）
  final Color textFaint;

  /// 输入占位
  final Color placeholder;

  /// 主色（青）
  final Color primary;
  final Color onPrimary;

  /// 主色容器（激活态底色）
  final Color primaryContainer;
  final Color onPrimaryContainer;

  /// 次色容器（中性按钮）
  final Color secondaryContainer;
  final Color onSecondaryContainer;

  /// 强调紫（额度、徽标）
  final Color purple;
  final Color purpleContainer;
  final Color onPurpleContainer;

  /// 预警（接近上限）
  final Color warn;

  /// 错误
  final Color error;
  final Color errorChip;
  final Color onErrorChip;

  /// 刻度空槽
  final Color track;

  final Color toastBg;
  final Color toastFg;
  final Color scrim;

  static const dark = Pal(
    bg: Color(0xFF0B0A10),
    rail: Color(0xFF0E0C14),
    surface: Color(0xFF12111A),
    panel: Color(0xFF161520),
    input: Color(0xFF22212F),
    strokeCard: Color(0xFF242232),
    strokeLine: Color(0xFF2A2740),
    strokeInput: Color(0xFF34314D),
    hairline: Color(0xFF2A2740),
    text: Color(0xFFECEAF6),
    textSub: Color(0xFFA8A2C2),
    textDim: Color(0xFF9C97B5),
    textFaint: Color(0xFF5E5A78),
    placeholder: Color(0xFF6E6A88),
    primary: Color(0xFF35E0D0),
    onPrimary: Color(0xFF05110F),
    primaryContainer: Color(0xFF16242A),
    onPrimaryContainer: Color(0xFF9FF5EC),
    secondaryContainer: Color(0xFF1C1E33),
    onSecondaryContainer: Color(0xFFB9B4D6),
    purple: Color(0xFF7C6BD8),
    purpleContainer: Color(0xFF241F3D),
    onPurpleContainer: Color(0xFFD6CCFF),
    warn: Color(0xFFFFB84D),
    error: Color(0xFFFF6B6B),
    errorChip: Color(0xFF3A1620),
    onErrorChip: Color(0xFFFFB4AB),
    track: Color(0xFF232134),
    toastBg: Color(0xFF26232B),
    toastFg: Color(0xFFF3EFFA),
    scrim: Color(0xCC05040A),
  );

  static const light = Pal(
    bg: Color(0xFFF4F6F8),
    rail: Color(0xFFECF0F4),
    surface: Color(0xFFFFFFFF),
    panel: Color(0xFFF5F8FA),
    input: Color(0xFFEDF2F6),
    strokeCard: Color(0xFFD8E0E8),
    strokeLine: Color(0xFFE3EAF0),
    strokeInput: Color(0xFFC9D4DE),
    hairline: Color(0xFFDCE5ED),
    text: Color(0xFF101A22),
    textSub: Color(0xFF4A5A68),
    textDim: Color(0xFF68798A),
    textFaint: Color(0xFF9AABB9),
    placeholder: Color(0xFF8FA0AF),
    primary: Color(0xFF0E8F84),
    onPrimary: Color(0xFFFFFFFF),
    primaryContainer: Color(0xFFD5F4F0),
    onPrimaryContainer: Color(0xFF064E48),
    secondaryContainer: Color(0xFFE4EBF2),
    onSecondaryContainer: Color(0xFF2C3A47),
    purple: Color(0xFF5A47B8),
    purpleContainer: Color(0xFFE6E0FB),
    onPurpleContainer: Color(0xFF2A1E63),
    warn: Color(0xFFB26A00),
    error: Color(0xFFC0392B),
    errorChip: Color(0xFFFBE2DE),
    onErrorChip: Color(0xFF7C1C12),
    track: Color(0xFFDCE5ED),
    toastBg: Color(0xFF1B2733),
    toastFg: Color(0xFFF4F8FB),
    scrim: Color(0x99101820),
  );

  static Pal of(BuildContext context) =>
      Theme.of(context).brightness == Brightness.dark ? dark : light;
}

/// 圆角阶梯：只允许这五档，避免全项目出现十几种半径。
class R {
  const R._();
  static const double chip = 6;
  static const double nav = 10;
  static const double field = 12;
  static const double card = 16;
  static const double hero = 20;
  static const double pill = 999;
}

/// 间距阶梯（4 的倍数，界面上只出现这些值）。
class S {
  const S._();
  static const double x1 = 4;
  static const double x2 = 8;
  static const double x3 = 12;
  static const double x4 = 16;
  static const double x5 = 20;
  static const double x6 = 24;
  static const double x7 = 28;
  static const double x8 = 32;
}