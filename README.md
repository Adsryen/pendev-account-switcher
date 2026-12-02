# pen.dev Windows 账号切换器

双击 `dist\PenAccountSwitcher.exe`。本机已有的 Pen 登录状态归入「本机默认」，可选中该配置并重命名。程序使用 Windows x64 和 .NET 8 桌面运行时，请将发布目录中的文件放在一起。

1. 点击「添加账号」，输入容易辨认的名称，如「工作」。
2. 选中该配置，点击「切换并启动 Pen」。先保存 Pen 文档，再确认正常退出。程序会在 Pen 完全退出后切换文件并重新启动。
3. 新账号首次在 Pen 内登录。以后可以直接切换，也可以点「切回上一个」。页面显示本机配置别名。会话过期后请在 Pen 里重新登录。

## 存储与恢复

已核对 Windows 版 Pen 2.0 的桌面程序实现。它读取 `%USERPROFILE%\.pencil\session-desktop.json`，并兼容同目录的旧版 `license-token.json`。切换器按账号原样移动这两份文件，保留会话内的账号工作区选择。画布标签和 MCP 配置继续使用原路径。原控制台的本机 stdio 桥在 Pen 重启后连接当前桌面实例。

账号存档放在 `%USERPROFILE%\.pencil\.pendev-account-switcher\`。`profiles.json` 保存本机别名、当前配置和切换进度。会话文件含登录凭据，应保存在个人 Windows 用户的本地磁盘。退出切换器后，Pen 会继续使用当前选中的配置。

切换中断后，重新打开程序并点「恢复中断的切换」。这将完成上次选定的切换，然后可以点「切回上一个」。遇到两个位置同时出现相同会话文件时，程序会保留文件并提示冲突。

## 编译与自测

在项目目录执行 `dotnet publish -c Release -o dist`。验证发布版时运行 `PenAccountSwitcher.exe --self-test <报告绝对路径>`。报告应使用新的文件名。自测在临时目录使用模拟账号，覆盖切换、恢复、文件冲突和窗口按钮。真实账号首次登录由使用者在 Pen 客户端完成。

账号列表和切换交互参考 [Kiro Account Manager](https://github.com/hj01857655/kiro-account-manager)。文件适配根据本机 Pen 程序独立实现。
