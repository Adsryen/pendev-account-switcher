import 'package:flutter/material.dart';

import '../shell/app_shell.dart';
import '../theme/app_theme.dart';
import '../theme/palette.dart';
import '../widgets/kit.dart';

/// 组件与状态：所有交互件的尺寸、层级与状态，给开发对照用。
class ComponentsPage extends StatelessWidget {
  const ComponentsPage({super.key});

  @override
  Widget build(BuildContext context) {
    final Pal p = Pal.of(context);
    return TechPage(
      title: '组件与状态',
      subtitle: '开发用组件对照页：交互件的尺寸、层级与状态。正式界面不显示，用 --section=components 打开',
      children: <Widget>[
        TechSectionCard(
          title: '按钮',
          children: <Widget>[
            Wrap(
              spacing: 12,
              runSpacing: 10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechButton(label: '立即同步', variant: TechButtonVariant.filled, onPressed: () {}),
                TechButton(label: '测试连接', variant: TechButtonVariant.tonal, onPressed: () {}),
                TechButton(label: '复制', variant: TechButtonVariant.text, onPressed: () {}),
                TechButton(label: '删除账号', variant: TechButtonVariant.danger, onPressed: () {}),
                const TechButton(label: '同步中…', variant: TechButtonVariant.disabled),
                TechButton(label: '描边', variant: TechButtonVariant.outline, onPressed: () {}),
                TechIconButton(icon: Icons.more_horiz_rounded, filled: true, onPressed: () {}),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '输入框状态',
          children: <Widget>[
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Expanded(
                  child: TechField(
                    label: '服务器地址',
                    controller: TextEditingController(text: 'https://dav.example.com'),
                    mono: true,
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: TechField(
                    label: '服务器地址 · 带动作',
                    controller: TextEditingController(text: 'https://dav.example.com'),
                    mono: true,
                    suffix: TechChipAction(label: '复制', onTap: () {}),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 14),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Expanded(
                  child: TechField(
                    label: '错误态',
                    controller: TextEditingController(text: 'dav.example.com'),
                    mono: true,
                    error: '地址需要以 http:// 或 https:// 开头',
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: TechField(
                    label: '禁用态',
                    controller: TextEditingController(text: 'https://dav.example.com'),
                    mono: true,
                    enabled: false,
                  ),
                ),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '选择与徽标',
          children: <Widget>[
            Wrap(
              spacing: 12,
              runSpacing: 10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: <Widget>[
                TechDropdown<String>(
                  label: '同步方向',
                  value: '双向合并',
                  width: 210,
                  items: const <String>['双向合并', '只上传本机', '只下载远端'],
                  onSelected: (String v) {},
                ),
                TechSwitch(value: true, onChanged: (bool v) {}),
                TechSwitch(value: false, onChanged: (bool v) {}),
                const TechChip(label: '使用中', tone: TechChipTone.purple),
                const TechChip(label: '上一个', tone: TechChipTone.neutral),
                const TechChip(label: '已记录', tone: TechChipTone.neutral),
                const TechChip(label: '冲突', tone: TechChipTone.error),
                const TechChip(label: '当前账号', tone: TechChipTone.primary, mono: true),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '列表行',
          children: <Widget>[
            Container(
              height: 56,
              padding: const EdgeInsets.symmetric(horizontal: 12),
              decoration: BoxDecoration(
                color: p.panel,
                borderRadius: BorderRadius.circular(R.field),
                border: Border.all(color: p.strokeCard),
              ),
              child: Row(
                children: <Widget>[
                  Container(
                    width: 32,
                    height: 32,
                    decoration: BoxDecoration(
                      color: p.primaryContainer,
                      shape: BoxShape.circle,
                    ),
                    alignment: Alignment.center,
                    child: Text('工', style: T.smallStrong(p.onPrimaryContainer)),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: <Widget>[
                        Text('工作账号', style: T.bodyStrong(p.text)),
                        Text(
                          'work@example.invalid · 18 / 20',
                          style: T.monoText(p.textSub, size: 10.5),
                        ),
                      ],
                    ),
                  ),
                  Text('切换', style: T.smallStrong(p.primary)),
                ],
              ),
            ),
          ],
        ),
        TechSectionCard(
          title: '状态：空 / 加载 / 提示',
          children: <Widget>[
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Expanded(
                  child: Container(
                    height: 104,
                    decoration: BoxDecoration(
                      color: p.panel,
                      borderRadius: BorderRadius.circular(R.field),
                      border: Border.all(color: p.strokeCard),
                    ),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: <Widget>[
                        Icon(Icons.inbox_outlined, size: 22, color: p.textDim),
                        const SizedBox(height: 6),
                        Text('账号库还没有配置', style: T.smallStrong(p.text)),
                        const SizedBox(height: 2),
                        Text('点「记录当前账号」或先新建一个配置', style: T.caption(p.textSub)),
                      ],
                    ),
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: Container(
                    height: 104,
                    padding: const EdgeInsets.all(14),
                    decoration: BoxDecoration(
                      color: p.panel,
                      borderRadius: BorderRadius.circular(R.field),
                      border: Border.all(color: p.strokeCard),
                    ),
                    child: const Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        SkeletonBlock(width: 260),
                        SizedBox(height: 10),
                        SkeletonBlock(width: 180),
                        SizedBox(height: 10),
                        SkeletonBlock(width: 220),
                      ],
                    ),
                  ),
                ),
                const SizedBox(width: 12),
                const Expanded(
                  child: Align(
                    alignment: Alignment.topCenter,
                    child: TechToastBar(message: '账号已切换，正在启动 Pen'),
                  ),
                ),
              ],
            ),
          ],
        ),
        TechSectionCard(
          title: '用量刻度尺',
          children: <Widget>[
            _meterRow(context, label: '6 / 20 · 正常', used: 6, bar: p.purple),
            const SizedBox(height: 12),
            _meterRow(context, label: '19 / 20 · 将满（切换前提醒）', used: 19, bar: p.primary),
            const SizedBox(height: 12),
            Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Text('无限制 / 暂无数据', style: T.caption(p.textSub)),
                const SizedBox(height: 6),
                const TrackLine(),
              ],
            ),
          ],
        ),
      ],
    );
  }

  Widget _meterRow(BuildContext context, {required String label, required int used, required Color bar}) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        Text(label, style: T.caption(Pal.of(context).textSub)),
        const SizedBox(height: 6),
        QuotaMeter(used: used, height: 10, gap: 6, barColor: bar),
      ],
    );
  }
}