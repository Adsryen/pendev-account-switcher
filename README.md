# pen.dev Windows 账号切换器

从 GitHub Releases 下载 Windows x64 便携 ZIP 并解压，双击 `PenAccountSwitcher.exe`，也可以使用 MSI 安装到开始菜单。本机已有的 Pen 登录状态归入「本机默认」，可选中该配置并重命名。官方发布包内置 .NET 运行时。

1. 在 Pen 里登录一个账号，回到切换器点「记录当前账号」。登录第二个账号后再记录一次。相同邮箱会更新原有记录。
2. 点「已记录账号」，按名称或邮箱搜索，在卡片上点「切换账号」。需要关闭 Pen 时先保存设计稿。「切回上一个」位于侧栏底部。
3. 也可以先「新建配置」并切入空配置，然后在 Pen 登录。卡片右上角的「…」可编辑别名和管理开发者密钥。会话过期后，在 Pen 重新登录并记录即可。

侧栏的「本机 MCP 配置」会按本机安装位置生成 包含 `name`、`transport`、`command`、`args` 和 `env` 的 JSON。点击「复制配置」即可粘贴到使用该格式的客户端。使用 `--app desktop` 连接本机 Pen。自定义安装时可将 `PEN_MCP_EXE` 设为 MCP 程序的绝对路径，重新打开切换器后生效。

## 开发者密钥和远程 MCP

账号卡片 →「…」→「开发者密钥」。粘贴在 Pen 组织设置的 Developer Keys 页面创建的 `PEN_CLI_KEY`，可选填组织名。本机每个账号配置保存一把密钥，支持复制、替换和清除。Windows DPAPI 按当前 Windows 用户加密。工具只在你点击复制时将密钥写入剪贴板。邮箱和登录会话由 Pen 管理。

在侧栏打开「远程 MCP 代理」，选择端口后启动。保持代理窗口及 Pen 打开。在远程电脑按窗口提示建立 SSH 本地端口转发，点击「复制远程配置」导入客户端。Windows 主机须已开启 SSH，并可从远程电脑连接。代理只监听回环地址，每次启动生成新的 Bearer 令牌。客户端使用 Streamable HTTP 对 `/mcp` 进行初始化、列出工具及调用工具。请求会操作当前 Pen 桌面上的画布。客户端采用其他配置格式时，将 URL 和 Authorization 请求头填入对应字段。关闭代理窗口即停止服务。

## 存储与恢复

已核对 Windows 版 Pen 2.0 的桌面程序实现。它读取 `%USERPROFILE%\.pencil\session-desktop.json`，并兼容同目录的旧版 `license-token.json`。切换时按配置移动会话文件。点击记录会在当前 Windows 用户的私有本地存档中保存一份会话，供下次恢复。画布标签和 MCP 配置继续使用原路径。原控制台的本机 stdio 桥在 Pen 重启后连接当前桌面实例。

账号存档放在 `%USERPROFILE%\.pencil\.pendev-account-switcher\`。`profiles.json` 保存本机别名、当前配置和切换进度。会话文件含登录凭据，应保存在个人 Windows 用户的本地磁盘。退出切换器后，Pen 会继续使用当前选中的配置。

切换中断后，重新打开程序并点「恢复中断的切换」。这将完成上次选定的切换，然后可以点「切回上一个」。遇到两个位置同时出现相同会话文件时，程序会保留文件并提示冲突。

## 编译与自测

在项目目录执行 `dotnet publish -c Release -o dist\dev`。验证发布版时运行 `PenAccountSwitcher.exe --self-test <报告绝对路径>`。报告应使用新的文件名。自测在临时目录使用模拟账号，覆盖切换、恢复、文件冲突和窗口按钮。真实账号首次登录由使用者在 Pen 客户端完成。

账号列表和切换交互参考 [Kiro Account Manager](https://github.com/hj01857655/kiro-account-manager)。文件适配根据本机 Pen 程序独立实现。

## 外观与发布

打开侧栏「设置与关于」可查看作者 Adsryen、访问开源仓库，并选择跟随系统、浅色或深色。程序会记住选择。点「检查更新」后可通过浏览器下载新版本的便携 ZIP 或 MSI。

发布时先提交代码和 `.github/workflows/release.yml`，再推送版本标签：

```sh
git tag v0.0.1
git push origin v0.0.1
```

CI 将标签写入程序版本，在 Windows x64 上构建自包含程序并运行自测。通过后会发布便携 ZIP、MSI 和 `SHA256SUMS.txt`。每次正式发布使用一个新的三段式标签。MSI 支持升级安装。

在 Windows 上使用 .NET 8 SDK 和 PowerShell 7.4 或更新版本，运行 `./packaging/build-release.ps1 -Tag v0.0.1` 可在 `dist/0.0.1` 生成同一组文件。
