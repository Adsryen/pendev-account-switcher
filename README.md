# pen.dev Windows 账号切换器

从 GitHub Releases 下载 Windows x64 便携 ZIP 并解压，双击 `PenAccountSwitcher.exe`，也可以使用 MSI 安装到开始菜单。本机已有的 Pen 登录状态归入「本机默认」，可选中该配置并重命名。官方发布包内置 .NET 运行时。

主窗口点击 X 后会隐藏到 Windows 系统托盘，MCP 代理、自动注册和账号池任务继续运行。双击托盘钢笔图标或点击“打开 Pen 账号切换器”可恢复窗口；托盘菜单中的“退出”会停止后台任务并完整退出程序。

![账号库界面，内容使用脱敏演示账号](docs/account-library.png)

1. 在 Pen 里登录一个账号，回到切换器点「记录当前账号」。登录第二个账号后再记录一次。相同邮箱会更新原有记录。
2. 在「账号库」按名称或邮箱搜索，在卡片上点「切换账号」。需要关闭 Pen 时先保存设计稿。「切回上一个」位于侧栏底部。
3. 也可以先「新建配置」并切入空配置，然后在 Pen 登录。卡片右上角的「…」可编辑别名和管理开发者密钥。会话过期后，在 Pen 重新登录并记录即可。

账号卡片会使用各自保存的 Pen 会话读取本周期 MCP 活跃日用量，并显示已用天数、套餐上限和进度条。成功结果缓存 5 分钟，瞬时网络错误会自动重试，读取失败会在 15 秒后再次刷新；也可点击页面顶部的「刷新用量」立即重查当前账号卡片。无限量套餐会显示累计活跃日和「无限制」。

侧栏的「MCP」页面中的「本机配置」会按本机安装位置生成包含 `name`、`transport`、`command`、`args` 和 `env` 的 JSON。点击「复制配置」即可粘贴到使用该格式的客户端。程序使用 `--app desktop -enable_spawn_agents -enable_open_canvas -enable_start_task` 连接本机 Pen，开放 Pen 原生 `spawn_agents`、画布和任务能力。自定义安装时可将 `PEN_MCP_EXE` 设为 MCP 程序的绝对路径，重新打开切换器后生效。

## Chrome 自动注册与临时邮箱

侧栏「自动注册」页面支持兼容 [cloudflare_temp_email](https://github.com/dreamhunter2333/cloudflare_temp_email) 的 Temp 临时邮箱服务。填写部署地址后检测邮箱后缀候选，候选框与展开列表会随页面和内容宽度调整；勾选“每次注册随机使用一个邮箱后缀”后会在服务返回的候选中随机选择。可选填管理员密钥 `x-admin-auth` 与私有站点密码 `x-custom-auth`。程序优先使用 `/admin/new_address` 创建邮箱，并兼容 `/api/new_address`、`/api/parsed_mails`、`/api/mails`。配置保存在 `%LOCALAPPDATA%\PenAccountSwitcher\registration.json`，密钥和站点密码由 Windows DPAPI 按当前用户加密。

点击「开始注册」会按“注册账号数量”依次创建临时邮箱，申请 pen.dev 设备登录码，并为每个账号使用带独立临时用户目录的本机 Chrome。数量范围为 1–20，每个账号都会生成新的显示名称和强密码，成功后立即归档，因此后续账号中止时已完成记录仍会保留。默认开启“无头运行 Chrome”，浏览器在后台完成自动化；关闭该开关后会显示窗口，便于人工接管。程序自动填写邮箱；登录邮件同时带登录链接和六位验证码，程序优先在同一个 Chrome 里打开邮件中的登录链接（把 magic 参数搬到当前地址，保留设备授权参数），链接失效时自动退回验证码：点击「改为输入验证码」切到验证码输入，填入本次请求后最新的六位验证码，验证码失效则等页面 60 秒倒计时结束后重新发送，最多三轮。登录链接或验证码通过后会稳定检测并复检资料创建页、账号主页、设备授权确认页或已登录页面，再按实际状态继续。设备登录完成后，程序会将会话和实际设置成功的登录密码加入账号库；Pen 已关闭时会同时写入 `%USERPROFILE%\.pencil\session-desktop.json`，Pen 正在运行时会保留当前会话并将新账号保存为待切换记录。批量任务运行期间可以自由切换侧边栏页面，点击「取消」会停止当前账号和剩余批次。

## 账号导入导出

账号库搜索框右侧的「迁移」可以把全部账号导出成一个 `.pendev` 文件，也可以导入别人给的迁移文件；单个账号在卡片「…」→「导出账号」里单独导出。导出内容包含账号名称、邮箱、登录密码和已保存会话，换台机器导入即可继续切换；开发者密钥由 Windows DPAPI 按账号加密，换机器解不开，因此不会写进文件，需要在新机器重新录入。

文件口令留空时导出明文，填写后文件用 PBKDF2-SHA256 派生密钥、AES-GCM 加密，导入时必须填同一个口令，填错会直接报错而不是写入半成品。导入按邮箱合并：同邮箱的账号更新会话与密码并保留本机名称，其余作为新账号加入，重名会自动加「（导入）」后缀；导入只往账号库里写新的快照副本，不会碰本机正在使用的会话文件。

## 开发者密钥和 MCP 代理

账号卡片 →「…」→「账号凭据」可查看和复制邮箱，保存、复制、替换或清除登录密码，也可管理 Pen 组织设置中创建的 `PEN_CLI_KEY` 与组织名称。登录密码以明文写入账号库的 `profiles.json`，方便人工查看和复用；开发者密钥继续由 Windows DPAPI 按账号、按当前 Windows 用户加密。自动注册创建的新账号会直接保存生成的密码，旧账号也可在凭据窗口手动补录。

账号库顶部的“MCP 用满自动切换”会把已记录会话组成账号池。开启后程序后台刷新全部账号的 MCP 活跃天数；当前账号达到上限时，会按账号库顺序选择下一个仍有额度或无限额度的账号，请求 Pen 正常退出，切换本地会话并重新启动。未记录会话、用量读取失败和已经用满的账号会自动跳过，开关状态保存在 `%LOCALAPPDATA%\PenAccountSwitcher\account-pool.json`。

侧栏「MCP」页面同时提供本机配置和 MCP 代理。默认监听 `127.0.0.1`。使用 LAN 或端口映射时，选择 `0.0.0.0`，客户端连接地址下拉框会列出当前活动网卡的全部可用 IPv4，也可填写端口映射后的客户端可达 IPv4。下拉框选择只影响页面展示和复制内容；公开监听会接受本机全部有效网卡 IPv4，客户端可通过任一可达地址连接。代理运行期间仍可切换客户端连接地址，复制配置会立即使用新的可达 IP；监听地址和端口在停止代理后调整。首次使用点击「生成令牌」；令牌由 Windows 当前用户加密保存，停止或重新启动程序后保持不变，点击「轮转令牌」才会替换并立即使旧令牌失效。代理运行后可查看、复制令牌或点击「复制代理配置」获取完整 JSON。调用日志会显示来源 IP、请求方法、路径、状态码和耗时，并保留最近 400 条记录。开启「程序运行后自动启动 MCP 代理」后，监听地址、端口和客户端 IPv4 会一并保存，切换器下次启动时会自动运行代理。公网连接请使用 HTTPS 反向代理或 VPN，并按需限制防火墙入站范围。切换到账号页会保留代理，停止代理或退出切换器会结束服务。

MCPHub 或其他客户端连接后会看到 `pendev_proxy_target` 工具。选择“跟随 Pen 当前文档”时，外部 AI 先调用该工具，再调用 `get_app_state` 获取活动文档 URI；选择“固定 .pen 文件”时，工具会直接返回目标 URI，代理也会把 `execute`、`save`、`browser`、`comments` 等包含 `uri` 参数的调用锁定到该文件。页面上的「复制 AI 说明」可直接生成这段调用约定。调用方使用自己的 Claude、GPT、Codex 或其他模型完成任务规划和工具调用，本机 Pen MCP 使用当前 Pen 账号执行文档操作并计算 MCP 活跃天数。

0.0.4 的 MCP 代理提供两种并发模式：

- **外部 Agent 连接池**：最多 10 路调用方模型并行操作。所有 Pencil 工具都带有可选的 `pendev_agent_id` 和 `pendev_agent_name`；前者是稳定连接标识，后者是路由与日志名称，例如 `{"pendev_agent_id":"lane-1","pendev_agent_name":"订单导入"}`。代理为每路保持独立 Pencil stdio 连接，同一路调用按顺序执行，不同路可同时进入 Pencil。Pen 桌面端通常将这些外部连接合并显示为一个 `PenAccountSwitcher` 远端客户端指针。
- **Pen 内置多指针**：调用代理工具 `pendev_spawn_agents`，传入 `uri` 与 `config` 数组；每项包含 `prompt` 和独占的 `containerNodes`。该工具通过无 `--agent` 的一次性协调连接转发 Pen 原生 `spawn_agents`，收到响应后释放 stdio 进程，与 Pencil CLI Console 的调用生命周期一致；由 Pen 自身 designer agents、模型、套餐额度和任务调度执行，画布中会显示多个独立指针。单次最多提交 10 项，实际并发能力同时受 Pen 套餐限制。

多个独立 MCP 客户端也可分别设置 `X-Pen-Agent-Id` 和 `X-Pen-Agent-Name` 请求头。旧调用只设置非默认 `pendev_agent_id` 时，该标识会作为路由名称；单路默认名称为 `PenAccountSwitcher`。调用日志会同时显示 `agent` 与 `name`，连接池在代理停止时统一释放。

MCP 代理日志按日期保存在 `%LOCALAPPDATA%\PenAccountSwitcher\logs\mcp-proxy-YYYY-MM-DD.log`，保留最近 14 天。MCP 页面启动时会回载最近 400 行，可使用“打开日志目录”查看完整文件，或使用“清空日志”删除本地代理日志。日志记录来源 IP、请求方法、状态码、耗时、Agent 标识和路由名称，不记录访问令牌。

## 模拟网关

Pen 的内置 designer agent（`pendev_spawn_agents` 拉起的那些指针）用的是 Pen 桌面端自己的模型：`%USERPROFILE%\.pencil\models.json` 决定 provider 的 `baseUrl` 与协议，`%USERPROFILE%\.pencil\agent-auth` 保存对应 API 密钥。也就是说，远端调用方的模型再强，画图这一步仍然跑在本机配置的那个中转上。

侧栏「模拟网关」把这一层接管过来：

1. 「上游模型 API」填写真正要用的地址、协议（`openai-responses` / `openai-completions` / `anthropic-messages`）、模型名和密钥。密钥由 DPAPI 按当前 Windows 用户加密，保存在 `%LOCALAPPDATA%\PenAccountSwitcher\model-gateway.json`。
2. 「启动网关」在本机 `127.0.0.1:18777` 起一个 OpenAI 兼容端点，只接受本机连接与页面生成的网关令牌。上游是可选的默认值：调用方在 MCP 请求头里自带模型 API 时优先用它的，两边都没有就沿用 Pen 自己的 provider。
2.1 模型名支持从上游拉取：「拉取模型」会请求 `<上游>/models`，把返回的 `data[].id` / `models[].id` / 裸数组填进下拉，直接选择即可，也可以手动输入。
3. 「一键接管」把 `models.json` 里现有 provider 的 `baseUrl` 改写成网关地址，并把 `agent-auth` 里该 provider 的密钥换成网关令牌。provider 的 id 与模型列表保持不变，因此 Pen 桌面端的模型选择不用动。
4. 之后 Pen 每次拉起内置 agent 都会重新读取这两个文件，请求经网关把模型名改写成上游模型、换成上游密钥再转发，调用方的模型额度就用在画布上了。全程不需要重启 Pen。
5. 「还原」把接管前的两个文件按字节写回。备份与状态在 `%USERPROFILE%\.pencil\.pendev-gateway\`，程序异常退出后也可以直接点还原。

网关按原协议原样转发，上游必须接受同一种协议；它不做格式转换。接管期间如果关闭程序，Pen 的内置 agent 会连不上网关，先点「还原」即可回到原来的中转。

每次转发 `pendev_spawn_agents` 时，代理会在网关运行时先拿一把全局锁，把 provider 指向网关并写入一条只属于本次 spawn 的会话令牌（`PDG-S…`），转发后等 Pen 的内置 agent 打出第一个请求（证明它已经读走配置）再放行下一个调用方。第二个调用方在这段时间排队，因此不会出现"别人把你的上游覆盖掉"的串台。

调用方想让内置 agent 用**自己的**模型 API，在 MCP 请求头里带上：

```
X-Pendev-Upstream-Base-Url: https://api.anthropic.com/v1
X-Pendev-Upstream-Key:      <调用方自己的密钥>
X-Pendev-Upstream-Model:    claude-sonnet-4
X-Pendev-Upstream-Api:      anthropic-messages
```

带齐前两个就以调用方为准，否则回落到页面上配置的默认上游。密钥只在内存里用于转发，不写入任何文件。

侧栏四个页面在程序构造阶段一次性创建好，切换只改变可见性，没有首次点击的构造延迟；`--page-timing` 可以查看当前耗时（本机约 0.5 秒全部发生在窗口出现之前）。
## 存储与恢复

已核对 Windows 版 Pen 2.0 的桌面程序实现。它读取 `%USERPROFILE%\.pencil\session-desktop.json`，并兼容同目录的旧版 `license-token.json`。切换时按配置移动会话文件。点击记录会在当前 Windows 用户的私有本地存档中保存一份会话，供下次恢复。画布标签和 MCP 配置继续使用原路径。原控制台的本机 stdio 桥在 Pen 重启后连接当前桌面实例。

账号存档放在 `%USERPROFILE%\.pencil\.pendev-account-switcher\`。`profiles.json` 保存本机别名、当前配置和切换进度。会话文件含登录凭据，应保存在个人 Windows 用户的本地磁盘。退出切换器后，Pen 会继续使用当前选中的配置。

切换中断后，重新打开程序并点「恢复中断的切换」。这将完成上次选定的切换，然后可以点「切回上一个」。遇到两个位置同时出现相同会话文件时，程序会保留文件并提示冲突。

## 编译与自测

发布构建统一走 `packaging\build-release.ps1`：不带参数时版本取自 `PenAccountSwitcher.csproj` 的 `<Version>`，所以发版前先把 `<Version>` 改成与 GitHub release 一致的版本号，再执行 `pwsh packaging\build-release.ps1`，产物落在 `dist`（`portable/PenAccountSwitcher.exe`、`*-setup.msi`、`SHA256SUMS.txt`）。`dist` 仅保留当前构建，生成新构建前先清理旧内容。验证发布版时运行 `PenAccountSwitcher.exe --self-test <报告绝对路径>`；模拟网关另有 `PenAccountSwitcher.exe --gateway-check <上游端口> <网关端口> <报告绝对路径>`，会起一个假上游验证模型名改写、密钥替换、令牌校验和接管/还原的字节级回滚；`PenAccountSwitcher.exe --page-timing <报告绝对路径>` 输出四个侧栏页面的构造耗时，用来确认切换不再有首次点击的构造延迟。报告应使用新的文件名。自测在临时目录使用模拟账号，覆盖切换、恢复、文件冲突和窗口按钮。真实账号首次登录由使用者在 Pen 客户端完成。

账号列表和切换交互参考 [Kiro Account Manager](https://github.com/hj01857655/kiro-account-manager)。文件适配根据本机 Pen 程序独立实现。

## 外观与发布

点击侧栏「设置与关于」，可直接在主窗口预览并选择跟随系统、浅色或深色，也可查看作者 Adsryen 和开源仓库。程序会记住主题、主窗口位置、尺寸和最大化状态；页面、弹窗、输入框、下拉框与滚动条共享同一套深浅色视觉规范。点「检查更新」后可通过浏览器下载新版本的便携 ZIP 或 MSI。

发布时先提交代码和 `.github/workflows/release.yml`，再推送版本标签：

```sh
git tag v0.0.4
git push origin v0.0.4
```

CI 将标签写入程序版本，在 Windows x64 上构建自包含程序并运行自测。通过后会发布便携 ZIP、MSI 和 `SHA256SUMS.txt`。每次正式发布使用一个新的三段式标签。MSI 支持升级安装。

在 Windows 上使用 .NET 8 SDK 和 PowerShell 7.4 或更新版本，运行 `./packaging/build-release.ps1 -Tag v0.0.5` 会清理 `dist`，生成可直接运行的 `dist/portable/PenAccountSwitcher.exe`、MSI 和 `SHA256SUMS.txt`。GitHub Actions 使用 `-CreatePortableZip`，正式 Release 继续发布便携 ZIP、MSI 和校验文件。

## WebDAV 同步

「设置与关于」里新增「同步」标签，用任意 WebDAV 服务器在多台机器之间同步账号库。同步的内容就是本机账号库本身：`profiles.json` 里的槽位（别名、邮箱、当前配置指向）以及各槽位的会话快照。远端只放一个文件 `vault.pendev`，整库打包成一个容器，不做逐文件同步。

WebDAV 密码与同步口令只以 DPAPI 密文保存在本机 `%LOCALAPPDATA%\PenAccountSwitcher\webdav-sync.json` 里，不上传、不写日志。同步口令用于加密远端内容：填了口令，上传的容器是 AES-GCM 密文，口令本身也只在本地派生密钥；换机器同步时必须填写同一个口令，否则读不出远端内容。不填口令时远端是明文容器，只适合自己完全可控的服务器。

同步方向有三种：双向合并（两边都改过的槽位交给冲突策略处理）、只上传本机、只下载远端。冲突处理也有三种：两边都保留（较旧的那份另存为带「（冲突副本）」后缀的槽位，两边内容都留下）、以本机为准、以远端为准。开启「按间隔自动同步」后按设置的分钟数（5 到 1440）在后台同步，首次开关打开时会立刻同步一次。

限制：账号密码与开发者密钥都由 DPAPI 绑定当前 Windows 账号，同步只搬运账号库文件，不搬运这份本机绑定关系，因此换机器后需要重新录入开发者密钥。
