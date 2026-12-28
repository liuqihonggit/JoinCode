# TASK377 供应商登录引导与自定义供应商档案连接测试落地

- 状态：已完成
- 日期：2026-12-28

## 背景

TUI 原 `/login` 只问供应商并索取 API Key，用户不知道去哪注册、默认接入点是什么、供应商换端点后改哪个文件哪个键；GUI 也没有登录引导入口，只能到设置页摸索。同时内置供应商预设只覆盖固定几家，用户无法自定义供应商（协议、API Key、端点、模型名称、思考深度）并验证连通性；若 TUI 与 GUI 各写一套校验、落盘与连接测试，两端规则会漂移。

本次落地两层：① 登录引导——把「选供应商 → 注册网址 → 填 Key → 默认接入点与手改位置」收敛为单一真相，TUI 与 GUI 同源渲染；② 自定义供应商——L1 `Guard.Configuration` 共享档案层 + `~/.jcc/vendors.yml` 定义 + TUI `/vendor add|test|remove` + GUI `vendors/*` RPC 与面板，两级开关控制。规范见 [ADR 0255](../../adr/architecture/0255-custom-vendor-profile-and-shared-store.md)。

## 实现落点

| 基建实现 | 消费点 | 已实现 | 已验收 |
| --- | --- | --- | --- |
| `resources/guard/vendor_inferences.yml` 扩充 display_name / signup_url / 默认 endpoint / endpoint_hint；`VendorInferencesData` 解析并校验必填项 | 共享配置加载 | 是 | 是（Guard.Config.Tests 供应商推断与引导目录用例通过） |
| `VendorGuideCatalog`（`guard_configuration/core/providers/shared`）提供供应商引导视图与 `DescribeEndpointOverride()` 文案 | TUI `LoginCommand`、GUI `DshLoginGuideCatalog` | 是 | 是（同源测试断言两端口径一致） |
| 功能开关 `LoginGuide`（总）+ `LoginGuideOpenBrowser`（子）登记到 flags.yaml / JccFeatureFlag / JccFeatureFlags | TUI `/login`、GUI 路由与注入 | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；关→开与子开关二值真机对比见下） |
| TUI `/login`：供应商列表带显示名/默认接入点/注册网址；密码框内嵌注册网址、默认接入点与手改文件（`settings.yml: vendor.<name>.endpoint`、`JCC_ENDPOINT`、`providers_llm/<name>/config.yml: endpoint`）；输入 `o` 打开浏览器（子开关控制）；成功后提示接入点 | `LoginCommand.cs` | 是 | 是（ConPTY 真机驱动见下） |
| GUI `loginGuide/catalog`、`loginGuide/openEndpointConfig` RPC + `DshLoginGuideUi` 注入面板（卡片选供应商、可点注册链接、API Key 保存、默认接入点与手改文件/打开配置文件按钮） | `DshPlatformRpcHandlers`、`DshWebHost` 静态注入 | 是 | 是（真实 DshWebHost HTTP 协议三态对比；真实桌面窗口点击走查见下） |
| `VendorProfile` / `VendorProfileInput` / `VendorsFile` / `VendorProfileEntry` / `VendorProfileCatalog` / `VendorValidationException`（`core/vendors/VendorProfile.cs`）：预设与自定义统一形状，全字符串字段；`DescribeEndpointOverride` 给出手改位置 | TUI `/vendor`、GUI `DshLoginGuideCatalog`、`VendorProfileStore` | 是 | 是（`VendorInferencesDataTests` + `VendorProfileStoreTests` 23 / 23） |
| `VendorProfileRules` + `VendorProfileStore`（`core/vendors/VendorProfileStore.cs`）：标识/协议/接入点/模型/思考深度/环境变量名校验与归一，`vendors.yml` 读写，保存 `auth.yml`（DPAPI），移除定义与凭据，最低优先级投影进 `SettingsJson.Vendor` | `SettingsLoader`、`ProviderDefinitionRegistry`、`ProviderSwitchService`、TUI/GUI | 是 | 是（Guard 23 / 23；Composition 70 / 70；GUI 448 / 448） |
| `VendorConnectionTester`（`core/vendors/VendorConnectionTester.cs`）：按协议构造 `/models` 地址与鉴权头，状态分类与模型列表；超时读参数 `VendorConnectionTester.TimeoutMs`（`params-guard.yaml`，`type: long`，默认 10000） | TUI `/vendor test`、GUI `vendors/test` | 是 | 是（单测 7 个 + 真机对本地 HTTP 探针 200 成功与关断不探测） |
| 开关 `CustomVendor`（总）+ `CustomVendorTestConnection`（子，parent 约束）登记 `flags.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | TUI `/vendor add\|test\|remove`、`/vendor list`、GUI `vendors/*`、`loginGuide/catalog` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；TUI 与 GUI 各三态真机二值见下） |
| TUI `/vendor add\|test\|remove`（`VendorCommand.Custom.cs`）+ `/vendor list` 合并目录标注自定义与当前（`VendorCommand.cs`）；`/vendor` 标注 `IsAvailableWithoutLogin = true` 解除未登录死锁 | `VendorCommand`、`SlashCommandSource` | 是 | 是（ConPTY 真机驱动：开/关/子关三态，含落盘与请求日志；`NativeTui.Host.Tests` 198 / 198） |
| `ProviderDefinitionRegistry.ReloadAsync` / `ReloadIfSupportedAsync` / `ApplyCustomVendorsAsync`、`ProviderSwitchService` 凭据回退 `auth.yml`、`JccChatSession.SetVendorAsync` 重载 | TUI 保存后即时切换、GUI 激活供应商 | 是 | 是（真机 `/vendor add` 后即列出且 `已切换供应商: hub → my-deepseek`） |
| GUI `vendors/save\|test\|remove\|activate` RPC、`loginGuide/catalog` 扩展（自定义字段 + `customVendorEnabled` / `testConnectionEnabled`）、`DshLoginGuideUi` 自定义表单与「测试连接 / 保存并启用 / 删除」、`DshCredentialStore.RoutesAsync` 合并自定义 | `DshVendorRpcHandlers`、`DshLoginGuideCatalog`、`DshLoginGuideUi`、`DshCredentialStore` | 是 | 是（真实 `DshWebHost` HTTP 三态对比；真实桌面窗口点击走查；`--dsh-smoke` PASS） |
| `JccChatSession.UpdateVendorProfileModelAsync` 改为经 `IConfigurationService.SetAsync("model")` 走 YAML 感知嵌套键写入（修复原实现按 JSON 解析 `settings.yml` 失败与写死 `~/.jcc` 忽略隔离目录的问题） | `JccChatSession.SetVendorAsync` / `SetModelAsync`、桌面「保存修改并启用」 | 是 | 是（真实桌面保存并启用后 `settings.yml` 出现 `vendor.my-deepseek.model: deepseek-chat`、`current.profile: my-deepseek`；`NativeGui.Host.Tests` 70 / 70） |
| `JccChatSession.Settings` 持久化失败显式化：`SetModelAsync` / `SetVendorAsync` / `SetEffortLevelAsync` 遇 `IConfigurationService.SetAsync/RemoveAsync` 返回 `false` 抛 `InvalidOperationException`，不再只打印错误后返回成功；`DshWebHost.HandleRpcAsync` 对未处理异常回 `rpc/exception` 失败信封 | GUI 模型/供应商/思考深度切换 RPC | 是 | 是（`JccChatSessionSettingsPersistenceTests` 4 / 4；`NativeGui.Host.Tests` 74 / 74；`NativeGui.Core.Tests` 448 / 448） |
| `JccChatSessionSettingsPersistenceTests`（`native_gui.host.tests/hosting`）：隔离 `AppDataConstants.Paths` + 真实 YAML `settings.yml` 种子 + 真实 `ConfigurationService`，调用后用生产 `SettingsLoader` 独立重读，验证 profile/model/effortLevel 落盘、保留其他供应商与字段、缺少 `current.profile` 时抛错 | GUI 会话设置写入 | 是 | 是（4 / 4 通过；覆盖原 `UpdateVendorProfileModelAsync` 按 JSON 解析 YAML / 写死主目录回归） |
| `Verify-GuiHostConfigIo.py`（Host 层禁止裸 `JsonNode.Parse` / `JsonDocument.Parse` / 反序列化与 `SpecialFolder.UserProfile`，RPC 线协议白名单 `DshSmokeRunner.cs`）+ `ci-architecture.yml` 静态门禁接线 + `pre-commit` 条件生成物校验（暂存区触及代码/开关/工作流时跑 `Verify-EnvCatalog` / `Gen-UserReferenceDocs --check` / `Sync-OrgReferenceDocs --check`） | GUI Host、本地提交、CI | 是 | 是（红绿实测：违规探针 `exit=1` → 移走 `exit=0`；钩子红态拦 `gates.md` 过期并给出修复命令；`gates.md` 已重生成） |
| 共享写入口写后重读自证（ADR 0256）：`VendorProfileStore.SaveCustomAsync/RemoveCustomAsync`、`ConfigLoader.SaveApiKeyToJccAsync/RemoveApiKeyFromJccAsync`、`ConfigurationService.RemoveAsync` 写盘后用生产读路径重读比对；`Verify-GuiHostConfigIo.py` 增禁 Host 写 API 直写用户配置文件（`SettingsFilePath/AuthFilePath/GetVendorsFilePath` 或 `settings/auth/vendors` 文件名同语句窗口） | TUI `/vendor add\|remove`、GUI `vendors/save\|remove`、`credentials/set\|unset`、`/login` 与设置写入 | 是 | 是（红绿实测见 §6：篡改写盘 → 保存抛错并指出文件+字段/键；门禁探针 `exit=1` → 移走 `exit=0`；真实 `DshWebHost` `vendors/save`→`remove` 全程 `ok:true`；Guard 1567 / Host 74 / Core 448 / TUI 198） |

## 验收证据（2026-12-28，真实入口）

### 1) 编译与测试

- `dotnet build modules/apps/cli/JoinCode.csproj`：`已成功生成。 0 个警告 0 个错误`
- `dotnet build native_gui/apps/NativeGui.Host/NativeGui.Host.csproj`：`已成功生成。 0 个警告 0 个错误`
- `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj --filter "FullyQualifiedName~VendorProfileStoreTests|FullyQualifiedName~VendorInferencesDataTests"`：`已通过! - 失败: 0，通过: 23`
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "FullyQualifiedName~VendorCommandTest|FullyQualifiedName~LoginCommandTest|FullyQualifiedName~UpgradeCommandTest"`（rebase 后含上游 UpgradeCommandTest）：`已通过! - 失败: 0，通过: 70`
- `dotnet test native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj`（rebase 后含上游新增 2 例）：`已通过! - 失败: 0，通过: 448`
- `dotnet test native_tui/tests/NativeTui.Host.Tests/NativeTui.Host.Tests.csproj`：`已通过! - 失败: 0，通过: 198`
- `dotnet test native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj`：`已通过! - 失败: 0，通过: 70`
- `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj`（全量，rebase 后）：`已通过! - 失败: 0，通过: 1567`
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj`（全量，rebase 后，本机 Hub 未运行）：`已通过! - 失败: 0，通过: 1800`

### 2) TUI 真机（ConPTY 驱动真实 `jcc.exe`，隔离 `JCC_APP_DATA_FOLDER`）

#### 2.1 登录引导（`/login` → `deepseek` → `sk-test-login-guide` → `/exit`）

| 开关状态 | 原样输出要点 |
| --- | --- |
| 总开关关（`JCC_LOGIN_GUIDE=false`） | 选择器仅 `1. openai（内置端点）`…；密钥框 `请输入 openai API Key:`；无注册网址、无接入点说明（落盘 `auth.yml` 记录了探针最后输入的 `/exit`，证明走通老提示路径） |
| 总开关开（默认） | 列表 7 项含 `默认接入点 … · 注册/创建 Key: …`；密码框内 `1) 注册/创建 API Key：https://platform.deepseek.com/api_keys`、`2) 默认接入点：https://api.deepseek.com`、`供应商更换接入点时，手动修改 <appdata>\settings.yml 的 vendor.deepseek.endpoint（或设置环境变量 JCC_ENDPOINT）。`、`GUI 模型页的「接入点 / baseURL」写到 <appdata>\providers_llm\deepseek\config.yml 的 endpoint…`、`输入 o 打开注册页，或直接粘贴 API Key（Esc 取消）`；成功后 `deepseek 登录成功！` + `接入点：https://api.deepseek.com；若供应商更换端点，改 <appdata>\settings.yml 的 vendor.deepseek.endpoint（或 JCC_ENDPOINT）`；`auth.yml` 写入 `deepseek: sk-test-login-guide` |
| 总开 + 子开关关（`JCC_LOGIN_GUIDE_OPEN_BROWSER=false`） | 列表仍是带网址的详细版，密码框只显示 `请粘贴 API Key（Esc 取消）：`，不再出现 `输入 o 打开注册页` |

#### 2.2 自定义供应商（`tui_drive.py` 驱动 ConPTY，本地模拟供应商 `127.0.0.1:18765` 返回 `deepseek-chat`/`deepseek-reasoner`）

总开关开（默认，`run_on4`）：

| 命令 | 原样输出要点 |
| --- | --- |
| `/vendor list`（未登录态直接可用） | `● === 可用供应商 ===` 列出 7 个内置预设；`当前供应商: hub — Hub 托管…`；`自定义供应商: /vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]；/vendor --help 查看说明` |
| `/vendor add my-deepseek openai-compatible http://127.0.0.1:18765/v1 deepseek-chat high sk-vendor-test` | `● 已保存自定义供应商：my-deepseek（my-deepseek）`、`当前接入点：http://127.0.0.1:18765/v1`、`如需更换接入点，编辑 <appdata>\vendors.yml 的 vendors.my-deepseek.endpoint`、`已切换供应商: hub → my-deepseek`、`下一步：运行 /vendor test my-deepseek 验证连通性；以后用 /vendor set my-deepseek 切换。` |
| `/vendor list`（新增后） | `my-deepseek ← 当前（自定义 · openai-compatible · http://127.0.0.1:18765/v1 · 模型 deepseek-chat · 思考深度 high）` |
| `/vendor test my-deepseek` | `● 正在测试 my-deepseek（openai-compatible）→ http://127.0.0.1:18765/v1 ...`、`✓ 连接成功（HTTP 200）：my-deepseek 可达，发现 2 个模型（如 deepseek-chat、deepseek-reasoner）。`、`请求地址: http://127.0.0.1:18765/v1/models（3 ms）` |

- 落盘：`vendors.yml` 含 `version: 1` 与 `my-deepseek: { display_name, protocol: openai-compatible, api_key_env_var: MY_DEEPSEEK_API_KEY, endpoint, model: deepseek-chat, effort: high }`；`auth.yml` 写入 `my-deepseek: "dpapi:..."`（非明文）。
- 模拟服务请求日志：`GET /v1/models auth=Bearer sk-vendor-test xkey=None`。

总开关关（`JCC_CUSTOM_VENDOR=false`，`run_off`）：

| 命令 | 原样输出要点 |
| --- | --- |
| `/vendor list` | 仅 7 个内置预设与当前供应商，**不出现**自定义提示行 |
| `/vendor add …` | `● 自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false），新增自定义供应商不可用` |
| `/vendor test my-deepseek` | `● 自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false），连接测试不可用` |
| `/vendor remove my-deepseek` | `● 自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false），删除自定义供应商不可用` |

- 隔离目录无 `vendors.yml`，模拟服务无新增请求。

总开 + 子开关关（`JCC_CUSTOM_VENDOR_TEST=false`，`run_testoff`）：

| 步骤 | 原样输出要点 |
| --- | --- |
| `/vendor add …` | 与开启态相同保存成功并切换（`已保存自定义供应商：my-deepseek`） |
| `/vendor test my-deepseek` | `● 连接测试已关闭（开关 JCC_CUSTOM_VENDOR_TEST=false）：配置已保存，不发起探测`（模拟服务无新增请求） |
| `/vendor remove my-deepseek` | `● 已删除自定义供应商: my-deepseek（同时从 auth.yml 移除了对应 API Key）`、`当前会话仍指向 my-deepseek：请运行 /vendor set <其他供应商> 切换，或重启 jcc 重新选择` |
| 收尾文件 | `vendors.yml` 为 `vendors: {}`、`auth.yml` 为 `{}`；`/vendor list` 不再出现自定义项 |

### 3) GUI 真实桌面与 WebHost 协议（隔离应用数据目录）

#### 3.1 真实 WebHost HTTP（`GuiProbe` 启动真实 `DshWebHost.Start`，POST 真实 HTTP 路由）

| 状态 | 原样结果 |
| --- | --- |
| 登录引导总开关关 | `index.html contains loginGuide script: False`；`GET api/loginGuide/ui.js status=404 len=0`；`POST api/loginGuide/catalog` → `ok:false, error.code=loginGuide/disabled` |
| 登录引导总开关开 | `index.html contains loginGuide script: True`；`GET api/loginGuide/ui.js status=200 len=20095 contentType=text/javascript; charset=utf-8`；`catalog` → `enabled:true, openBrowser:true`，7 个供应商含 `signupUrl`、`defaultEndpoint`、`endpointConfigKey`、`endpointConfigFilePath`、`settingsFilePath`、`endpointEnvVar`、`endpointOverrideText`（路径均指向注入的隔离目录） |
| 登录引导总开 + 子开关关 | `catalog` → `enabled:true, openBrowser:false` |
| 自定义供应商总开关开 | `api/vendors/save` → `ok:true`（`已保存自定义供应商 My DeepSeek（my-deepseek）：<appdata>\vendors.yml`），`vendors.yml exists=True`；`loginGuide/catalog` → `total=8`、`customVendorEnabled=true`、`testConnectionEnabled=true`，自定义项 `{vendor: my-deepseek, protocol: openai-compatible, model: deepseek-chat, effort: high, defaultEndpoint: http://127.0.0.1:18765/v1, isCustom: true, editable: true, configured: true}`；`api/vendors/test` → `success:true, status:"ok", httpStatus:200, models:["deepseek-chat","deepseek-reasoner"], testUrl:"http://127.0.0.1:18765/v1/models"`；`api/vendors/remove` → `ok:true`；删内置预设 `openai` → `ok:false, error.code=vendors/rejected, message='openai' 是内置预设供应商，不能删除` |
| 自定义供应商总开关关 | `api/vendors/save` → `ok:false, error.code=vendors/disabled`，`vendors.yml exists=False`；`catalog total=7 customVendorEnabled=False testConnectionEnabled=False`；`vendors/test`、`vendors/remove` 同为 `vendors/disabled` |
| 自定义供应商总开 + 子开关关 | `api/vendors/save` → `ok:true`；`catalog total=8 customVendorEnabled=True testConnectionEnabled=False`；`api/vendors/test` → `ok:false, error.code=vendors/test-disabled`；`api/vendors/remove` → `ok:true` |

`jcc-gui.exe --dsh-smoke` 输出 `[dsh-smoke] PASS`（首页注入、待确认收件箱与 session/goals 主路径未被破坏）。

#### 3.2 真实桌面窗口点击走查

环境：真实 `jcc-gui.exe`（Avalonia + WebView2 桌面窗口），隔离 `JCC_APP_DATA_FOLDER` 与 `JCC_WEBVIEW_DATA_DIR`，手工启动本机构建 `jcchub.exe`（`/health` 返回 `{"status":"ok","agents":0,"providers":4}`），本地模拟供应商 `127.0.0.1:18765`；用真实鼠标/键盘逐项点击并截图确认（截图本地留存 `.xxx/desktop_probe`）。

| 步骤 | 原样结果（截图见验收证据目录） |
| --- | --- |
| 点击窗口右下角 `供应商 · 1/7 已配置` | 面板展开：左侧 7 个预设（OpenAI、Anthropic Claude、Azure OpenAI、DeepSeek、Agnes AI、商汤日日新 SenseNova、智谱 BigModel）与「＋ 自定义供应商」；右侧含注册链接、API Key 输入框与保存密钥、默认接入点、手改文件（指向隔离目录 `...\desktop_probe\appdata\settings.yml` 与 `providers_llm\openai\config.yml`）及「打开配置文件」按钮 |
| 点击「＋ 自定义供应商」并逐项填写 `my-deepseek` / `My DeepSeek` / `openai-compatible` / `http://127.0.0.1:18765/v1` / `deepseek-chat` / `high` / `sk-vendor-desktop` | 表单字段全部按字符串接受；API Key 输入框显示为密码掩码 |
| 点击「测试连接」 | 面板显示 `✓ 连接成功（HTTP 200）：my-deepseek 可达，发现 2 个模型（如 deepseek-chat、deepseek-reasoner）。请求地址：http://127.0.0.1:18765/v1/models（5 ms）`；模拟服务请求日志新增 `GET /v1/models auth=Bearer sk-vendor-desktop xkey=None` |
| 点击「保存并启用」 | 底部提示 `已保存自定义供应商 My DeepSeek（my-deepseek）：D:\project\w1\.xxx\desktop_probe\appdata\vendors.yml；已切换到 My DeepSeek（my-deepseek），模型 deepseek-chat，思考深度 high`；`vendors.yml` 落盘 version 1 + 全字段，`auth.yml` 写入 `my-deepseek: "dpapi:..."`；`settings.yml` 出现 `vendor.my-deepseek.model: deepseek-chat`、`current.profile: my-deepseek`、`effortLevel: high`；列表出现 `My DeepSeek 当前 自定义 已配置`，按钮变为 `供应商 · 2/8 已配置`；进程保持存活且控制台无报错 |
| 重启桌面客户端后再次打开面板 | 仍为 `供应商 · 2/8 已配置`，`My DeepSeek` 带 `当前 自定义 已配置` 徽标（自定义定义、密钥与选中态均持久化） |
| 点击 `My DeepSeek` 卡片进入编辑视图 | 名称/显示名/协议/接入点/模型/思考深度全部回填；API Key 占位提示 `留空沿用已保存密钥`；接入点与配置位置显示 `当前接入点：http://127.0.0.1:18765/v1` 与 `vendors.my-deepseek.endpoint` 手改位置 |
| 留空 API Key 点击「测试连接」 | 沿用已保存密钥成功：`✓ 连接成功（HTTP 200）：my-deepseek 可达，发现 2 个模型（如 deepseek-chat、deepseek-reasoner）。`；模拟服务日志新增 `GET /v1/models auth=Bearer sk-vendor-desktop` |
| 点击「保存修改并启用」 | 成功提示保存与切换，进程保持存活；`settings.yml` 中 `vendor.my-deepseek.model` 与 `current.profile` 正确 |
| 点击「删除」 | 状态提示 `已删除自定义供应商 my-deepseek（同时移除 auth.yml 对应 API Key）；当前会话仍指向它，请切换到其他供应商`；`vendors.yml` 变为 `version: 1 / vendors: {}`，`auth.yml` 变为 `{}`；列表回到 7 项，按钮回到 `供应商 · 1/7 已配置` |
| 关闭态对照（`JCC_CUSTOM_VENDOR=false` 启动同一客户端） | 面板仅 7 个预设，**无**底部「＋ 自定义供应商」按钮（开态 8 项含 `My DeepSeek` 且有按钮） |

真实桌面走查发现并修复一个既有缺陷：`JccChatSession.UpdateVendorProfileModelAsync` 原实现把 `settings.yml` 当 JSON 用 `JsonNode.Parse` 改写且写死 `~/.jcc`（忽略 `JCC_APP_DATA_FOLDER`），在 YAML 配置（ADR 0176）下必报 `'v' is an invalid start of a value`；已改为经共享 `IConfigurationService.SetAsync("model")` 走 YAML 感知的嵌套键写入，`SetModelAsync` 去掉重复写入，并删除不再使用的重载。修复后同一桌面操作无报错且配置正确落盘。

### 4) 门禁脚本

- `Verify-FeatureFlagCatalog.py`：`[OK] 开关目录通过：72 开关（多级 50 / 单级存量基线 22）/ 6 阈值 / 1201 参数 / 99 TUI 参数（分域 16 文件）`
- `Verify-DocMetadata.py --check-index`：`[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（229 个 ADR）全部对账通过`、`文书三要素门禁通过`
- `Verify-AdrNumbering.py`：`[OK] ADR 编号门禁通过：250 个 ADR，历史重号 12 组（冻结基线 12 组）`
- `Verify-TaskNumbering.py`：`[OK] 任务编号门禁通过：370 份任务文档，TASK152+ 编号唯一且标题一致；历史归档重号基线冻结 32 组（TASK151 及以前）`
- `Verify-JccaRegulation.py --check-layer-model`：`[OK] JCC-A 层模型: 173 个生产项目全部归层（L0=50 / L1=4 / L2=107 / L3=4 / L4=8），无散落 .cs`
- `Verify-JccaRegulation.py --check-onion-dependencies`：`[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）`
- `Verify-JccaRegulation.py --check-locks`：`[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 23 个文件 55 处（见锁基线，只减不增）`
- `Verify-JccaRegulation.py --check-state-machines`：`[OK] JCC-A 状态机登记: 19 个关键流程状态机登记核对通过`
- `Verify-EnvCatalog.py`：`[OK] 环境变量词典通过：181 项（用户 137 / 诊断 21 / 内部 17 / 测试 6）`
- `Gen-UserReferenceDocs.py --check`：`[OK] 参考页与源码一致`（`=== 汇总: 97 命令 / 35 CLI 参数 / 181 环境变量 ===`）
- `Sync-OrgReferenceDocs.py --check`：`[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md`
- `Verify-GuiHostConfigIo.py`：`[OK] GUI 宿主配置 I/O 门禁通过：Host 生产代码经共享配置服务读写（扫描命中 2 处白名单线协议解析；白名单 1 个文件（DshSmokeRunner.cs））`

### 5) 后续防护：配置落盘契约测试与开发阶段门禁（2026-12-28 追加）

#### 5.1 生成物校验进 pre-commit（本地快速反馈，CI 兜底）

- `pre-commit`（`non_deliverables_tools/git-hooks/pre-commit`）新增第 4 类检查：暂存区文件名命中 `modules/|native_gui/|native_tui/|resources/config/|.github/workflows/` 或 `*.cs|*.csproj|*.props` 时，依次执行 `Verify-EnvCatalog.py`、`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`（均 `timeout 30`）；docs-only 提交不触发，避免每次提交付全仓扫描。
- 实测耗时：`Gen-UserReferenceDocs.py --check` 约 5.1s、`Sync-OrgReferenceDocs.py --check` 约 1.6s；已通过 `Install-GitHooks.ps1` 重装到共享 hooks 目录。
- 红态：暂存一个触发输入变更的探针文件后执行钩子 → `[FAIL] 组织层参考页已过期（运行 Sync-OrgReferenceDocs.py 重新生成）: ['docs/reference/gates.md']` 并输出「为什么 / 怎么改 / 豁免 / 参考」四段引导，钩子 `exit=1`；探针归档到 `.xxx/precommit_probe/` 后恢复。
- 绿态：重跑 `Sync-OrgReferenceDocs.py` 后暂存本批全部改动执行钩子 → 行尾、豁免、构建覆盖、Host 配置 I/O、环境变量词典、两份生成参考页全部 `[OK]`。

#### 5.2 GUI 配置落盘契约测试（真实 YAML 种子 + 独立重读）

新增 `JccChatSessionSettingsPersistenceTests`（`native_gui/tests/native_gui.host.tests/hosting`）4 例：每例隔离 `AppDataConstants.Paths` 到独立内存根、先用 YAML 种子写 `settings.yml`、注册真实 `ConfigurationService`，调用后会再用生产 `SettingsLoader.LoadAllSourcesAsync` 从文件独立重读断言：
- `SetModelAsync` 后 `current.profile` 仍为 `openai`、`vendor.openai.model` 更新、`endpoint` 与 `autoFetchModels: false` 原样保留；
- `SetVendorAsync("anthropic")` 后 `current.profile`、`vendor.anthropic.model` 落盘，`vendor.openai` 保留（原实现因 JSON 解析 YAML 失败只写 profile 不写 model，会挂在这条）；
- `SetEffortLevelAsync` 写 `high`、`auto` 移除且 profile 保留；
- `current.profile` 缺失时 `SetModelAsync` 抛 `InvalidOperationException` 而非静默成功。
- 结果：`dotnet test native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj` → `已通过! - 失败: 0，通过: 74`；`NativeGui.Core.Tests` → `已通过! - 失败: 0，通过: 448`。
- 红态实测：临时把 `UpdateVendorProfileModelAsync` 退化为不写 model 后，`SetVendorAsync_ExistingYamlSettings_PersistsProfileAndModelAndPreservesOtherVendors` 失败（`KeyNotFoundException: The given key 'anthropic' was not present in the dictionary.`）；恢复实现后 4 / 4 通过。探针备份留在 `.xxx/persist_test_backup.cs.bak`。

#### 5.3 Host 层配置 I/O 静态门禁（违规即拦）

- 新增 `non_deliverables_tools/scripts/Verify-GuiHostConfigIo.py`，扫描 `native_gui/apps/NativeGui.Host/**/*.cs`（跳过 `bin/obj` 与注释）：禁止 `JsonNode.Parse(` / `JsonDocument.Parse(` / `RelaxedJsonSerializer.Deserialize` / `JsonSerializer.Deserialize`（行内 `ToJson(` 放行）与 `SpecialFolder.UserProfile`；唯一白名单 `DshSmokeRunner.cs`（RPC 线协议 JSON，理由写在脚本 `ALLOWED_FILES`）。已接入 `ci-architecture.yml` 的静态契约门禁步骤与 `pre-commit` 快速环。
- 红态实测：临时在 Host 放 `JsonNode.Parse(content)` 探针 → `[FAIL] GUI 宿主配置 I/O 门禁：1 处违规 —— Host 层直接解析用户配置或硬编码用户目录`，含「为什么 / 怎么改 / 豁免 / 参考」与违规行 `native_gui/apps/NativeGui.Host/hosting/__GateProbeBad.cs:3`，`exit=1`；移入 `.xxx/gui_host_config_io_probe/` 后 `[OK] GUI 宿主配置 I/O 门禁通过…`，`exit=0`。
- 组织层参考页已重生成：`docs/reference/gates.md` 门禁数 51 → 52 并新增 `Verify-GuiHostConfigIo.py` 行（`ci-architecture.yml`）。

### 6) 配置写入口写后重读自证（2026-12-28 追加，ADR 0256）

#### 6.1 实现

- `VendorProfileStore.SaveCustomAsync` 写 `vendors.yml` 后经 `LoadCustomFromDirectoryAsync` 重读，比对 `display_name/protocol/api_key_env_var/endpoint/model/effort/models_endpoint` 7 字段；`RemoveCustomAsync` 写后重读确认该供应商已不在清单。`SaveApiKeyOrExplainAsync` 在 `auth.yml` 写失败时说明「定义已写入 vendors.yml，但 API Key 回读不一致」。
- `ConfigLoader.SaveApiKeyToJccAsync` 写后经 `LoadStoredApiKeyAsync`（DPAPI 解密）回读比对明文；`RemoveApiKeyFromJccAsync` 删除后回读必须为空。
- `ConfigurationService.RemoveAsync` 补与 `SetAsync` 同口径的落盘回读：删除后 `LoadSettingFromSettingsJsonAsync` 仍读到值返回 `false`，且缓存改为回读确认后才移除。
- `Verify-GuiHostConfigIo.py` 第二类规则：Host 生产代码的写 API（`WriteAllText(Async)` / `WriteAllBytes(Async)` / `AppendAllText(Async)` / `EditFileAsync` / `File.WriteAll*|Create|Open|Replace`）与 `SettingsFilePath` / `AuthFilePath` / `GetVendorsFilePath` / `settings|auth|vendors` 的 `yml|json` 出现在同一语句窗口（±120 字符，覆盖跨行调用）即违规。

#### 6.2 红绿实测

- `vendors.yml` 写后读回（红）：临时在 `SaveCustomAsync` 把写入条目的 `Model` 改成 `corrupted-by-red-probe`，`dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj --filter "FullyQualifiedName~VendorProfileStoreTests"` → 失败 2 / 7：`Core.Configuration.VendorValidationException : 保存供应商 my-deepseek 后回读 C:\Users\54076\AppData\Local\Temp\jcc_vendor_store_test\.jcc\vendors.yml 的 model 与写入值不一致：写入未真正生效，请检查磁盘是否可写后重试。` 恢复后 7 / 7 通过。
- `auth.yml` 写后读回（红）：临时把密文改为 `ApiKeyProtector.Encrypt(apiKey + "-red-probe")` → 失败 2 / 7：`Core.Configuration.VendorValidationException : 供应商 my-deepseek 的定义已写入 vendors.yml，但 API Key 写入 auth.yml 后回读不一致：保存 API Key 后回读 ...\auth.yml 的 my-deepseek 与写入值不一致：密钥未真正落盘，请检查文件是否可写/被占用后重试。` 恢复后通过。
- 门禁（红）：在 `native_gui/apps/NativeGui.Host/hosting/__GateProbeBadWrite.cs` 写 `=> fs.WriteAllTextAsync(paths.AuthFilePath, "{}", ct)` → `timeout 30 python non_deliverables_tools/scripts/Verify-GuiHostConfigIo.py` 输出 `[FAIL] GUI 宿主配置 I/O 门禁：0 处解析/主目录违规、1 处直写用户配置违规` + 违规行 `native_gui/apps/NativeGui.Host/hosting/__GateProbeBadWrite.cs:5: WriteAllText -> WriteAllTextAsync(paths.AuthFilePath, "{}", ct);`，`exit=1`；探针移入 `.xxx/gui_host_config_io_probe/` 后 `[OK] GUI 宿主配置 I/O 门禁通过：Host 生产代码经共享配置服务读写（扫描命中 2 处白名单线协议解析；白名单 1 个文件（DshSmokeRunner.cs））`，`exit=0`。

#### 6.3 回归与真机

- `dotnet build modules/apps/cli/JoinCode.csproj` → `已成功生成。 0 个警告 0 个错误`；`dotnet build native_gui/apps/NativeGui.Host/NativeGui.Host.csproj` → `已成功生成。 0 个警告 0 个错误`。
- Guard.Config.Tests 全量 `已通过! - 失败: 0，通过: 1567`；NativeGui.Host.Tests `已通过! - 失败: 0，通过: 74`；NativeGui.Core.Tests `已通过! - 失败: 0，通过: 448`；Composition.Tests `--filter "FullyQualifiedName~VendorCommandTest"` `已通过! - 失败: 0，通过: 26`；NativeTui.Host.Tests `已通过! - 失败: 0，通过: 198`（带构建首跑出现 1 例未知用例失败未复现，其后连续 4 次 `198 / 198`）。
- 真实 `DshWebHost`（`GuiProbe`，`PhysicalFileSystem` + 隔离 appdata `.xxx/vendor_probe/appdata_writeback` + 本机 mock 供应商 `127.0.0.1:18765`）：
  - `POST api/vendors/save` → `ok:true`，`已保存自定义供应商 My DeepSeek（my-deepseek）：...\vendors.yml`（真实 DPAPI 写 `auth.yml` 后解密回读一致才返回成功）；
  - `loginGuide/catalog` → 8 项，`my-deepseek` 为 `isCustom:true, editable:true, configured:true, credentialSource:"stored", writable:true`；
  - `POST api/vendors/test` → `ok:true`，`{success:true, status:"ok", httpStatus:200, models:["deepseek-chat","deepseek-reasoner"], testUrl:"http://127.0.0.1:18765/v1/models"}`；
  - `POST api/vendors/remove` → `ok:true`，`已删除自定义供应商 my-deepseek（同时移除 auth.yml 对应 API Key）`；`remove openai` → `vendors/rejected`；收尾 `vendors.yml` 为 `version: 1 / vendors: {}`、`auth.yml` 为 `{}`。
- 门禁：`Verify-DocMetadata.py --check-index` → `[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（230 个 ADR）全部对账通过`、`文书三要素门禁通过`；`Verify-AdrNumbering.py` → `[OK] ADR 编号门禁通过：251 个 ADR`；`Verify-TaskNumbering.py` → `[OK] 任务编号门禁通过：371 份任务文档`；`Verify-JccaRegulation.py` 四项均通过（层模型 173 项目 / 洋葱 0 新增 / 生产零锁 / 状态机 20）；`Verify-EnvCatalog.py` `181 项`；`Verify-FeatureFlagCatalog.py` `75 开关（多级 53 / 单级存量基线 22）/ 6 阈值 / 1206 参数`；`Gen-UserReferenceDocs.py --check` `参考页与源码一致`；`Sync-OrgReferenceDocs.py --check` `组织层参考页最新`；`Verify-LineEndings.py` `索引中的文本文件全部为 LF`。

## 未验证路径及原因

- TUI 输入 `o` 后真正弹出系统浏览器：会打开桌面窗口且为外部副作用，自动化驱动只验证了提示文案与子开关二值差异；`TryOpenSignupUrl` 用 `Process.Start(UseShellExecute=true)`，失败回退手动复制网址有 try/catch 兜底。
- 各供应商注册网址为编写时核实的官方控制台入口，供应商改版后可能变动；用户可在 `vendor_inferences.yml` 中就地修改。
- 桌面窗口中预设供应商的「保存密钥」与「打开配置文件」按钮未点击（前者会写真实凭据文件、后者会拉起系统文件关联程序，属外部副作用）；本次真实桌面点击覆盖了自定义供应商的添加、测试、保存启用、重启持久化、编辑预填、留空密钥测试与删除，预设侧以面板渲染、注册链接与默认接入点/手改路径展示为准，其保存路径由既有 `loginGuide` 协议测试与环境变量优先规则覆盖。
- TUI `/vendor add` 的纯交互问答路径（不带位置参数逐项输入）与密码框输入未在真机驱动中走；本次真机用位置参数 + 末尾 API Key，`VendorCommandTest` 覆盖校验与开关分支。
- 连接测试未请求真实公网供应商（避免外部副作用与真实密钥），使用本机模拟 HTTP 服务验证成功/失败分类与鉴权头；真实公网 TLS 链路按各供应商实际端点实现，未做联网冒烟。
