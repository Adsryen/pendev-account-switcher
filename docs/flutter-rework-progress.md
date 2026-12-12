# Flutter 前端改造 · 进度

目标：把 Flutter UI 接到真实 C# 核心，形成可发布的第二前端；旧 WinForms 保留为回退。

## 已完成

### 1. 环境（本机）

| 依赖 | 位置 | 说明 |
|---|---|---|
| Flutter 3.50.3 | `F:\dev\flutter` | 走 `storage.flutter-io.cn` 镜像下载 |
| .NET SDK 8.0.404 | `F:\dev\dotnet-8` | 系统只有 8.0.5 运行时，编译必须用这套 SDK |
| VS 2019 BuildTools | 系统已有 | `flutter build windows` 可用 |

跑 Flutter 命令需要的环境变量：

```powershell
$env:PATH="F:\dev\flutter\bin;$env:PATH"
$env:PUB_HOSTED_URL='https://pub.flutter-io.cn'
$env:FLUTTER_STORAGE_BASE_URL='https://storage.flutter-io.cn'
```

跑 C# 编译（宿主机 `dotnet` 是 10.x 无 SDK）：

```powershell
$env:PATH="F:\dev\dotnet-8;$env:PATH"
dotnet build PenAccountSwitcher.csproj -c Release
```

### 2. 本地服务（C# 侧）

- `PenService.cs` —— `TcpListener` 手写的最小 HTTP，loopback + `X-Pen-Token` 鉴权，
  避免 `HttpListener` 的 URL ACL 与 Kestrel 的框架引用。
- 启动：`PenAccountSwitcher.exe --serve [port]`（默认 18790，占用时退回临时端口）。
- 握手：`%LOCALAPPDATA%\PenAccountSwitcher\service.json`（port/token/pid/version），Flutter 读它。
- 日志：`%LOCALAPPDATA%\PenAccountSwitcher\service.log`。

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/health` | 探活 |
| GET | `/api/accounts` | 槽位列表 + active/previous + penRunning + autoSwitch |
| GET | `/api/usage` | 逐账号 MCP 额度（并发，单账号 8s 超时，失败降级为 failed/none） |
| POST | `/api/accounts/switch` | `{id}` 切换账号 |
| POST | `/api/accounts/record` | 记录当前 Pen 会话 |
| POST | `/api/accounts/rename` | `{id,name}` |
| POST | `/api/accounts/delete` | `{id}` |
| GET | `/api/settings` | MCP/网关端口等只读配置 |
| GET | `/api/gateway` | 网关状态（running/endpoint/port/api/baseUrl/model/token/autoStart） |
| POST | `/api/gateway/start` | 启动网关，body 可带 `port/api/baseUrl/model/autoStart`，先落盘再启动 |
| POST | `/api/gateway/stop` | 停止网关 |
| POST | `/api/gateway/token` | 生成新网关令牌并落盘 |
| GET | `/api/gateway/log` | 最近 200 行网关日志 |
| GET | `/api/mcp` | 代理状态（running/endpoint/listenAll/port/clientAddress/token/targetFile/available/message） |
| POST | `/api/mcp/start` | 启动代理，body 可带 `listenAll/port/clientAddress/targetFile`，先落盘再启动；会 spawn Pen MCP 服务 |
| POST | `/api/mcp/stop` | 停止代理并释放子进程 |
| POST | `/api/mcp/token` | 轮转代理令牌（运行中会同步给在线实例） |
| GET | `/api/mcp/log` | 最近 200 行调用日志 |
| GET | `/api/handoff` | 接管状态（takenOver/providerId/baseUrl/detail/modelsPath） |
| POST | `/api/handoff/takeover` | 调用 `PenProviderHandoff.Takeover`，把 Pen 指向本机网关 |
| POST | `/api/handoff/restore` | 写回接管前备份 |
| GET | `/api/sync` | 同步配置（不含密码/口令明文，只给 has* 标记） |
| POST | `/api/sync` | 合并保存配置，body 只带想改的字段 |
| POST | `/api/sync/test` | 连接测试，返回 `{ok,message}` |
| POST | `/api/sync/run` | 执行同步，返回 `{ok,uploaded,downloaded,conflicts,skipped,summary}` |
| GET | `/api/sync/log` | 最近 300 行同步日志 |

联调辅助：`PenAccountSwitcher.exe --dav-fixture` 会在 `127.0.0.1` 上起一个临时 WebDAV（临时目录当远端），
地址写进 `%TEMP%\pendev-dav-fixture-url.txt`，用于验证同步链路而不接触真实服务器。

### 3. Flutter 侧

- `lib/api/pen_service.dart` —— 读握手文件、探活、快照、额度、四类写操作；
  普通请求 3s 超时，额度 30s。
- `lib/state/app_state.dart` —— `connectService()` / `refreshFromService()` / `_applyUsage()`；
  连上时账号数据、额度、`penRunning`、`autoSwitch` 全部来自服务，写操作走服务后重拉；
  连不上退回演示数据，界面不阻塞。
- `lib/pages/accounts_page.dart` —— 副标题显示「本地服务 · vX」；额度未知显示「待读取」；
  「刷新用量」在已连接时重新拉服务。

### 4. 实机验证（已通过）

```
curl /api/health            → {"ok":true,"version":"0.0.6"}
curl /api/accounts          → 6 个真实槽位，activeId/previousId 正确
curl (无令牌)                → 401
curl /api/usage             → 6 条真实额度，1.2s（并发前 4.7s）
Flutter 窗口 OCR             → penab256433e7@… 为 ACTIVE、本机默认未记录、5/5 与 0/5 额度、PEN RUNNING
flutter analyze             → 0 issue
flutter test                → 4 passed
```

网关与 MCP 的真实启停（第二轮）：

```
POST /api/gateway/start   → {"running":true,...}，18777 起来；/v1/models 无令牌 401，有令牌 200
POST /api/gateway/stop    → 18777 释放
POST /api/mcp/start       → 0.2s 起来，0.0.0.0:17834 监听
POST /mcp initialize      → HTTP 200，serverInfo {"name":"PenAccountSwitcher","version":"0.0.6.0"}
POST /api/mcp/stop        → 17834 释放，子进程回收
Flutter 网关页 OCR          → 右上「运行中 · 127.0.0.1:18777」，状态行同值，按钮变「停止网关」
Flutter MCP 页 OCR          → 右上「运行中」
```

界面改端口/监听后点启动，会把这些值一起 POST 给服务并先落盘，不会再出现「改了端口仍按旧配置启动」。

接管与同步（第三轮）：

```
GET  /api/handoff              → {"takenOver":false,"providerId":"joygov","baseUrl":"https://newapi.joygov.com/v1"}
POST /api/sync                 → 写入配置后回读：configured:true，direction/policy 生效
POST /api/sync/test（连不通）   → {"ok":false,"message":"无法连接 WebDAV 服务器：…(127.0.0.1:9)"}
POST /api/gateway/start(18888) → 按 body 端口启动，18888 监听、18777 保持空闲
--dav-fixture + /api/sync/run  → {"ok":true,"uploaded":6,"summary":"上传 6 项，下载 0 项，冲突 0 项"}
                                 远端目录出现 vault.pendev 10750 字节
Flutter 设置页 OCR              → 服务器 http://127.0.0.1:9 / 用户 adsryen / 目录 sync-test /
                                 方向「只上传」/ 冲突「以本机为准」，与磁盘配置一致
```

测试完成后已把 `webdav-sync.json` 复原为原状（enabled:false、无服务器地址、policy:2），临时 DAV 目录已删除。

### 5. 打包与自启（第三轮）

- 前端自带拉起服务：`PenServiceClient.ensureService()` 找不到握手文件时，按
  `PEN_SWITCHER_EXE` → 同目录 → `%LOCALAPPDATA%\Programs\PenAccountSwitcher` 依次尝试
  `PenAccountSwitcher.exe --serve`，最多等 7.5 秒；起不来才回落到演示数据。
- `packaging/build-flutter.ps1`：编译 Flutter release + 发布 C# 自包含单文件 + 组装
  `dist\flutter-portable\`（两个 exe + Flutter 运行库 + 说明）+ 打 zip + 出 SHA256。
  `-SkipBuild` 可直接用已有产物重打包。
- `.github/workflows/release.yml` 增加 `flutter` job：setup Flutter 3.50.3 → analyze/test →
  `build-flutter.ps1` → 上传 `flutter-x64` 产物；`release` job 同时收集两套产物发布。

实测：

```
dist\PenAccountSwitcher-0.0.6-flutter-portable.zip   85.4 MB
解压后只启动 pen_accounts.exe → 同目录 PenAccountSwitcher.exe 被拉起（pid 51332）
GET /api/accounts → 6 个真实槽位
```

注：`.ps1` 必须带 UTF-8 BOM，否则中文在 PowerShell 5.1 下会把语法打乱（这次踩过一次）。

### 6. 自动注册（第四轮）

- `RegistrationRunner.cs`（新）：把原来嵌在 `RegistrationPage` 里的批次编排抽成无界面执行器，
  顺序与页面版一致（建临时邮箱 → 设备码 → Chrome → 提邮箱 → 等登录邮件 → 登录链接/验证码 →
  填资料 → 设备授权 → 取会话 → 归档）。状态与日志（最近 400 行）一起暴露。
- 端点：`GET /api/registration`（配置 + 状态）、`POST /api/registration/config`、
  `POST /api/registration/start`（body 可带 apiBase/domain/headless/accountCount，先落盘再跑）、
  `POST /api/registration/cancel`。
- Flutter：`registration()` / `startRegistration()` / `cancelRegistration()`；页面每 2 秒轮询
  `refreshRegistration()`，输入框从服务配置回填。

实测（真实注册，两次）：

```
POST /api/registration/start {accountCount:1, headless:true}
→ 27 秒完成，stage=注册完成，completed=1/1
→ 日志 23 行：建邮箱 → 登录链接生效 → 提交资料 → 设备授权 → 会话归档
→ 账号 pendbecf1d11e@ol.treenp.asia 出现在账号库
Flutter 页面 OCR：API 地址回填为 apimail.we-together.club、域名 c4kp3.999667.xyz、
                 徽标随阶段变化（正在填写姓名并设置账号密码）、当前邮箱同步
```

验证用的两个账号已通过 `/api/accounts/delete` 删除，账号库恢复到 6 个槽位。

修的一个轮询死锁：页面原来只在 `register.running` 为真时才起定时器，而 running 只能靠轮询变真；
改成连上服务就轮询。

### 7. 安装包与默认入口（第五轮）

- **默认入口已切换**：`PenAccountSwitcher.exe` 不带参数时会先找 `pen_accounts.exe`（同目录或 `ui\`），
  找到就转给 Flutter 前端并退出；`--legacy-ui` 才开旧界面；找不到前端也回落旧界面。
- **MSI 带双前端**：服务/旧界面在安装根目录，Flutter 前端整体装进 `ui\` 子目录
  （快捷方式「Pen Account Switcher」指向 `ui\pen_accounts.exe`，旧界面另有一个「(旧版界面)」快捷方式）。
- **文件清单**：WiX 4.0.6 没有 `<Files Include>` 通配，改用 `packaging/flutter-fragment.ps1` 在构建时
  harvest 生成 fragment（13 个文件、7 层目录、自动 GUID），由 `build-release.ps1` 一并交给 `wix build`。
- `build-release.ps1` 新增 `-FlutterDir`；不传则自己 `flutter build windows --release` 后再打包。
- CI 重组：`test`（analyze + test 门禁）→ `package`（装 Flutter + 打 MSI/便携包 + 前端便携包）→ `release`。

实测：

```
build-release.ps1 -CreatePortableZip -FlutterDir ...\Release
→ setup.msi 82.5 MB，portable.zip 74.2 MB

msiexec /a setup.msi（管理安装解包）后的安装树：
  Pen Account Switcher\PenAccountSwitcher.exe      79.56 MB
  Pen Account Switcher\ui\pen_accounts.exe
  Pen Account Switcher\ui\flutter_windows.dll      20.35 MB
  Pen Account Switcher\ui\data\{app.so,icudtl.dat,flutter_assets\...}

直接运行解包目录里的 PenAccountSwitcher.exe：
→ 启动器退出，ui\pen_accounts.exe 起来
→ 前端自动拉起 ..\PenAccountSwitcher.exe --serve（port 9009，r14）
→ /api/accounts 返回真实 6 个槽位
```

### 8. 收尾：最后三个探测类动作（第六轮）

原来只有界面假动作的三个按钮，现在都走后端：

| 端点 | 用途 |
|---|---|
| `POST /api/gateway/test` | 请求 `{baseUrl}/models`，返回 `{ok,message}`；body 可覆盖 baseUrl/key |
| `POST /api/gateway/models` | 同上并带回模型清单，兼容 `{"data":[{"id":…}]}` 与纯数组 |
| `GET /api/registration/domains` | 用临时邮箱服务要一份可用后缀 |

界面对应：网关「测试上游」写状态行、「拉取模型」填充模型清单并选中第一个；注册「检测域名」刷新后缀下拉。

另外新增 `test/service_integration_test.dart`：直连本机服务，验证「连上后账号来自真实库」「测试上游会写回状态行」「检测域名拿到后缀」；没有服务时整体 skip，CI 不会误红。

实测：

```
POST /api/gateway/test  {"baseUrl":"https://newapi.joygov.com/v1"} → {"ok":false,"message":"上游返回 HTTP 401"}
POST /api/gateway/test  {}                                        → {"ok":false,"message":"未配置上游地址。"}
GET  /api/registration/domains → 14 个真实后缀（we-together.club / treenp.asia / 999667.xyz …）
flutter test test/service_integration_test.dart → 3 passed
```

顺带修了一个真实缺陷：`ChangeNotifier` 在 `dispose()` 之后仍会收到异步请求的回调（额度、日志轮询），
现在 `notifyListeners()` 会先看 `_disposed`。测试里表现为 "failed after it had already completed"，线上表现为偶发异常。

还收敛了一处会误导用户的地方：服务模式下注册页的「显示名称 / 账号密码」是由后端为每个账号自动生成的，
原来输入框里摆着一份假的占位凭据（`Nova Chen` / `Kx7-…`），照抄根本登不进去。现在连上服务后这两个框变成
只读、清空内容并给出说明文案，`重新生成` 与 `复制密码` 一并禁用。

## 文案规范

界面文案一律用中文，科技感靠等宽字、点线分隔、留白和发光强调，不靠堆英文。只有这几类保留原文：

- 协议与标准名：`MCP`、`WebDAV`、`API`、`HTTP`、`Response/Responses API`、`Anthropic Messages`、`stdio`
- 字段、命令、路径、值：JSON 键、`curl` 示例、端口、模型 id、`vault.pendev`、`0.0.0.0` / `127.0.0.1`
- 产品名：`Pen`、`Pen.dev`

替换过的装饰性英文（第六轮收尾）：

| 原文 | 现在 |
|---|---|
| `MCP QUOTA · DAILY` / `· UNLIMITED` | `MCP 额度 · 每日` / `· 不限` |
| `PEN RUNNING` / `ACTIVE` | `Pen 运行中` / `当前账号` |
| `6 SLOTS` | `6 个槽位` |
| `AUTO POOL · ON/OFF` | `自动轮换 · 开/关` |
| `SWITCH` / `RESTART` / `RECORD` | `切换` / `重启` / `记录` |
| `QUOTA · ACTIVE` / `QUOTA` | `额度 · 当前` / `额度` |
| MCP 目标文件策略 `follow` / `fixed` | `跟随文档` / `固定文件` |

等宽字体（Consolas）本身没有中文字形，`T._mono` 已经挂了 `sansFallback`，中文会回落到雅黑 UI，不会出现方块。

## 账号库：当前账号怎么认（设计补充）

设计稿的科技版只在「当前身份」大卡里画了一枚 `ACTIVE` 徽标，卡片本身只靠 1px 青色描边区分。
配上真实数据（6 个账号、名字就是 `penab256433e7@mail.treenp.asia` 这种长邮箱）根本认不出来 —— 这是设计缺口，
不是实现跑偏。现在的处理：

1. **排序**：当前账号永远第一张，其次上一个账号，其余保持原顺序。
2. **卡片信号**：2px 青色描边 + 整卡青色淡底（6% 混色）+ 名字左边实心「使用中」徽标；上一个账号用紫色淡底「上一个」徽标。
3. **大卡文案**：名字上方明确写「当前账号 · 共 N 个槽位」；原来的 `PEN RUNNING / ACTIVE` 拆开 —— 「Pen 运行中」只表达 Pen 进程状态，账号状态交给徽标，不再混用。
4. 非当前/非上一个的卡片保留小圆点（有会话=紫、无会话=灰）。

### 交互规则（别让误触把会话切走）

- **卡片正文不响应点击**：切号会重启 Pen，必须由明确控件触发；鼠标悬停只做高亮。
- 卡片右下角是**真按钮**：有会话显示「切换」，无会话显示「无会话」（切不过去，也不给假动作）。
- Pen 正在运行时，切号先弹确认框（说明会关掉当前 Pen、用目标会话重启），确认后才切。
- 顶部「切换账号」先选账号、再走同一个确认框；`MCP 用满自动切换` 是用户主动开启的策略，不弹确认。

如果回头更新 `.pen` 设计稿，建议把这四条画进「账号库」页，否则新读设计的人还会照着「只有描边」去做。

## 品牌标记

一支斜放的钢笔，笔身从**右上到左下**，笔尖指向左下；中缝与呼吸孔用 `Path.combine` 做布尔减集真正镂空，
所以在黑底、透明底、任意底色上都不会出现补丁色。

| 场景 | 参数 |
|---|---|
| 应用图标 / exe 图标 / MSI 图标 | 黑底 `#000000` + 白色笔形 + 1px `#262626` 描边（深色任务栏上有轮廓） |
| 侧栏品牌位（深色） | 透明底 + 纯白笔形 |
| 侧栏品牌位（浅色） | 透明底 + `#14131C` 笔形 |

几何在归一化坐标里定义，`lib/widgets/pen_mark.dart` 一处维护；图标由
`tool/mark_export.dart` 渲染 1024px PNG 再转多尺寸 ICO，喂给
`apps/desktop-flutter/windows/runner/resources/app_icon.ico` 与 C# 侧的 `assets/pen.ico`。

## 导航运行角标

V1 用的是文字徽标（`运行中`），在 72px 图标栏里放不下，会把图标挤变形。现在改成**角标圆点**：

- 位置：图标右上角，7px，`#35E0D0`，外圈 1.5px 用栏底色描一圈，压在图标上也分得清；
- 出现条件：模拟网关运行中、MCP 代理运行中、自动注册批次跑着；
- 提示：tooltip 顺带变成「模拟网关 · 运行中」，鼠标停上去能确认；
- 停掉立即消失（跟状态同源，不额外维护标记）。

设计稿同步：`模拟网关 · 默认`、`MCP 代理 · 默认`、`MCP 代理 · 地址下拉`、`自动注册 · 注册中` 四处导航项各加了一颗 `运行角标`。

## 主题记忆

`lib/state/ui_preferences.dart` 把主题写进 `%LOCALAPPDATA%\PenAccountSwitcher\ui-settings.json`，
启动时先读、切换即写。文件缺失或损坏退回深色，不因为读偏好把界面启动搞挂。
设置页「外观」标签默认选中，选完立刻生效并记住。

## 设计稿补完情况（第二轮）

| 项 | 状态 |
|---|---|
| 切换账号会重启 Pen 的确认弹窗 | 对话框页新增，主按钮用主色 |
| 使用中 / 上一个 | 改成实心胶囊；当前卡加青边与淡青底 |
| hero 当前账号 | 名字上方补「当前账号 · 共 N 个槽位」，徽标改为 Pen 运行中与槽位数 |
| 自动注册 | 服务模式下显示名称/密码变成只读提示 + 说明 |
| 科技版 / 浅色对照画板 | 英文装饰（ACCOUNTS、SYNC、NEW、PEN CLOSED、NOW 等）改成中文 |
| 导航运行角标 | 模拟网关、MCP 代理、注册批次运行时各亮一颗 |

## 关窗收进托盘

点右上角的叉不再退出：`windows/runner/tray_icon.cpp` 拦下 WM_CLOSE 只把窗口 `SW_HIDE`，
进程与本地服务继续跑；托盘图标左键唤回窗口，右键菜单「显示主窗口 / 退出」，退出时才移除图标并销毁窗口。

- 托盘图标复用应用图标（`IDI_APP_ICON`），不额外带图片资源
- 单实例用命名互斥体 `Local\PenAccounts.UI.v1` 判断，按窗口标题唤回——Flutter 的窗口类名是所有 Flutter 应用共用的，按类名找会误伤别的程序
- 中途试过 `tray_manager` / `window_manager`：前者在 `NOMINMAX` 下把 GDI+ 编译搞崩，两者都要求开启 Windows 开发者模式（插件符号链接），所以最终改成 runner 里原生实现，零依赖

## 托盘提示与快速切号

托盘的提示文字和右键菜单由 Dart 推给原生（`pen_accounts/tray` 方法通道），数据与界面同源：

- 悬浮提示：`<当前账号> · MCP 剩余 N 天`；额度还没读到时显示「MCP 额度未知」
- 右键菜单：显示主窗口 / 快速切换账号（`● 账号 · 剩 N 天`，当前项打勾且不可再点）/ 退出
- 选中账号后原生回调 Dart，走与界面一致的切号路径，并把窗口唤到前台
- 额度是二次请求，回填后会补推一次托盘内容，否则提示会一直停在「额度未知」

## 待办（按顺序）

1. ~~网关 / MCP 的真实启停~~ —— 已完成。
2. ~~网关接管/还原~~ —— 已完成（`/api/handoff/*`，界面按钮直连）。
3. ~~WebDAV 同步~~ —— 已完成（`/api/sync*`，含真实链路验证）。
4. ~~自动注册~~ —— 已完成（`RegistrationRunner` + `/api/registration*`，真实跑过一次）。
5. ~~额度语义对齐~~ —— 已定：按 `limit` 动态分段（真实是 x/5，不再固定 20 段），设计稿的 20 段视为示意。
6. ~~打包~~ —— 已完成（MSI 装 `ui\` 前端 + 根目录服务；便携包两种都出）。
7. ~~CI~~ —— 已完成（`flutter` job：analyze + test + 打包 + 产物上传）。
8. ~~切换默认入口~~ —— 已完成（无参数走 Flutter，`--legacy-ui` 开旧界面）。

## 已知边界

- Flutter 端所有数据依赖本机服务；服务不启动时只能用演示数据（界面有明确标注）。
- `--section=` / `--theme=` 启动参数只用于联调与界面回归。
- 合成点击在这台机器的隐藏桌面上进不了窗口，界面验证靠启动参数 + 窗口 OCR。
- 侧栏只有五个入口（账号库 / 模拟网关 / MCP 代理 / 自动注册 / 设置与关于）。「组件与状态」是开发用的组件对照页，不在导航里，只能用 `--section=components` 打开。