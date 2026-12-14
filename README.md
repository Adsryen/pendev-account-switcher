# Pen 账号切换器

给 [pen.dev](https://pen.dev) 桌面版管理多账号的 Windows 工具：把登录态收进账号库，一键切换，顺带看着 MCP 额度、跑批量注册、做跨机同步。

界面是 Flutter（`apps/desktop-flutter`），底层是 C# 本地服务（`src/`，同时保留旧 WinForms 界面）。两者通过回环 HTTP 通信，服务由前端自动拉起。

![账号库](docs/images/account-library.png)

> 本文图片都是 `UI/pen-switch.pen` 里对应画板的渲染结果，账号、地址、令牌均为设计稿中的演示值。

## 安装

从 Releases 下载任意一种：

| 产物 | 说明 |
|---|---|
| `PenAccountSwitcher-*-win-x64-setup.msi` | 安装到 `C:\Program Files\Pen Account Switcher`，开始菜单和桌面各有一个快捷方式，指向 `ui\pen_accounts.exe` |
| `PenAccountSwitcher-*-win-x64-portable.zip` | 解压即用，前端与服务在同一层，双击前端即可 |
| `PenAccountSwitcher-*-flutter-portable.zip` | 只含前端，服务需要另配 |

发布包自带 .NET 运行时，不需要额外装什么。

## 关窗不等于退出

点右上角的叉只把窗口收进右下角托盘，进程和本地服务继续跑，MCP 代理、自动注册、账号池轮换都不会中断。

- **悬浮提示**显示当前账号和 MCP 剩余天数，例如 `penab…@mail.treenp.asia · MCP 剩余 4 天`
- **左键**托盘图标恢复窗口；**右键**菜单里有「显示主窗口 / 快速切换账号 / 退出」，账号项带剩余天数，当前账号打勾置灰
- 再点一次 exe 会把已收起的窗口唤回来，不会开第二个实例
- 只有托盘菜单的「退出」会真正结束进程

## 账号库

- 在 Pen 里登录一个账号，回来点「记录当前账号」；同一邮箱会更新原记录
- 当前账号固定排第一张，带青色描边和「使用中」胶囊；上一个账号标「上一个」
- 卡片右下角「切换」是真正切号的入口，**点卡片正文不会切号**；Pen 正在运行时会先确认，因为切换会重启 Pen
- 每张卡用自己保存的会话读 MCP 活跃日，显示已用/上限和进度；接近上限转黄色提示
- 「MCP 用满自动切换」把已记录会话组成账号池，额度耗尽后按顺序切到下一个可用账号

## 模拟网关

![模拟网关](docs/images/gateway.png)

把 Pen 内置 agent 的模型出口接到本机网关：可设上游地址、协议、模型与密钥，启动后记录 `POST /v1/responses` 的转发情况。「测试上游」会真的请求 `{baseUrl}/models` 并把结果写回状态行，「拉取模型」把返回的模型 id 填进模型框。

「一键接管」会改写 `~/.pencil/models.json` 与 `agent-auth`，让 Pen 指向本机网关，接管前自动备份，随时可还原。

## MCP 代理

![MCP 代理](docs/images/mcp.png)

这里有两种用法，别混：

1. **本机配置**（stdio）——直接指向 Pen 自带的 MCP 程序：
   ```json
   { "mcpServers": { "pencil": {
       "command": "C:\\Users\\…\\resources\\app.asar.unpacked\\out\\mcp-server-windows-x64.exe",
       "args": ["--app","desktop","-enable_spawn_agents","-enable_open_canvas","-enable_start_task"] } } }
   ```
2. **MCP 代理**（http-mcp）——本机起 http 代理，给局域网或端口映射后的客户端用，带令牌：
   ```json
   { "mcpServers": { "pen-proxy": {
       "type": "streamable-http",
       "url": "http://<可达地址>:17834/mcp",
       "headers": { "Authorization": "Bearer <令牌>" } } } }
   ```

两张卡都有「复制配置」。启停是一个按状态互斥的按钮（没跑显示「启动代理」，跑着显示「停止代理」），令牌同理是「生成 / 轮转」二选一；另有「程序运行后自动启动 MCP 代理」开关，写进 `mcp-proxy.json`，服务一起来就后台拉起。代理支持 `127.0.0.1` / `0.0.0.0` 两种监听、调用日志（最近 400 条）。「目标文件策略」可以跟随 Pen 当前文档，或把 `execute`/`save` 之类调用锁定到某个 `.pen`。

## 自动注册

![自动注册](docs/images/registration.png)

用临时邮箱批量注册 pen.dev 账号，兼容 [cloudflare_temp_email](https://github.com/dreamhunter2333/cloudflare_temp_email) 的部署（`/admin/new_address`、`/api/new_address`、`/api/parsed_mails` 等接口）。

- 填部署地址 → 「检测域名」拿可用后缀；可勾选每次随机选一个后缀
- 数量 1–20，每个账号自动生成显示名称与强密码；服务模式下这两个输入框是只读预览，实际凭据由服务生成并随账号入库
- 默认无头运行 Chrome；登录邮件优先点链接（magic 参数搬到当前地址、保留设备授权参数），链接失效回退六位验证码，最多三轮
- 成功后立刻归档，后续批次中断也不影响已完成的部分

## 设置与关于

![设置与关于](docs/images/settings.png)

竖向三个标签：外观、同步、版本与关于。

- **外观**（默认）：跟随系统 / 浅色 / 深色，选择写在 `%LOCALAPPDATA%\PenAccountSwitcher\ui-settings.json`，下次启动沿用
- **同步**：WebDAV 配置、连接测试、执行同步；口令留在本机，用于加密上传内容
- **版本与关于**：构建号、检查更新、一键自动更新；关于页的链接交给系统浏览器打开
  - 检查更新走 GitHub Releases，拿最新稳定版与本次发布的 ZIP/MSI 附件
  - 确认更新后按安装方式走：安装版下载 MSI 交给 Windows Installer 覆盖安装，便携版下载 ZIP 并在程序退出后替换同目录文件；两种方式装完都会自动重启

## 数据位置

| 内容 | 路径 |
|---|---|
| 账号库（含会话快照） | `%USERPROFILE%\.pencil\` |
| 账号池、网关、代理、注册、同步配置 | `%LOCALAPPDATA%\PenAccountSwitcher\*.json` |
| 界面偏好（主题） | `%LOCALAPPDATA%\PenAccountSwitcher\ui-settings.json` |
| 服务日志与握手文件 | `%LOCALAPPDATA%\PenAccountSwitcher\service.log` / `service.json` |

凭据类字段（开发者密钥、站点密码、同步口令）用 Windows DPAPI 按当前用户加密，换机器解不开。

## 本地服务 API

服务只监听回环，`X-Pen-Token` 鉴权，端口与令牌写在 `service.json` 里，前端读它自动连上。

| 方法 | 路径 | 用途 |
|---|---|---|
| GET | `/api/health` | 探活 |
| GET | `/api/accounts` | 槽位列表 + 当前/上一个 + Pen 是否运行 |
| GET | `/api/usage` | 逐账号 MCP 额度（并发，失败单独降级） |
| POST | `/api/accounts/switch` `/record` `/rename` `/delete` | 账号操作 |
| GET/POST | `/api/gateway*` | 网关状态、启停、令牌、测试上游、拉模型、日志 |
| GET/POST | `/api/mcp*` | 代理状态、启停、令牌、目标文件策略、调用日志 |
| GET/POST | `/api/handoff*` | 接管 / 还原 Pen 的 provider |
| GET/POST | `/api/sync*` | 同步配置、连接测试、执行、日志 |
| GET/POST | `/api/registration*` | 注册配置、启动、取消、检测域名 |
| GET/POST | `/api/update` `/api/update/check` `/api/update/apply` | 更新状态、检查 GitHub Releases、按安装方式自动更新 |
| POST | `/api/open` | 用系统浏览器打开官方 https 链接（关于页） |

## 从源码构建

需要 **.NET SDK 8**、**Flutter 3.50.3**、VS 2019 BuildTools（含 Windows 10 SDK）。

```powershell
# 服务与旧界面
dotnet build PenAccountSwitcher.csproj -c Release

# 前端
cd apps\desktop-flutter
flutter pub get
flutter build windows --release

# 打 MSI 与两个便携包（内部会顺带发布自包含服务）
cd ..\..
.\packaging\build-release.ps1 -CreatePortableZip
```

`packaging\build-flutter.ps1` 可以只打前端便携包，`flutter-fragment.ps1` 负责给 WiX 生成文件清单（WiX 4 不支持目录通配）。

联调用启动参数：`pen_accounts.exe --section=accounts|gateway|mcp|registration|settings --theme=system|light|dark`。`--legacy-ui` 可以开旧 WinForms 界面。

## 目录结构

```
src/                      C# 侧
  App/                    程序入口、主窗口、外观
  Ui/                     主题与控件；Ui/Pages 是旧界面的五个页面
  Service/                本地服务（HTTP 端点、注册执行器、临时 DAV）
  Accounts/               账号库、导入导出、账号池配置
  Gateway/                模拟网关与接管
  Mcp/                    MCP 代理、代理配置、调用日志
  Sync/                   WebDAV 同步引擎与传输
  Registration/           Chrome CDP、临时邮箱、设备授权
  Diagnostics/            自检与探针
apps/desktop-flutter/     Flutter 前端（页面、组件库、状态、服务客户端）
packaging/                MSI、便携包、WiX 清单生成
UI/pen-switch.pen         设计稿（Pencil），是界面的事实来源
docs/                     截图与改造记录
```

## 设计稿

`UI/pen-switch.pen` 用 [Pencil](https://pencil.dev) 打开，包含账号库、模拟网关、MCP 代理、自动注册、设置与关于、组件与状态、设计令牌、对话框八个页面。改界面先改这里，再落到代码。

## 版本与发布

推 `v*` 标签会触发 `.github/workflows/release.yml`：先在 windows-2022 上跑 `flutter analyze` / `flutter test` 当作门禁，然后打 MSI 与两个便携包，最后统一上传到 Release。

## 许可

未声明许可，保留所有权利。