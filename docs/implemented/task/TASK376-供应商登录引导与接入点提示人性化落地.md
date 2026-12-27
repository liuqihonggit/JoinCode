# TASK376 供应商登录引导与接入点提示人性化落地

- 状态：已完成
- 日期：2026-12-28

## 背景

原 `/login` 只问供应商并索取 API Key，用户不知道去哪注册、默认接入点是什么、供应商换端点后改哪个文件哪个键；GUI 也没有登录引导入口，只能到设置页摸索。本次把「选供应商 → 注册网址 → 填 Key → 默认接入点与手改位置」收敛为单一真相，TUI 与 GUI 同源渲染，并挂在两级开关下。

## 实现落点

| 基建实现 | 消费点 | 已实现 | 已验收 |
| --- | --- | --- | --- |
| `resources/guard/vendor_inferences.yml` 扩充 display_name / signup_url / 默认 endpoint / endpoint_hint；`VendorInferencesData` 解析并校验必填项 | 共享配置加载 | 是 | 是（Guard.Config.Tests 供应商推断与引导目录用例通过） |
| `VendorGuideCatalog`（`guard_configuration/core/providers/shared`）提供供应商引导视图与 `DescribeEndpointOverride()` 文案 | TUI `LoginCommand`、GUI `DshLoginGuideCatalog` | 是 | 是（同源测试断言两端口径一致） |
| 功能开关 `LoginGuide`（总）+ `LoginGuideOpenBrowser`（子）登记到 flags.yaml / JccFeatureFlag / JccFeatureFlags | TUI `/login`、GUI 路由与注入 | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；关→开与子开关二值真机对比见下） |
| TUI `/login`：供应商列表带显示名/默认接入点/注册网址；密码框内嵌注册网址、默认接入点与手改文件（`settings.yml: vendor.<name>.endpoint`、`JCC_ENDPOINT`、`providers_llm/<name>/config.yml: endpoint`）；输入 `o` 打开浏览器（子开关控制）；成功后提示接入点 | `LoginCommand.cs` | 是 | 是（ConPTY 真机驱动见下） |
| GUI `loginGuide/catalog`、`loginGuide/openEndpointConfig` RPC + `DshLoginGuideUi` 注入面板（卡片选供应商、可点注册链接、API Key 保存、默认接入点与手改文件/打开配置文件按钮） | `DshPlatformRpcHandlers`、`DshWebHost` 静态注入 | 是 | 是（真实 DshWebHost HTTP 协议三态对比；页面点击交互未由真人浏览器走查，见未验证项） |

## 验收证据（2026-12-28，真实入口）

### 1) 编译与测试

- `dotnet build modules/apps/cli/JoinCode.csproj`（带还原刷新 deps.json）：成功
- `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj --filter VendorInferencesDataTests`：通过
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter LoginCommandTest`：通过
- `dotnet test native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj --filter DshReferenceAndCredentialsTests`：通过 14 / 14
- `dotnet test native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj`（全量）：通过

### 2) TUI 真机（ConPTY `Probe.exe` 驱动 `jcc.exe`，隔离 `JCC_APP_DATA_FOLDER`，输入 `/login` → `deepseek` → `sk-test-login-guide` → `/exit`）

| 开关状态 | 原样输出要点 |
| --- | --- |
| 总开关关（`JCC_LOGIN_GUIDE=false`） | 选择器仅 `1. openai（内置端点）`…；密钥框 `请输入 openai API Key:`；无注册网址、无接入点说明（落盘 `auth.yml` 记录了探针最后输入的 `/exit`，证明走通老提示路径） |
| 总开关开（默认） | 列表 7 项含 `默认接入点 … · 注册/创建 Key: …`；密码框内 `1) 注册/创建 API Key：https://platform.deepseek.com/api_keys`、`2) 默认接入点：https://api.deepseek.com`、`供应商更换接入点时，手动修改 <appdata>\settings.yml 的 vendor.deepseek.endpoint（或设置环境变量 JCC_ENDPOINT）。`、`GUI 模型页的「接入点 / baseURL」写到 <appdata>\providers_llm\deepseek\config.yml 的 endpoint…`、`输入 o 打开注册页，或直接粘贴 API Key（Esc 取消）`；成功后 `deepseek 登录成功！` + `接入点：https://api.deepseek.com；若供应商更换端点，改 <appdata>\settings.yml 的 vendor.deepseek.endpoint（或 JCC_ENDPOINT）`；`auth.yml` 写入 `deepseek: sk-test-login-guide` |
| 总开 + 子开关关（`JCC_LOGIN_GUIDE_OPEN_BROWSER=false`） | 列表仍是带网址的详细版（第 34-40 行），密码框只显示 `请粘贴 API Key（Esc 取消）：`，不再出现 `输入 o 打开注册页` |

### 3) GUI 真实 WebHost 协议（临时探针启动 `DshWebHost.Start`，隔离 `JCC_APP_DATA_FOLDER`，走真实 HTTP）

| 状态 | 原样结果 |
| --- | --- |
| 总开关关 | `index.html contains loginGuide script: False`；`GET api/loginGuide/ui.js status=404 len=0`；`POST api/loginGuide/catalog` → `ok:false, error.code=loginGuide/disabled` |
| 总开关开 | `index.html contains loginGuide script: True`；`GET api/loginGuide/ui.js status=200 len=11686 contentType=text/javascript; charset=utf-8`；`catalog` → `enabled:true, openBrowser:true`，7 个供应商含 `signupUrl`、`defaultEndpoint`、`endpointConfigKey`、`endpointConfigFilePath`、`settingsFilePath`、`endpointEnvVar`、`endpointOverrideText`（路径均指向注入的隔离目录） |
| 总开 + 子开关关 | `catalog` → `enabled:true, openBrowser:false` |

补充：`NativeGui.Host.exe --dsh-smoke` 真实宿主无窗口冒烟 `PASS`（首页注入、待确认收件箱、session/goals 主路径未被本次改动破坏）。

### 4) 门禁脚本

- `Verify-FeatureFlagCatalog.py`：`[OK] 开关目录通过：70 开关（多级 48 / 单级存量基线 22）…`
- `Verify-JccaRegulation.py --check-layer-model / --check-onion-dependencies / --check-locks / --check-state-machines`：全部 `JCC-A 条例门禁通过`

## 未验证路径及原因

- TUI 输入 `o` 后真正弹出系统浏览器：会打开桌面窗口且为外部副作用，自动化驱动只验证了提示文案与子开关二值差异；`TryOpenSignupUrl` 用 `Process.Start(UseShellExecute=true)`，失败回退手动复制网址有 try/catch 兜底。
- GUI 面板在真实浏览器/桌面窗口里的人工点击（登录保存按钮、打开配置文件按钮）：当前只验证了真实宿主下资产注入、脚本 200、catalog/openEndpointConfig 路由与凭据写入既有 RPC 的同源契约；点击链路与视觉样式未经真人截图走查。
- 各供应商注册网址为编写时核实的官方控制台入口，供应商改版后可能变动；用户可在 `vendor_inferences.yml` 中就地修改。
