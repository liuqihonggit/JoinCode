# 0255. 自定义供应商档案（vendors.yml）与 TUI/GUI 共享存储

> 根因：内置供应商预设（ADR 0197）只覆盖 `vendor_inferences.yml` 中固定的几家，接入自建或小众供应商只能手改 `settings.yml` 的 `vendor` 节点与 `providers_llm` 子文件；GUI 模型页也没有新增供应商入口，且 TUI 的 `/vendor` 原被登录门拦截（未登录时无法先配置自己的供应商）。若 TUI 与 GUI 各自实现校验、落盘与连接测试，两端规则会漂移成两套供应商口径。
> 触发条件：涉及新增/编辑/删除/测试自定义供应商（协议、接入点、模型、思考深度、API Key）、供应商定义 YAML 的读写与投影、TUI `/vendor` 与 GUI `vendors/*` / `loginGuide/*` 供应商面板、`CustomVendor` 与 `CustomVendorTestConnection` 开关时适用；内置预设清单本身的增删仍按 ADR 0197，登录引导文案与注册网址见 TASK377。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：accepted（2026-12-28）
- 关联：[ADR 0197](0197-builtin-vendor-presets-with-settings-override.md) · [ADR 0170](0170-runtime-provider-switching.md) · [ADR 0176](../state_machine_serialization/0176-guard-config-yaml-migration.md) · [ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [TASK377](../../task/TASK377-供应商登录引导与自定义供应商档案连接测试落地.md)

## 1. 决策

### D1 统一档案形状：预设与自定义只差登录引导字段

内置预设与用户自定义共用 `VendorProfile`（`Guard.Configuration/core/vendors/VendorProfile.cs`），全部业务字段均为字符串，预设只多出面向用户的登录引导信息。

| 字段 | 预设来源 `resources/guard/vendor_inferences.yml` | 自定义来源 `~/.jcc/vendors.yml` |
|---|---|---|
| `vendor` | yml 键 | yml 键：小写字母开头、仅小写字母/数字/下划线/连字符、≤48、非命令保留字、非内置预设名 |
| `display_name` | 预设必填（`VendorInferencesData` 校验） | 可选，缺省取 `vendor` |
| `protocol` | 预设必填 | 必填，归一为 `openai-compatible` / `anthropic` / `azure` / `responses`（接受 `openai`/`claude` 等简写）；`hub` 为 Hub 托管保留值，不允许自定义 |
| `endpoint` | `default_endpoint`（可空，需自备） | 必填，须为 http(s) 绝对地址且不含空白 |
| `model` / `effort` | 由模型目录提供 | `model` 必填且不含空白；`effort` 留空为 `auto`（`low`/`medium`/`high`/`max`/`auto`） |
| `api_key_env_var` | `api_key_env_var` | 可空；缺省由标识派生 `{VENDOR}_API_KEY`；自填须为合法环境变量名 |
| `models_endpoint` | — | 可选，仅允许相对路径（如 `models`、`v1/models`） |
| `signup_url` / `endpoint_hint` | 预设登录引导字段 | 可选保留，供 GUI/TUI 展示 |

- 校验与规范化集中在 `VendorProfileRules`，失败抛 `VendorValidationException`，消息直接面向用户（含可选值与示例），调用方不拼二次报错。
- `VendorProfileStore.LoadCatalogAsync` 产出 `VendorProfileCatalog`：预设在前、自定义在后，按名大小写不敏感查找；单条自定义非法时跳过并记 Warning，不拖垮整个目录。

### D2 两个 YAML 文件，各为唯一真相

- 预设：`resources/guard/vendor_inferences.yml`（仓库资源，随版本发布，不写入用户数据）。
- 自定义：`~/.jcc/vendors.yml`（`version: 1` + `vendors: { 名称: { ...snake_case 字段 } }`），经 `ConfigFileFormat` + `RelaxedJsonSerializer` 读取（兼容旧 `.json` 迁移路径），写回为 YAML。
- 自定义定义不写入 `settings.yml`：`VendorProfileStore.MergeCustomVendorsAsync` 在 `SettingsLoader` 各加载入口把自定义档案作为**最低优先级**投影进 `SettingsJson.Vendor`，因此 `settings.yml` 内联的 `vendor.<name>.*` 与 `providers_llm/<name>/config.yml` 仍按 ADR 0197 的覆盖语义生效；`ProviderDefinitionRegistry` 同步认识新增定义（`ApplyCustomVendorsAsync` / `ReloadAsync` / 静态 `ReloadIfSupportedAsync`）。
- API Key 不落 `vendors.yml`：保存时写共享 `auth.yml`（DPAPI 加密，`ConfigLoader.SaveApiKeyToJccAsync`），读取时环境变量优先、其次 `auth.yml`（`ResolveApiKeyAsync`）。`RemoveCustomAsync` 同时删除定义与 `auth.yml` 凭据；内置预设拒绝删除。
- `ProviderSwitchService` 在环境变量缺失时回退读取 `auth.yml` 存储凭据（构造函数新增可选 `IFileSystem?`），避免「保存成功但切过去 401」。

### D3 共享实现位于 L1 `Guard.Configuration`

| 文件 | 职责 |
|---|---|
| `core/vendors/VendorProfile.cs` | `VendorProfile`、`VendorProfileInput`、`VendorsFile`/`VendorProfileEntry`、`VendorProfileCatalog`、`VendorValidationException`、`DescribeEndpointOverride`（当前接入点与手改位置：自定义 → `vendors.yml` 的 `vendors.<name>.endpoint`；预设 → `settings.yml` 的 `vendor.<name>.endpoint` / `JCC_ENDPOINT` / `providers_llm/<name>/config.yml`） |
| `core/vendors/VendorProfileStore.cs` | `VendorProfileRules`（校验/归一/派生）与 `VendorProfileStore`（目录加载、保存、移除、凭据解析、最低优先级投影） |
| `core/vendors/VendorConnectionTester.cs` | 连接测试：按协议构造模型列表 URL（OpenAI 兼容 / Anthropic / Azure）与鉴权头，分类 `ok` / `invalid_request` / `missing_api_key` / `unauthorized` / `forbidden` / `not_found` / `rate_limited` / `http_error` / `timeout` / `network_error`，返回模型列表、请求地址与耗时 |

- 禁止在 Slash（TUI 命令）、GUI WebHost 或面板脚本里另写校验、落盘、URL 拼接或状态分类；这些层只做参数编排、调用共享层、展示结果。
- TUI 消费：`VendorCommand.Custom.cs`（`/vendor add|test|remove`）、`VendorCommand.cs`（`/vendor list` 合并目录并标注「自定义 · 协议 · 接入点 · 模型 · 思考深度」与 `← 当前`）。
- GUI 消费：`DshVendorRpcHandlers`（`vendors/save|test|remove|activate`）、`DshLoginGuideCatalog`（目录扩展字段、保存/移除/连接测试委托共享层）、`DshCredentialStore.RoutesAsync`（合并自定义供应商）。面板脚本 `DshLoginGuideUi` 只调用这些 RPC。

### D4 开关与参数

| key | env | 默认 | 父开关 | 行为 |
|---|---|---|---|---|
| `CustomVendor` | `JCC_CUSTOM_VENDOR` | true | — | 总开关。关闭：TUI `/vendor add|test|remove` 只输出「自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false）」且不写文件；`/vendor list` 不展示自定义提示；GUI `vendors/*` 返回 `vendors/disabled`，catalog 提供 `customVendorEnabled=false` 后隐藏新增/编辑入口 |
| `CustomVendorTestConnection` | `JCC_CUSTOM_VENDOR_TEST` | true | `CustomVendor` | 连接测试子开关。关闭：保存仍可用；TUI `/vendor test` 输出「连接测试已关闭（开关 JCC_CUSTOM_VENDOR_TEST=false）：配置已保存，不发起探测」；GUI `vendors/test` 返回 `vendors/test-disabled`，catalog `testConnectionEnabled=false`；不发起任何网络请求 |

- 连接测试超时走参数目录 `VendorConnectionTester.TimeoutMs`（`resources/config/feature_flags/params-guard.yaml`，`type: long`，默认 `10000` 毫秒，env `JCC_PARAM_VENDOR_CONNECTION_TESTER_TIMEOUT_MS`）；禁止硬编码时长字面量（`Verify-FeatureFlagCatalog.py` 门禁）。
- 开关读取统一经 `JccFeatureFlags.CustomVendorEnabled` / `CustomVendorTestConnectionEnabled`（每次读环境变量）。

### D5 入口与体验

- **TUI**：`/vendor` 标注 `IsAvailableWithoutLogin = true`（未登录用户正是要先配自定义供应商的人）；`/vendor add <名称> <协议> <接入点> <模型> [思考深度] [API Key]` 支持位置参数与逐项交互输入，API Key 支持明文、`env:变量名` 引用或 `-`/缺省走密码框；保存后立即激活并输出接入点与手改位置、下一步提示。`/vendor test [名称]` 缺省当前供应商，成功列出发现的模型，失败按状态给出重填 Key 或改 `vendors.yml` endpoint 的指引。`/vendor remove <名称>` 删除定义与凭据，当前会话仍指向它时提示切换。
- **GUI**：`loginGuide/catalog` 增加 `isCustom` / `editable` / 协议 / 模型 / 思考深度字段与顶层 `customVendorEnabled` / `testConnectionEnabled`；新增 `vendors/save|test|remove|activate` 路由（错误码 `vendors/disabled` / `vendors/rejected` / `vendors/not-found` / `vendors/test-disabled` / `vendors/engine-not-ready` / `vendors/activate-failed`）；面板右侧提供自定义供应商表单（名称/协议/接入点/模型/思考深度/API Key）、「测试连接」按钮、保存并启用与删除；`vendors/activate` 走 `IJccChatSession.SetVendorAsync` + `SetModelAsync` + `SetEffortLevelAsync` 并刷新模型目录投影。面板脚本仍随 `LoginGuide` 总开关注入（关闭时现有登录引导与自定义入口一并回退）。

### D6 验收

- 四列验收表（基建实现 / 消费点 / 已实现 / 已验收）与真机原样输出见 [TASK377](../../task/TASK377-供应商登录引导与自定义供应商档案连接测试落地.md)。
- 带开关的行为按 ADR 0243 D2 做「关 → 开」同输入真机对比：TUI 以 ConPTY 驱动器跑真实 `jcc.exe`（隔离 `JCC_APP_DATA_FOLDER`，模拟供应商为本机 HTTP 服务），GUI 以真实 `DshWebHost` 起 HTTP 并 POST 实际路由；子开关 `JCC_CUSTOM_VENDOR_TEST` 单独做二值对比。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 把自定义供应商写进 `vendor_inferences.yml` | 仓库资源随版本发布，升级会覆盖用户修改，且把预设与用户数据两种真相混在一个文件 |
| 每个供应商一个独立 yml 文件 | 单文件 `vendors:` 映射与预设 `vendor_inferences.yml` 同构，可直接复用同一解析/序列化/校验；独立文件要另做目录枚举、重名冲突与删除清理 |
| 把自定义定义直接写进 `settings.yml` 的 `vendor` 节点 | 该节点是用户手改与配置覆盖层，写入后无法区分来源且会与「配置优先于定义默认值」语义打架；改为最低优先级投影既能被覆盖，又保留定义单一真相 |
| API Key 明写在 `vendors.yml` | 明文落盘；统一走 `auth.yml` DPAPI 加密并保持环境变量优先 |
| TUI 与 GUI 各写一套校验/落盘/探测 | 两端规则漂移（同样的输入一个端口接受另一个拒绝）；共享 L1 实现后测试与运行只维护一套规则 |
| `/vendor` 保持登录后才可用 | 未登录用户正是要配置自己供应商的人，形成「先登录才能配供应商、配了才能登录」的死循环 |

## 3. 后果

- 正面：新增一个自定义供应商只需改 `~/.jcc/vendors.yml`（或 TUI/GUI 各一个入口），TUI、GUI 与注册表/模型目录同源；连接测试协议归一，超时可调；两级开关与失败提示可回退。
- 负面：自定义供应商与预设共享 `VendorProfile`，预设多出的登录引导字段在自定义中为空占位；`vendors.yml` 损坏时整文件读取失败（提示修正 YAML），只对单条非法条目跳过；连接测试发起真实网络请求，默认受 `VendorConnectionTester.TimeoutMs` 限制。
- 中性：`settings.yml`、`provider_llm/<name>/config.yml` 与 `auth.yml` 的既有格式与优先级不变；内置预设清单与登录引导文案不因本决策改变。
