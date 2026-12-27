# TASK377 自定义供应商档案与连接测试落地

- 状态：已完成
- 日期：2026-12-28

## 背景

用户提出四点：① 补充功能，让用户自定义供应商（协议、API KEY、端点、模型名称、思考深度，全部为字符串字段）并提供「测试连接」按钮；② 用 yml 区分不同供应商，自定义之外的预设只是多出登录网站等信息；③ 找共享模块避免冗余代码；④ 优化用户体验。本次落点：L1 `Guard.Configuration` 的共享供应商档案层 + `~/.jcc/vendors.yml` 自定义定义 + TUI `/vendor add|test|remove` + GUI `vendors/*` RPC 与面板 + 两级开关，规范见 [ADR 0254](../../adr/architecture/0254-custom-vendor-profile-and-shared-store.md)。

## 实现落点

| 基建实现 | 消费点 | 已实现 | 已验收 |
| --- | --- | --- | --- |
| `VendorProfile` / `VendorProfileInput` / `VendorsFile` / `VendorProfileEntry` / `VendorProfileCatalog` / `VendorValidationException`（`core/vendors/VendorProfile.cs`）：预设与自定义统一形状，全字符串字段；`DescribeEndpointOverride` 给出手改位置 | TUI `/vendor`、GUI `DshLoginGuideCatalog`、`VendorProfileStore` | 是 | 是（`VendorInferencesDataTests` + `VendorProfileStoreTests` 23 / 23） |
| `VendorProfileRules` + `VendorProfileStore`（`core/vendors/VendorProfileStore.cs`）：标识/协议/接入点/模型/思考深度/环境变量名校验与归一，`vendors.yml` 读写，保存 `auth.yml`（DPAPI），移除定义与凭据，最低优先级投影进 `SettingsJson.Vendor` | `SettingsLoader`、`ProviderDefinitionRegistry`、`ProviderSwitchService`、TUI/GUI | 是 | 是（Guard 23 / 23；Composition 53 / 53；GUI 446 / 446） |
| `VendorConnectionTester`（`core/vendors/VendorConnectionTester.cs`）：按协议构造 `/models` 地址与鉴权头，状态分类与模型列表；超时读参数 `VendorConnectionTester.TimeoutMs`（`params-guard.yaml`，`type: long`，默认 10000） | TUI `/vendor test`、GUI `vendors/test` | 是 | 是（单测 7 个 + 真机对本地 HTTP 探针 200 成功与关断不探测） |
| 开关 `CustomVendor`（总）+ `CustomVendorTestConnection`（子，parent 约束）登记 `flags.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | TUI `/vendor add|test|remove`、`/vendor list`、GUI `vendors/*`、`loginGuide/catalog` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；TUI 与 GUI 各三态真机二值见下） |
| TUI `/vendor add|test|remove`（`VendorCommand.Custom.cs`）+ `/vendor list` 合并目录标注自定义与当前（`VendorCommand.cs`）；`/vendor` 标注 `IsAvailableWithoutLogin = true` 解除未登录死锁 | `VendorCommand`、`SlashCommandSource` | 是 | 是（ConPTY 真机驱动：开/关/子关三态，含落盘与请求日志；`NativeTui.Host.Tests` 198 / 198） |
| `ProviderDefinitionRegistry.ReloadAsync` / `ReloadIfSupportedAsync` / `ApplyCustomVendorsAsync`、`ProviderSwitchService` 凭据回退 `auth.yml`、`JccChatSession.SetVendorAsync` 重载 | TUI 保存后即时切换、GUI 激活供应商 | 是 | 是（真机 `/vendor add` 后即列出且 `已切换供应商: hub → my-deepseek`） |
| GUI `vendors/save|test|remove|activate` RPC、`loginGuide/catalog` 扩展（自定义字段 + `customVendorEnabled` / `testConnectionEnabled`）、`DshLoginGuideUi` 自定义表单与「测试连接 / 保存并启用 / 删除」、`DshCredentialStore.RoutesAsync` 合并自定义 | `DshVendorRpcHandlers`、`DshLoginGuideCatalog`、`DshLoginGuideUi`、`DshCredentialStore` | 是 | 是（真实 `DshWebHost` HTTP 三态对比；`--dsh-smoke` PASS；真人浏览器点击见未验证项） |

## 验收证据（2026-12-28，真实入口）

### 1) 编译与测试

- `dotnet build modules/apps/cli/JoinCode.csproj`：`已成功生成。 0 个警告 0 个错误`
- `dotnet build native_gui/apps/NativeGui.Host/NativeGui.Host.csproj`：`已成功生成。 0 个警告 0 个错误`
- `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj --filter "FullyQualifiedName~VendorProfileStoreTests|FullyQualifiedName~VendorInferencesDataTests"`：`已通过! - 失败: 0，通过: 23`
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "FullyQualifiedName~VendorCommandTest|FullyQualifiedName~LoginCommandTest"`：`已通过! - 失败: 0，通过: 53`
- `dotnet test native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj`：`已通过! - 失败: 0，通过: 446`
- `dotnet test native_tui/tests/NativeTui.Host.Tests/NativeTui.Host.Tests.csproj`：`已通过! - 失败: 0，通过: 198`
- `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj`（全量）：`已通过! - 失败: 0，通过: 1567`
- `dotnet test native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj`：`已通过! - 失败: 0，通过: 70`
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj`（全量）：`失败: 1，通过: 1797`，唯一失败为既有环境依赖用例 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`——本机 3457 端口有运行中的 Hub，且其实时返回 `loggedIn=false` 与 `credentialHint`（`凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）`），`HubCredentialProbe` 据此覆盖「由本机 Hub 管理」文案；该分支与本次改动无交集，定向 `VendorCommandTest|LoginCommandTest` 53 / 53 通过

### 2) TUI 真机（`tui_drive.py` 驱动 ConPTY 真实 `jcc.exe`，隔离 `JCC_APP_DATA_FOLDER`，本地模拟供应商 `127.0.0.1:18765` 返回 `deepseek-chat`/`deepseek-reasoner`）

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

### 3) GUI 真实 WebHost 协议（临时探针 `GuiProbe` 启动真实 `DshWebHost.Start`，隔离应用数据目录，POST 真实 HTTP 路由）

| 状态 | 原样结果 |
| --- | --- |
| 总开关开 | `api/vendors/save` → `ok:true`（`已保存自定义供应商 My DeepSeek（my-deepseek）：<appdata>\vendors.yml`），`vendors.yml exists=True`；`loginGuide/catalog` → `total=8`、`customVendorEnabled=true`、`testConnectionEnabled=true`，自定义项 `{vendor: my-deepseek, protocol: openai-compatible, model: deepseek-chat, effort: high, defaultEndpoint: http://127.0.0.1:18765/v1, isCustom: true, editable: true, configured: true}`；`api/vendors/test` → `success:true, status:"ok", httpStatus:200, models:["deepseek-chat","deepseek-reasoner"], testUrl:"http://127.0.0.1:18765/v1/models"`；`api/vendors/remove` → `ok:true`；删内置预设 `openai` → `ok:false, error.code=vendors/rejected, message='openai' 是内置预设供应商，不能删除` |
| 总开关关 | `api/vendors/save` → `ok:false, error.code=vendors/disabled`，`vendors.yml exists=False`；`catalog total=7 customVendorEnabled=False testConnectionEnabled=False`；`vendors/test`、`vendors/remove` 同为 `vendors/disabled` |
| 总开 + 子开关关 | `api/vendors/save` → `ok:true`；`catalog total=8 customVendorEnabled=True testConnectionEnabled=False`；`api/vendors/test` → `ok:false, error.code=vendors/test-disabled`；`api/vendors/remove` → `ok:true` |
| 登录引导回归（默认模式） | `index.html contains loginGuide script: True`；`GET api/loginGuide/ui.js status=200 len=20095 contentType=text/javascript; charset=utf-8`；`catalog enabled:true` |

`jcc-gui.exe --dsh-smoke` 输出 `[dsh-smoke] PASS`（首页注入、待确认收件箱与 session/goals 主路径未被破坏）。

### 4) 门禁脚本

- `Verify-FeatureFlagCatalog.py`：`[OK] 开关目录通过：72 开关（多级 50 / 单级存量基线 22）/ 6 阈值 / 1201 参数 / 99 TUI 参数（分域 16 文件）`
- `Verify-DocMetadata.py --check-index`：`[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（228 个 ADR）全部对账通过`、`文书三要素门禁通过`
- `Verify-AdrNumbering.py`：`[OK] ADR 编号门禁通过：249 个 ADR，历史重号 12 组（冻结基线 12 组）`
- `Verify-JccaRegulation.py --check-layer-model`：`[OK] JCC-A 层模型: 172 个生产项目全部归层…`、`JCC-A 条例门禁通过`
- `Verify-JccaRegulation.py --check-onion-dependencies`：`[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）`
- `Verify-JccaRegulation.py --check-locks`：`[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 23 个文件 55 处（见锁基线，只减不增）`
- `Verify-JccaRegulation.py --check-state-machines`：`[OK] JCC-A 状态机登记: 19 个关键流程状态机核对通过`

## 未验证路径及原因

- GUI 自定义表单在真实浏览器/桌面窗口里的人工点击（保存并启用、测试连接、删除按钮）：当前验证了真实宿主下的脚本注入、`ui.js` 200、catalog 与 `vendors/*` 路由契约及开关二值，点击链路与视觉样式未经真人截图走查。
- `vendors/activate` 的完整引擎路径：探针进程未装配 `JccChatSession`（`Engine` 为空，路由按契约返回 `vendors/engine-not-ready`），实际切换由 TUI `/vendor add` 真机与 `JccChatSession.Settings` 单测覆盖；真实 GUI 宿主内点击启用仍属上一条未走查范围。
- TUI `/vendor add` 的纯交互问答路径（不带位置参数逐项输入）与密码框输入未在真机驱动中走；本次真机用位置参数 + 末尾 API Key，`VendorCommandTest` 覆盖校验与开关分支。
- 连接测试未请求真实公网供应商（避免外部副作用与真实密钥），使用本机模拟 HTTP 服务验证成功/失败分类与鉴权头；真实公网 TLS 链路按各供应商实际端点实现，未做联网冒烟。
