import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../theme/app_theme.dart';
import '../theme/palette.dart';

/// 科技版组件库。所有页面只从这里取控件，避免各页自己造一套尺寸和描边。
///
/// 约定：
/// - 卡片 = surface + 1px strokeCard 描边 + R.card 圆角；
/// - 输入框 = input + 1px strokeInput 描边 + R.field 圆角，高 44；
/// - 按钮 = 44/40 高、pill 圆角；主色按钮用 primary/onPrimary；
/// - 数字与地址一律等宽字体（T.monoText / T.monoLabel）。

/// 四角 L 形角标，给 hero 卡片一点 HUD 感。
class CornerTicks extends StatelessWidget {
  const CornerTicks({super.key, this.inset = 14, this.length = 16, this.color});

  final double inset;
  final double length;
  final Color? color;

  @override
  Widget build(BuildContext context) {
    final Color c = (color ?? Pal.of(context).primary).withValues(alpha: 0.55);
    Widget bar(double w, double h) => Container(width: w, height: h, color: c);
    return IgnorePointer(
      child: Stack(
        children: <Widget>[
          Positioned(left: inset, top: inset, child: bar(length, 1)),
          Positioned(left: inset, top: inset, child: bar(1, length)),
          Positioned(right: inset, top: inset, child: bar(length, 1)),
          Positioned(right: inset, top: inset, child: bar(1, length)),
          Positioned(left: inset, bottom: inset, child: bar(length, 1)),
          Positioned(left: inset, bottom: inset, child: bar(1, length)),
          Positioned(right: inset, bottom: inset, child: bar(length, 1)),
          Positioned(right: inset, bottom: inset, child: bar(1, length)),
        ],
      ),
    );
  }
}

/// 基础卡片。
class TechCard extends StatelessWidget {
  const TechCard({
    super.key,
    required this.child,
    this.padding = const EdgeInsets.symmetric(horizontal: S.x5, vertical: S.x4),
    this.fill,
    this.stroke,
    this.radius = R.card,
    this.cornerTicks = false,
    this.onTap,
    this.clip = false,
  });

  final Widget child;
  final EdgeInsetsGeometry padding;
  final Color? fill;
  final Color? stroke;
  final double radius;
  final bool cornerTicks;
  final VoidCallback? onTap;
  final bool clip;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    Widget body = Container(
      decoration: BoxDecoration(
        color: fill ?? p.surface,
        borderRadius: BorderRadius.circular(radius),
        border: Border.all(color: stroke ?? p.strokeCard),
      ),
      padding: padding,
      child: child,
    );
    if (cornerTicks) {
      // passthrough 让 Stack 以卡片本体为尺寸，四个角标再铺满它；
      // 直接套一个只含 Positioned 的 Stack 会因为没有边界约束而断言失败。
      body = Stack(
        fit: StackFit.passthrough,
        children: <Widget>[
          body,
          const Positioned.fill(child: CornerTicks()),
        ],
      );
    }
    if (clip) {
      body = ClipRRect(borderRadius: BorderRadius.circular(radius), child: body);
    }
    if (onTap != null) {
      body = Material(
        color: Colors.transparent,
        child: InkWell(
          borderRadius: BorderRadius.circular(radius),
          onTap: onTap,
          child: body,
        ),
      );
    }
    return body;
  }
}

/// 带标题行的区块卡片：标题 14/700 + 右侧等宽小标签，内容自动 12 间距。
class TechSectionCard extends StatelessWidget {
  const TechSectionCard({
    super.key,
    required this.title,
    this.tag,
    required this.children,
    this.fill,
    this.stroke,
    this.padding,
    this.crossAxisAlignment = CrossAxisAlignment.stretch,
  });

  final String title;
  final String? tag;
  final List<Widget> children;
  final Color? fill;
  final Color? stroke;
  final EdgeInsetsGeometry? padding;
  final CrossAxisAlignment crossAxisAlignment;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final List<Widget> stack = <Widget>[];
    stack.add(Row(
      children: <Widget>[
        Text(title, style: T.cardTitle(p.text)),
        if (tag != null && tag!.isNotEmpty) ...<Widget>[
          const SizedBox(width: 10),
          Flexible(
            child: Text(
              tag!,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: T.monoLabel(p.textDim, size: 10),
            ),
          ),
        ],
      ],
    ));
    for (final Widget child in children) {
      stack.add(const SizedBox(height: S.x3));
      stack.add(child);
    }
    return TechCard(
      fill: fill,
      stroke: stroke,
      padding: padding ?? const EdgeInsets.symmetric(horizontal: S.x5, vertical: S.x4),
      child: Column(crossAxisAlignment: crossAxisAlignment, children: stack),
    );
  }
}

/// 按钮形态。
enum TechButtonVariant { filled, tonal, text, danger, disabled, outline }

class TechButton extends StatefulWidget {
  const TechButton({
    super.key,
    required this.label,
    this.onPressed,
    this.variant = TechButtonVariant.tonal,
    this.icon,
    this.height = 44,
    this.compact = false,
    this.expand = false,
    this.tooltip,
  });

  final String label;
  final VoidCallback? onPressed;
  final TechButtonVariant variant;
  final IconData? icon;
  final double height;
  final bool compact;
  final bool expand;
  final String? tooltip;

  @override
  State<TechButton> createState() => _TechButtonState();
}

class _TechButtonState extends State<TechButton> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final bool enabled =
        widget.onPressed != null && widget.variant != TechButtonVariant.disabled;

    late Color bg;
    late Color fg;
    Color? border;
    switch (widget.variant) {
      case TechButtonVariant.filled:
        bg = p.primary;
        fg = p.onPrimary;
      case TechButtonVariant.tonal:
        bg = p.secondaryContainer;
        fg = p.onSecondaryContainer;
      case TechButtonVariant.text:
        bg = Colors.transparent;
        fg = p.primary;
      case TechButtonVariant.danger:
        bg = Colors.transparent;
        fg = p.error;
      case TechButtonVariant.outline:
        bg = Colors.transparent;
        fg = p.text;
        border = p.strokeInput;
      case TechButtonVariant.disabled:
        bg = p.input;
        fg = p.textSub;
    }

    if (_hover && enabled) {
      bg = Color.alphaBlend(
        (widget.variant == TechButtonVariant.filled ? Colors.black : fg)
            .withValues(alpha: widget.variant == TechButtonVariant.filled ? 0.10 : 0.08),
        bg,
      );
    }
    if (!enabled && widget.variant != TechButtonVariant.disabled) {
      bg = p.input;
      fg = p.textSub;
      border = null;
    }

    final double fontSize = widget.compact ? 12.5 : 13;
    final Widget content = Row(
      mainAxisSize: widget.expand ? MainAxisSize.max : MainAxisSize.min,
      mainAxisAlignment: MainAxisAlignment.center,
      children: <Widget>[
        if (widget.icon != null) ...<Widget>[
          Icon(widget.icon, size: widget.compact ? 16 : 18, color: fg),
          const SizedBox(width: 6),
        ],
        Flexible(
          child: Text(
            widget.label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontFamily: T.sans,
              fontFamilyFallback: T.sansFallback,
              fontSize: fontSize,
              fontWeight: FontWeight.w600,
              color: fg,
              height: 1.2,
            ),
          ),
        ),
      ],
    );

    Widget button = AnimatedContainer(
      duration: const Duration(milliseconds: 120),
      height: widget.height,
      padding: EdgeInsets.symmetric(horizontal: widget.compact ? 14 : 16),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(R.pill),
        border: border == null ? null : Border.all(color: border),
      ),
      // 不设 alignment：Container 一旦带 alignment 就会撑满父约束宽度，
      // 放进 Wrap 时每个按钮都会独占一行。
      child: Center(widthFactor: 1, heightFactor: 1, child: content),
    );

    button = MouseRegion(
      cursor: enabled ? SystemMouseCursors.click : SystemMouseCursors.basic,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: enabled ? widget.onPressed : null,
        behavior: HitTestBehavior.opaque,
        child: button,
      ),
    );

    if (widget.expand) {
      button = SizedBox(width: double.infinity, child: button);
    }
    if (widget.tooltip != null) {
      button = Tooltip(message: widget.tooltip!, child: button);
    }
    return button;
  }
}

/// 圆形图标按钮（⋯、刷新、新增）。
class TechIconButton extends StatefulWidget {
  const TechIconButton({
    super.key,
    required this.icon,
    this.onPressed,
    this.size = 34,
    this.filled = false,
    this.tooltip,
    this.color,
  });

  final IconData icon;
  final VoidCallback? onPressed;
  final double size;
  final bool filled;
  final String? tooltip;
  final Color? color;

  @override
  State<TechIconButton> createState() => _TechIconButtonState();
}

class _TechIconButtonState extends State<TechIconButton> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Color ink = widget.color ?? (widget.filled ? p.text : p.textDim);
    final Color bg = widget.filled
        ? (_hover ? p.strokeCard : p.input)
        : (_hover ? p.input : Colors.transparent);
    Widget child = Container(
      width: widget.size,
      height: widget.size,
      decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(R.pill)),
      alignment: Alignment.center,
      child: Icon(widget.icon, size: widget.size * 0.5, color: ink),
    );
    child = MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(onTap: widget.onPressed, child: child),
    );
    if (widget.tooltip != null) {
      child = Tooltip(message: widget.tooltip!, child: child);
    }
    return child;
  }
}

/// 胶囊动作（输入框右侧的「显示」「复制」）。
class TechChipAction extends StatelessWidget {
  const TechChipAction({super.key, required this.label, this.onTap, this.icon});

  final String label;
  final VoidCallback? onTap;
  final IconData? icon;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        onTap: onTap,
        child: Container(
          height: 24,
          padding: const EdgeInsets.symmetric(horizontal: 10),
          decoration: BoxDecoration(
            color: p.panel,
            borderRadius: BorderRadius.circular(R.pill),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              if (icon != null) ...<Widget>[
                Icon(icon, size: 13, color: p.textSub),
                const SizedBox(width: 4),
              ],
              Text(label, style: T.smallStrong(p.textSub)),
            ],
          ),
        ),
      ),
    );
  }
}

/// 带标签的输入框。`obscure` 由外部掌握，右侧动作通过 [suffix] 传入。
class TechField extends StatefulWidget {
  const TechField({
    super.key,
    required this.label,
    this.controller,
    this.hint,
    this.obscure = false,
    this.suffix,
    this.enabled = true,
    this.error,
    this.mono = false,
    this.onChanged,
    this.onSubmitted,
    this.height = 44,
    this.width,
    this.prefixIcon,
  });

  final String label;
  final TextEditingController? controller;
  final String? hint;
  final bool obscure;
  final Widget? suffix;
  final bool enabled;
  final String? error;
  final bool mono;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onSubmitted;
  final double height;
  final double? width;
  final IconData? prefixIcon;

  @override
  State<TechField> createState() => _TechFieldState();
}

class _TechFieldState extends State<TechField> {
  final FocusNode _focus = FocusNode();
  bool _focused = false;

  @override
  void initState() {
    super.initState();
    _focus.addListener(() => setState(() => _focused = _focus.hasFocus));
  }

  @override
  void dispose() {
    _focus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Color border = widget.error != null
        ? p.error
        : _focused
            ? p.primary
            : p.strokeInput;
    final TextStyle style = widget.mono
        ? T.monoText(widget.enabled ? p.text : p.textSub, size: 12.5)
        : TextStyle(
            fontFamily: T.sans,
            fontFamilyFallback: T.sansFallback,
            fontSize: 12.5,
            color: widget.enabled ? p.text : p.textSub,
            height: 1.3,
          );

    final Widget box = Container(
      height: widget.height,
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 0),
      decoration: BoxDecoration(
        color: widget.enabled ? p.input : p.panel,
        borderRadius: BorderRadius.circular(R.field),
        border: Border.all(color: border, width: _focused || widget.error != null ? 1.4 : 1),
      ),
      child: Row(
        children: <Widget>[
          if (widget.prefixIcon != null) ...<Widget>[
            Icon(widget.prefixIcon, size: 15, color: p.textDim),
            const SizedBox(width: 8),
          ],
          Expanded(
            child: TextField(
              controller: widget.controller,
              focusNode: _focus,
              enabled: widget.enabled,
              obscureText: widget.obscure,
              style: style,
              cursorColor: p.primary,
              cursorWidth: 1.4,
              onChanged: widget.onChanged,
              onSubmitted: widget.onSubmitted,
              decoration: InputDecoration(
                isDense: true,
                border: InputBorder.none,
                enabledBorder: InputBorder.none,
                focusedBorder: InputBorder.none,
                disabledBorder: InputBorder.none,
                filled: false,
                contentPadding: EdgeInsets.zero,
                hintText: widget.hint,
                hintStyle: style.copyWith(color: p.placeholder),
              ),
            ),
          ),
          if (widget.suffix != null) ...<Widget>[
            const SizedBox(width: 8),
            widget.suffix!,
          ],
        ],
      ),
    );

    return SizedBox(
      width: widget.width,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Text(widget.label, style: T.small(p.textSub)),
          const SizedBox(height: 6),
          box,
          if (widget.error != null) ...<Widget>[
            const SizedBox(height: 4),
            Text(widget.error!, style: T.small(p.error)),
          ],
        ],
      ),
    );
  }
}

/// 内联展开的下拉：展开面板在字段下方撑开父布局，不依赖浮层，不会被后面的兄弟节点盖住。
class TechDropdown<V> extends StatefulWidget {
  const TechDropdown({
    super.key,
    required this.label,
    required this.value,
    required this.items,
    required this.onSelected,
    this.width,
    this.mono = false,
    this.enabled = true,
    this.hintOf,
  });

  final String label;
  final String value;
  final List<V> items;
  final ValueChanged<V> onSelected;
  final double? width;
  final bool mono;
  final bool enabled;
  final String Function(V item)? hintOf;

  @override
  State<TechDropdown<V>> createState() => _TechDropdownState<V>();
}

class _TechDropdownState<V> extends State<TechDropdown<V>> {
  bool _open = false;
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Widget field = MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.enabled ? () => setState(() => _open = !_open) : null,
        child: Container(
          height: 44,
          padding: const EdgeInsets.only(left: 14, right: 10),
          decoration: BoxDecoration(
            color: widget.enabled ? p.input : p.panel,
            borderRadius: BorderRadius.circular(R.field),
            border: Border.all(
              color: _open ? p.primary : (_hover ? p.strokeInput : p.strokeInput),
              width: _open ? 1.4 : 1,
            ),
          ),
          child: Row(
            children: <Widget>[
              Expanded(
                child: Text(
                  widget.value,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: widget.mono
                      ? T.monoText(p.text, size: 12.5)
                      : TextStyle(
                          fontFamily: T.sans,
                          fontFamilyFallback: T.sansFallback,
                          fontSize: 12.5,
                          color: p.text,
                        ),
                ),
              ),
              AnimatedRotation(
                turns: _open ? 0.5 : 0,
                duration: const Duration(milliseconds: 140),
                child: Icon(Icons.keyboard_arrow_down, size: 18, color: p.textDim),
              ),
            ],
          ),
        ),
      ),
    );

    return SizedBox(
      width: widget.width,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Text(widget.label, style: T.small(p.textSub)),
          const SizedBox(height: 6),
          field,
          if (_open)
            Padding(
              padding: const EdgeInsets.only(top: 6),
              child: Container(
                decoration: BoxDecoration(
                  color: p.panel,
                  borderRadius: BorderRadius.circular(R.nav),
                  border: Border.all(color: p.strokeInput),
                ),
                padding: const EdgeInsets.symmetric(vertical: 6),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  mainAxisSize: MainAxisSize.min,
                  children: <Widget>[
                    for (final V item in widget.items)
                      _DropdownRow(
                        label: item.toString(),
                        hint: widget.hintOf?.call(item),
                        selected: item.toString() == widget.value,
                        mono: widget.mono,
                        onTap: () {
                          widget.onSelected(item);
                          setState(() => _open = false);
                        },
                      ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}

class _DropdownRow extends StatefulWidget {
  const _DropdownRow({
    required this.label,
    required this.selected,
    required this.onTap,
    required this.mono,
    this.hint,
  });

  final String label;
  final String? hint;
  final bool selected;
  final bool mono;
  final VoidCallback onTap;

  @override
  State<_DropdownRow> createState() => _DropdownRowState();
}

class _DropdownRowState extends State<_DropdownRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Color bg = widget.selected
        ? p.primaryContainer
        : (_hover ? p.input : Colors.transparent);
    final Color fg = widget.selected ? p.onPrimaryContainer : p.textSub;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.onTap,
        child: Container(
          color: bg,
          padding: EdgeInsets.symmetric(
            horizontal: 14,
            vertical: widget.hint == null ? 8 : 6,
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              Text(
                widget.label,
                style: widget.mono
                    ? T.monoText(fg, size: 11.5)
                    : TextStyle(
                        fontFamily: T.sans,
                        fontFamilyFallback: T.sansFallback,
                        fontSize: 12,
                        color: fg,
                      ),
              ),
              if (widget.hint != null) ...<Widget>[
                const SizedBox(height: 2),
                Text(widget.hint!, style: T.caption(p.textDim)),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

/// 开关（40×24）。
class TechSwitch extends StatelessWidget {
  const TechSwitch({super.key, required this.value, this.onChanged, this.enabled = true});

  final bool value;
  final ValueChanged<bool>? onChanged;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Color track = value ? p.primary : p.input;
    final Color knob = value ? p.onPrimary : p.textDim;
    return MouseRegion(
      cursor: enabled ? SystemMouseCursors.click : SystemMouseCursors.basic,
      child: GestureDetector(
        onTap: enabled && onChanged != null ? () => onChanged!(!value) : null,
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 140),
          width: 40,
          height: 24,
          decoration: BoxDecoration(
            color: track,
            borderRadius: BorderRadius.circular(R.pill),
            border: Border.all(color: value ? p.primary : p.strokeInput),
          ),
          child: AnimatedAlign(
            duration: const Duration(milliseconds: 140),
            curve: Curves.easeOut,
            alignment: value ? Alignment.centerRight : Alignment.centerLeft,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 3),
              child: Container(
                width: 18,
                height: 18,
                decoration: BoxDecoration(color: knob, shape: BoxShape.circle),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// 一行开关：左侧标题 + 说明，右侧开关。
class TechSwitchRow extends StatelessWidget {
  const TechSwitchRow({
    super.key,
    required this.title,
    this.subtitle,
    required this.value,
    this.onChanged,
  });

  final String title;
  final String? subtitle;
  final bool value;
  final ValueChanged<bool>? onChanged;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Row(
      children: <Widget>[
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              Text(title, style: T.body(p.text)),
              if (subtitle != null) ...<Widget>[
                const SizedBox(height: 2),
                Text(subtitle!, style: T.small(p.textSub)),
              ],
            ],
          ),
        ),
        const SizedBox(width: 12),
        TechSwitch(value: value, onChanged: onChanged),
      ],
    );
  }
}

/// 徽标。tone 决定底色与文字色。
enum TechChipTone { primary, purple, neutral, error, outline }

class TechChip extends StatelessWidget {
  const TechChip({super.key, required this.label, this.tone = TechChipTone.neutral, this.mono = false});

  final String label;
  final TechChipTone tone;
  final bool mono;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    late Color bg;
    late Color fg;
    Color? border;
    switch (tone) {
      case TechChipTone.primary:
        bg = p.primaryContainer;
        fg = p.onPrimaryContainer;
        border = p.primary;
      case TechChipTone.purple:
        bg = p.purpleContainer;
        fg = p.onPurpleContainer;
      case TechChipTone.neutral:
        bg = p.input;
        fg = p.textSub;
      case TechChipTone.error:
        bg = p.errorChip;
        fg = p.onErrorChip;
      case TechChipTone.outline:
        bg = Colors.transparent;
        fg = p.textDim;
        border = p.strokeCard;
    }
    return Container(
      height: 24,
      padding: const EdgeInsets.symmetric(horizontal: 10),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(R.chip),
        border: border == null ? null : Border.all(color: border),
      ),
      // 同上：不用 alignment，否则在 Wrap 里会撑满整行。
      child: Center(
        widthFactor: 1,
        heightFactor: 1,
        child: Text(
          label,
          style: mono ? T.monoText(fg, size: 10, weight: FontWeight.w700) : T.smallStrong(fg),
        ),
      ),
    );
  }
}

/// 20 段额度刻度尺。0..limit 有值，warnAt 之后转预警色。
class QuotaMeter extends StatelessWidget {
  const QuotaMeter({
    super.key,
    required this.used,
    this.limit = 20,
    this.height = 12,
    this.gap = 5,
    this.barColor,
    this.warnThreshold,
    this.radius,
  });

  final int used;
  final int limit;
  final double height;
  final double gap;
  final Color? barColor;
  final double? warnThreshold;
  final double? radius;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final int total = limit <= 0 ? 20 : limit;
    final double threshold = warnThreshold ?? total * 0.8;
    final Color bar = barColor ?? p.purple;
    return Row(
      children: <Widget>[
        for (int i = 0; i < total; i++) ...<Widget>[
          if (i > 0) SizedBox(width: gap),
          Expanded(
            child: Container(
              height: height,
              decoration: BoxDecoration(
                color: i < used
                    ? (i >= threshold ? p.warn : bar)
                    : p.track,
                borderRadius: BorderRadius.circular(radius ?? height / 2),
              ),
            ),
          ),
        ],
      ],
    );
  }
}

/// 无数据时的细轨道。
class TrackLine extends StatelessWidget {
  const TrackLine({super.key, this.height = 2});

  final double height;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      height: height,
      decoration: BoxDecoration(color: p.hairline, borderRadius: BorderRadius.circular(height / 2)),
    );
  }
}

/// 日志面板：等宽行，固定高度内滚动。
class TechLogPanel extends StatelessWidget {
  const TechLogPanel({super.key, required this.children, this.height = 150, this.padding});

  final List<Widget> children;
  final double height;
  final EdgeInsetsGeometry? padding;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      height: height,
      decoration: BoxDecoration(
        color: p.panel,
        borderRadius: BorderRadius.circular(R.field),
        border: Border.all(color: p.strokeInput),
      ),
      padding: padding ?? const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Scrollbar(
        child: ListView(
          padding: EdgeInsets.zero,
          children: <Widget>[
            for (int i = 0; i < children.length; i++) ...<Widget>[
              if (i > 0) const SizedBox(height: 4),
              children[i],
            ],
          ],
        ),
      ),
    );
  }
}

/// 日志单行：时间 + 内容。
class TechLogLine extends StatelessWidget {
  const TechLogLine({super.key, this.time, required this.message, this.messageColor, this.mono = true});

  final String? time;
  final String message;
  final Color? messageColor;
  final bool mono;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final TextStyle style = mono ? T.monoText(p.text, size: 11) : T.small(p.text);
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        if (time != null) ...<Widget>[
          SizedBox(
            width: 62,
            child: Text(time!, style: T.monoText(p.textDim, size: 11)),
          ),
        ],
        Expanded(
          child: Text(
            message,
            style: style.copyWith(color: messageColor ?? p.text),
          ),
        ),
      ],
    );
  }
}

/// 单选选项块（52 高，选中用 primaryContainer + 选中态描边）。
class TechRadioOption extends StatelessWidget {
  const TechRadioOption({
    super.key,
    required this.selected,
    required this.title,
    this.subtitle,
    this.onTap,
    this.width,
    this.monoTitle = true,
  });

  final bool selected;
  final String title;
  final String? subtitle;
  final VoidCallback? onTap;
  final double? width;
  final bool monoTitle;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    final Color fg = selected ? p.onPrimaryContainer : p.text;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        onTap: onTap,
        child: Container(
          width: width,
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
          constraints: const BoxConstraints(minHeight: 52),
          decoration: BoxDecoration(
            color: selected ? p.primaryContainer : p.panel,
            borderRadius: BorderRadius.circular(R.field),
            border: Border.all(
              color: selected ? p.primary : p.strokeCard,
              width: selected ? 1.4 : 1,
            ),
          ),
          child: Row(
            children: <Widget>[
              Icon(
                selected ? Icons.radio_button_checked : Icons.radio_button_unchecked,
                size: 18,
                color: selected ? p.primary : p.textDim,
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: <Widget>[
                    Text(
                      title,
                      style: monoTitle
                          ? T.monoText(fg, size: 12, weight: FontWeight.w600)
                          : T.bodyStrong(fg),
                    ),
                    if (subtitle != null) ...<Widget>[
                      const SizedBox(height: 2),
                      Text(subtitle!, style: T.small(p.textSub)),
                    ],
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// 数量步进器（- N +）。
class TechStepper extends StatelessWidget {
  const TechStepper({
    super.key,
    required this.value,
    required this.onChanged,
    this.min = 1,
    this.max = 20,
    this.width,
  });

  final int value;
  final ValueChanged<int> onChanged;
  final int min;
  final int max;
  final double? width;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    Widget button(IconData icon, VoidCallback? tap) => MouseRegion(
          cursor: SystemMouseCursors.click,
          child: GestureDetector(
            onTap: tap,
            child: Container(
              width: 32,
              height: 32,
              decoration: BoxDecoration(color: p.panel, borderRadius: BorderRadius.circular(R.pill)),
              alignment: Alignment.center,
              child: Icon(icon, size: 16, color: tap == null ? p.textFaint : p.text),
            ),
          ),
        );
    return Container(
      width: width,
      height: 44,
      padding: const EdgeInsets.symmetric(horizontal: 6),
      decoration: BoxDecoration(color: p.input, borderRadius: BorderRadius.circular(R.field)),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: <Widget>[
          button(Icons.remove, value > min ? () => onChanged(value - 1) : null),
          Text(
            '$value',
            style: T.monoText(p.text, size: 14, weight: FontWeight.w700),
          ),
          button(Icons.add, value < max ? () => onChanged(value + 1) : null),
        ],
      ),
    );
  }
}

/// 页头：标题 + 说明 + 右侧动作区。
class PageHeader extends StatelessWidget {
  const PageHeader({super.key, required this.title, this.subtitle, this.actions = const <Widget>[]});

  final String title;
  final String? subtitle;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(S.x7, S.x6, S.x6, 0),
      child: SizedBox(
        height: 56,
        child: Row(
          children: <Widget>[
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisAlignment: MainAxisAlignment.center,
                children: <Widget>[
                  Text(title, style: T.pageTitle(p.text)),
                  if (subtitle != null) ...<Widget>[
                    const SizedBox(height: 2),
                    Text(
                      subtitle!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: T.small(p.textSub),
                    ),
                  ],
                ],
              ),
            ),
            for (final Widget action in actions) ...<Widget>[
              const SizedBox(width: 10),
              action,
            ],
          ],
        ),
      ),
    );
  }
}

/// 状态徽标：圆点 + 文本。
class TechStatusPill extends StatelessWidget {
  const TechStatusPill({
    super.key,
    required this.label,
    this.tone = TechChipTone.neutral,
    this.icon = Icons.circle,
  });

  final String label;
  final TechChipTone tone;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    late Color bg;
    late Color fg;
    switch (tone) {
      case TechChipTone.primary:
        bg = p.primaryContainer;
        fg = p.onPrimaryContainer;
      case TechChipTone.purple:
        bg = p.purpleContainer;
        fg = p.onPurpleContainer;
      case TechChipTone.error:
        bg = p.errorChip;
        fg = p.onErrorChip;
      case TechChipTone.outline:
        bg = Colors.transparent;
        fg = p.textDim;
      case TechChipTone.neutral:
        bg = p.panel;
        fg = p.textSub;
    }
    return Container(
      height: 28,
      padding: const EdgeInsets.symmetric(horizontal: 12),
      decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(R.pill)),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Icon(icon, size: 13, color: fg),
          const SizedBox(width: 6),
          Text(label, style: T.smallStrong(fg)),
        ],
      ),
    );
  }
}

/// 空态块。
class EmptyState extends StatelessWidget {
  const EmptyState({
    super.key,
    required this.title,
    this.subtitle,
    this.icon = Icons.inbox_outlined,
    this.actions = const <Widget>[],
    this.height = 300,
  });

  final String title;
  final String? subtitle;
  final IconData icon;
  final List<Widget> actions;
  final double height;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      height: height,
      decoration: BoxDecoration(
        color: p.surface,
        borderRadius: BorderRadius.circular(R.card),
        border: Border.all(color: p.strokeCard),
      ),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: <Widget>[
          Icon(icon, size: 30, color: p.textDim),
          const SizedBox(height: 10),
          Text(title, style: T.bodyStrong(p.text)),
          if (subtitle != null) ...<Widget>[
            const SizedBox(height: 4),
            Text(subtitle!, style: T.small(p.textSub)),
          ],
          if (actions.isNotEmpty) ...<Widget>[
            const SizedBox(height: 14),
            Row(mainAxisAlignment: MainAxisAlignment.center, children: _withGaps(actions)),
          ],
        ],
      ),
    );
  }

  static List<Widget> _withGaps(List<Widget> items) {
    final List<Widget> out = <Widget>[];
    for (int i = 0; i < items.length; i++) {
      if (i > 0) out.add(const SizedBox(width: 10));
      out.add(items[i]);
    }
    return out;
  }
}

/// 骨架屏条。
class SkeletonBlock extends StatelessWidget {
  const SkeletonBlock({super.key, this.width = 240, this.height = 12});

  final double width;
  final double height;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      width: width,
      height: height,
      decoration: BoxDecoration(color: p.input, borderRadius: BorderRadius.circular(height / 2)),
    );
  }
}

/// 轻提示（Toast 形态，贴在窗口底部）。
class TechToastBar extends StatelessWidget {
  const TechToastBar({super.key, required this.message, this.icon = Icons.check_circle_outline, this.trailing});

  final String message;
  final IconData icon;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Container(
      height: 44,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      decoration: BoxDecoration(color: p.toastBg, borderRadius: BorderRadius.circular(R.field)),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Icon(icon, size: 17, color: p.primary),
          const SizedBox(width: 8),
          Flexible(child: Text(message, style: T.small(p.toastFg))),
          if (trailing != null) ...<Widget>[const SizedBox(width: 10), trailing!],
        ],
      ),
    );
  }
}

/// 一行「标签 : 值」，值默认等宽。
class KeyValueRow extends StatelessWidget {
  const KeyValueRow({super.key, required this.label, required this.value, this.valueColor, this.mono = true});

  final String label;
  final String value;
  final Color? valueColor;
  final bool mono;

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return Row(
      children: <Widget>[
        Text(label, style: T.small(p.textSub)),
        const Spacer(),
        Text(
          value,
          style: mono
              ? T.monoText(valueColor ?? p.text, size: 11.5, weight: FontWeight.w600)
              : T.smallStrong(valueColor ?? p.text),
        ),
      ],
    );
  }
}

/// 复制到剪贴板并给出反馈。
Future<void> copyText(BuildContext context, String value, String what) async {
  await Clipboard.setData(ClipboardData(text: value));
  if (!context.mounted) return;
  ScaffoldMessenger.of(context)
    ..clearSnackBars()
    ..showSnackBar(SnackBar(content: Text('已复制$what'), duration: const Duration(seconds: 2)));
}