import 'dart:io';
import 'dart:typed_data';
import 'dart:ui' as ui;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pen_accounts/theme/app_theme.dart';
import 'package:pen_accounts/widgets/pen_mark.dart';

/// 涓€娆℃€у鍑鸿剼鏈細鎶?PenMark 娓叉煋鎴?1024px PNG锛屼緵鐢熸垚 .ico 鐢ㄣ€?/// 杩愯锛歠lutter test test/mark_export_test.dart
void main() {
  testWidgets('export pen mark png', (WidgetTester tester) async {
    tester.view.physicalSize = const Size(400, 400);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final GlobalKey key = GlobalKey();
    await tester.pumpWidget(
      MaterialApp(
        debugShowCheckedModeBanner: false,
        theme: buildTheme(Brightness.dark),
        home: Center(
          child: RepaintBoundary(
            key: key,
            child: Container(
              width: 256,
              height: 256,
              color: const Color(0x00000000),
              child: const PenMark(size: 256, inset: 0.02, border: Color(0xFF262626)),
            ),
          ),
        ),
      ),
    );
    await tester.pump(const Duration(milliseconds: 50));

    final RenderRepaintBoundary boundary =
        key.currentContext!.findRenderObject()! as RenderRepaintBoundary;
    final ui.Image image = await boundary.toImage(pixelRatio: 4);
    final ByteData? bytes = await image.toByteData(format: ui.ImageByteFormat.png);
    expect(bytes, isNotNull);
    image.dispose();
    final Directory dir = Directory('build/icon')..createSync(recursive: true);
    File('${dir.path}/pen_mark_1024.png').writeAsBytesSync(bytes!.buffer.asUint8List());
    debugPrint('WROTE ${dir.path}/pen_mark_1024.png');
    // Image.toImage 会在 engine 侧留下资源，测试进程不会自行退出；
    // 这是生成图标的一次性工具，落盘后直接结束进程。
    exit(0);
  });
}
