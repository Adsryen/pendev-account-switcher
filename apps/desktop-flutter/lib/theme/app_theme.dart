import 'package:flutter/material.dart';

import 'palette.dart';

/// 字体与字阶。中文用雅黑（Windows 自带，字形稳），数字/地址用等宽。
class T {
  const T._();

  static const String sans = 'Microsoft YaHei UI';
  static const String mono = 'Consolas';

  static const List<String> sansFallback = <String>[
    'Microsoft YaHei UI',
    'Microsoft YaHei',
    'Segoe UI',
    'Noto Sans SC',
    'sans-serif',
  ];

  static TextStyle _sans(double size, FontWeight weight, Color color,
          {double? height, double? letterSpacing}) =>
      TextStyle(
        fontFamily: sans,
        fontFamilyFallback: sansFallback,
        fontSize: size,
        fontWeight: weight,
        color: color,
        height: height,
        letterSpacing: letterSpacing,
        // 关掉数字等宽以外的修饰，保持与设计稿一致的行高观感
        leadingDistribution: TextLeadingDistribution.even,
      );

  /// 页面标题：22 / 700
  static TextStyle pageTitle(Color c) => _sans(22, FontWeight.w700, c, height: 1.2);

  /// 弹窗标题：19 / 700
  static TextStyle dialogTitle(Color c) => _sans(19, FontWeight.w700, c, height: 1.2);

  /// 大数字（额度 58 / 上标 20）
  static TextStyle heroNumber(Color c) => _sans(58, FontWeight.w700, c, height: 1.0);

  static TextStyle heroNumberSuffix(Color c) =>
      _sans(20, FontWeight.w700, c, height: 1.0);

  /// 卡片标题：14 / 700
  static TextStyle cardTitle(Color c) => _sans(14, FontWeight.w700, c, height: 1.3);

  /// 区块标题：13 / 700
  static TextStyle sectionTitle(Color c) => _sans(13, FontWeight.w700, c, height: 1.3);

  /// 正文：13 / 400
  static TextStyle body(Color c) => _sans(13, FontWeight.w400, c, height: 1.35);

  /// 正文加粗：13 / 600
  static TextStyle bodyStrong(Color c) => _sans(13, FontWeight.w600, c, height: 1.35);

  /// 名称：15 / 600（卡片主名）
  static TextStyle name(Color c) => _sans(15, FontWeight.w600, c, height: 1.2);

  /// 小字：11 / 400
  static TextStyle small(Color c) => _sans(11, FontWeight.w400, c, height: 1.35);

  /// 小字加粗：11 / 600
  static TextStyle smallStrong(Color c) => _sans(11, FontWeight.w600, c, height: 1.3);

  /// 标签：10 / 400
  static TextStyle caption(Color c) => _sans(10, FontWeight.w400, c, height: 1.3);

  /// 等宽：10 / 700（HUD 表头）
  static TextStyle monoLabel(Color c, {double size = 10}) =>
      _mono(size, FontWeight.w700, c);

  /// 等宽正文：11 / 400
  static TextStyle monoText(Color c, {double size = 11, FontWeight weight = FontWeight.w400}) =>
      _mono(size, weight, c);

  static TextStyle _mono(double size, FontWeight weight, Color c) => TextStyle(
        fontFamily: mono,
        fontFamilyFallback: const <String>['Cascadia Mono', 'Consolas', 'Courier New', 'monospace'],
        fontSize: size,
        fontWeight: weight,
        color: c,
        height: 1.32,
        letterSpacing: 0.2,
        leadingDistribution: TextLeadingDistribution.even,
      );
}

/// 应用主题。
ThemeData buildTheme(Brightness brightness) {
  final Pal p = brightness == Brightness.dark ? Pal.dark : Pal.light;
  final ColorScheme scheme = ColorScheme(
    brightness: brightness,
    primary: p.primary,
    onPrimary: p.onPrimary,
    primaryContainer: p.primaryContainer,
    onPrimaryContainer: p.onPrimaryContainer,
    secondary: p.purple,
    onSecondary: Colors.white,
    secondaryContainer: p.secondaryContainer,
    onSecondaryContainer: p.onSecondaryContainer,
    tertiary: p.warn,
    onTertiary: p.bg,
    error: p.error,
    onError: Colors.white,
    errorContainer: p.errorChip,
    onErrorContainer: p.onErrorChip,
    surface: p.surface,
    onSurface: p.text,
    onSurfaceVariant: p.textSub,
    surfaceContainerLowest: p.bg,
    surfaceContainerLow: p.surface,
    surfaceContainer: p.panel,
    surfaceContainerHigh: p.input,
    surfaceContainerHighest: p.input,
    outline: p.strokeInput,
    outlineVariant: p.strokeCard,
    shadow: Colors.black,
    scrim: p.scrim,
    inverseSurface: p.toastBg,
    onInverseSurface: p.toastFg,
    inversePrimary: p.onPrimaryContainer,
  );

  final ThemeData base = ThemeData(
    useMaterial3: true,
    brightness: brightness,
    colorScheme: scheme,
    scaffoldBackgroundColor: p.bg,
    canvasColor: p.bg,
    dividerColor: p.hairline,
    splashFactory: InkSparkle.splashFactory,
    visualDensity: VisualDensity.compact,
  );

  return base.copyWith(
    textTheme: base.textTheme.apply(
      fontFamily: T.sans,
      fontFamilyFallback: T.sansFallback,
      bodyColor: p.text,
      displayColor: p.text,
    ),
    iconTheme: IconThemeData(color: p.textDim, size: 18),
    dividerTheme: DividerThemeData(color: p.hairline, thickness: 1, space: 1),
    tooltipTheme: TooltipThemeData(
      waitDuration: const Duration(milliseconds: 400),
      decoration: BoxDecoration(
        color: p.input,
        borderRadius: BorderRadius.circular(R.chip),
        border: Border.all(color: p.strokeInput),
      ),
      textStyle: T.small(p.text),
    ),
    scrollbarTheme: ScrollbarThemeData(
      thickness: WidgetStateProperty.all(6),
      radius: const Radius.circular(3),
      thumbColor: WidgetStateProperty.resolveWith((Set<WidgetState> s) =>
          s.contains(WidgetState.hovered) ? p.strokeInput : p.hairline),
      trackColor: WidgetStateProperty.all(Colors.transparent),
    ),
    textSelectionTheme: TextSelectionThemeData(
      cursorColor: p.primary,
      selectionColor: p.primary.withValues(alpha: 0.28),
      selectionHandleColor: p.primary,
    ),
    inputDecorationTheme: InputDecorationTheme(
      isDense: true,
      filled: true,
      fillColor: p.input,
      hintStyle: T.body(p.placeholder),
      contentPadding: const EdgeInsets.symmetric(horizontal: S.x3, vertical: 12),
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(R.field),
        borderSide: BorderSide(color: p.strokeInput),
      ),
      enabledBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(R.field),
        borderSide: BorderSide(color: p.strokeInput),
      ),
      focusedBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(R.field),
        borderSide: BorderSide(color: p.primary, width: 1.4),
      ),
      errorBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(R.field),
        borderSide: BorderSide(color: p.error),
      ),
    ),
    snackBarTheme: SnackBarThemeData(
      backgroundColor: p.toastBg,
      contentTextStyle: T.body(p.toastFg),
      behavior: SnackBarBehavior.floating,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(R.field)),
    ),
    dialogTheme: DialogThemeData(
      backgroundColor: p.bg,
      surfaceTintColor: Colors.transparent,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(28),
        side: BorderSide(color: p.strokeCard),
      ),
    ),
  );
}