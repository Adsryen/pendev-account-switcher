import 'dart:math' as math;

import 'package:flutter/material.dart';

/// 品牌标记：一支斜放的钢笔 —— 笔身从右上到左下，笔尖指向左下。
///
/// 几何在归一化坐标里定义（笔尖朝下的本地坐标，整体旋转 45°），
/// 侧栏 34px、应用图标 1024px 用的是同一套轮廓，缩放不失真。
///
/// 中缝与呼吸孔用 [Path.combine] 做布尔减集，真正镂空，
/// 因此在黑底、透明底、任意底色上都不会出现"补丁色"。
class PenMark extends StatelessWidget {
  const PenMark({
    super.key,
    this.size = 36,
    this.badge = const Color(0xFF000000),
    this.ink = const Color(0xFFFFFFFF),
    this.inset = 0.055,
    this.radiusFactor = 0.22,
    this.border,
  });

  final double size;

  /// 底色。传 null 表示透明（例如深色侧栏里只留白色笔形）。
  final Color? badge;

  /// 笔的颜色。
  final Color ink;

  /// 图标四周留白比例。
  final double inset;
  final double radiusFactor;

  /// 可选描边，给黑底图标在深色任务栏上补一点轮廓。
  final Color? border;

  @override
  Widget build(BuildContext context) {
    return SizedBox(
      width: size,
      height: size,
      child: CustomPaint(
        painter: PenMarkPainter(
          badge: badge ?? const Color(0x00000000),
          drawBadge: badge != null,
          ink: ink,
          inset: inset,
          radiusFactor: radiusFactor,
          border: border,
        ),
      ),
    );
  }
}

class PenMarkPainter extends CustomPainter {
  PenMarkPainter({
    required this.badge,
    required this.ink,
    this.drawBadge = true,
    this.radiusFactor = 0.22,
    this.inset = 0.055,
    this.border,
  });

  final Color badge;
  final Color ink;
  final bool drawBadge;
  final double radiusFactor;
  final double inset;
  final Color? border;

  @override
  void paint(Canvas canvas, Size size) {
    final double s = size.shortestSide;
    final Rect box = Rect.fromLTWH(
      inset * s,
      inset * s,
      s * (1 - inset * 2),
      s * (1 - inset * 2),
    );
    final RRect badgeRect = RRect.fromRectAndRadius(
      box,
      Radius.circular(box.width * radiusFactor),
    );

    if (drawBadge) {
      canvas.drawRRect(badgeRect, Paint()..color = badge);
    }
    if (border != null) {
      canvas.drawRRect(
        badgeRect.deflate(s * 0.006),
        Paint()
          ..color = border!
          ..style = PaintingStyle.stroke
          ..strokeWidth = s * 0.014,
      );
    }

    // 本地坐标：笔尖朝下（+y），笔杆在上（-y）；整体顺时针转 45°，
    // 让笔尖落到左下、笔尾落到右上。
    canvas.save();
    canvas.translate(box.center.dx, box.center.dy);
    canvas.rotate(math.pi / 4);

    final double u = box.width;

    // 笔杆 + 笔握 + 笔尖合成一条路径，便于整体做镂空。
    final Path pen = Path()
      ..addRRect(RRect.fromRectAndRadius(
        Rect.fromLTRB(-0.150 * u, -0.620 * u, 0.150 * u, -0.060 * u),
        Radius.circular(0.070 * u),
      ))
      ..addRRect(RRect.fromRectAndRadius(
        Rect.fromLTRB(-0.132 * u, -0.075 * u, 0.132 * u, 0.095 * u),
        Radius.circular(0.028 * u),
      ))
      ..addPath(
        Path()
          ..moveTo(-0.118 * u, 0.085 * u)
          ..lineTo(0.118 * u, 0.085 * u)
          ..quadraticBezierTo(0.100 * u, 0.360 * u, 0.0, 0.640 * u)
          ..quadraticBezierTo(-0.100 * u, 0.360 * u, -0.118 * u, 0.085 * u)
          ..close(),
        Offset.zero,
      );

    // 中缝 + 呼吸孔：从笔形里减掉，形成钢笔笔尖的识别点。
    final Path cut = Path()
      ..addRect(Rect.fromLTRB(-0.020 * u, 0.170 * u, 0.020 * u, 0.610 * u))
      ..addOval(Rect.fromCircle(center: Offset(0, 0.150 * u), radius: 0.042 * u));

    final Path glyph = Path.combine(PathOperation.difference, pen, cut);
    canvas.drawPath(glyph, Paint()..color = ink);

    // 笔夹：靠近笔尾的一小段细条，让轮廓更像钢笔而不是一支梭。
    canvas.drawRRect(
      RRect.fromRectAndRadius(
        Rect.fromLTRB(0.055 * u, -0.600 * u, 0.092 * u, -0.300 * u),
        Radius.circular(0.018 * u),
      ),
      Paint()..color = ink,
    );

    canvas.restore();
  }

  @override
  bool shouldRepaint(covariant PenMarkPainter old) =>
      old.badge != badge ||
      old.ink != ink ||
      old.drawBadge != drawBadge ||
      old.border != border ||
      old.inset != inset ||
      old.radiusFactor != radiusFactor;
}