# ADR 0197: 内置供应商预设打底 + settings.yml 覆盖（让 `/login` 在干净机器上可用）

- 状态：accepted
- 日期：2026-12-08
- 关联：supersede ADR 0004 中「未注册模型直接报错要求先编辑 settings.json」的**首跑**部分 · 延续 ADR 0063（端点集中）· 延续 ADR 0170（供应商切换唯一入口 `IProviderSwitchService`）· 落地依据 ADR 0149（jcc 裸启动即 TUI）

## 背景与问题

用户手册要成立，第一步必须是 `jcc` → `/login deepseek` → 贴 key → 能用。真实代码把这条路堵死了：

| 事实 | 位置 | 后果 |
|------|------|------|
| 供应商定义注册表**只**从 settings.yml 的 `vendor` 节点构建 | `modules/guard/guard_configuration/core/providers/shared/ProviderDefinitionRegistry.cs:85-92` | 节点缺失 → 空注册表 |
| 首跑自动生成的 settings.yml **每个键都是注释**，且写着"由 Hub 服务端管理，客户端不需手动配置" | `modules/apps/engine/builder/EngineConfigInitializer.cs:35-57` | 空注册表是**默认状态** |
| `/login` 在注册表为空时直接拒绝并让用户去改 settings.yml | `modules/composition/slash/guard/auth/LoginCommand.cs:38-42` | 唯一的傻瓜入口自我关闭 |
| OpenAI 兼容供应商 `DefaultEndpoint => null`，`GetBaseUrl` 回退到 `api.openai.com` | `OpenAiCompatibleProviderDefinition.cs:41,50-52` | 配了 deepseek 却没写 endpoint 时，请求**静默打到 OpenAI**，表现为 401 |
| `VendorKind` 有 9 个值，`vendor_inferences.yml` 只有 6 个 | `resources/guard/vendor_inferences.yml` | `JCC_VENDOR=zhipu` 拿不到 key 环境变量名 |
| 模型 ID 无代码兜底（设计如此） | `DefaultModelCatalog.cs:12` `FallbackModel = ""` | 不改本决策：`AutoFetchModels=true` 会在启动后用 `/models` 填充（`ModelFetchStartupService.cs:41`） |

即：**缺的不是模型表，是"供应商本身存在 + 它的端点"**。

## 决策

1. **`resources/guard/vendor_inferences.yml` 升格为供应商唯一内置预设源**，每个 vendor 增加可选键 `default_endpoint`。已核实的才写：`openai` / `anthropic` / `deepseek` / `zhipu`；未核实的（`sensenova` / `agnes` / `bedrock` / `jev`）**留空**，继续走 settings.yml + `JCC_ENDPOINT`，禁止凭猜测填 URL。
2. **`ProviderDefinitionRegistry` 改为两段构建**：先用 `VendorInferencesData` 里出现的 vendor 播种内置定义，再用 settings.yml 的 `vendor` 节点按名覆盖。语义从「配置大于内置（内置为空）」变为「**内置打底 + 配置覆盖**」，用户自定义 vendor（含 `protocol` 变体）仍然赢。
3. **`VendorInference` 增加 `DefaultEndpoint` 字段**（record struct 末位可选参数），解析层容许缺省；缺省语义 = 保持现状（null）。
4. **`OpenAiCompatibleProviderDefinition` / `AnthropicCompatibleProviderDefinition` 接受预设端点**，`DefaultEndpoint` 返回它。`GetBaseUrl` 的 `JccEndpoints.OpenAiApiBase` 兜底**保留但仅作为无预设供应商的最后防线**，因为 `SettingsMapper.cs:175` 已经把 `DefaultEndpoint` 写进 `ProviderConfig.Endpoint`，正常链路不会走到该兜底。
5. **Azure 维持特例**（endpoint 必须来自 `AZURE_OPENAI_ENDPOINT`，无内置值）。
6. **端点值不进 C# 常量**：`JccEndpoints` 只留基础设施地址（ADR 0063 原文即"业务地址走配置驱动"），供应商端点归 yml。

## 替代方案

1. **在 `JccEndpoints` 加供应商端点常量** — 放弃。ADR 0063 明确业务地址走配置；写进常量会让新增供应商必须改代码重编译。
2. **首跑 settings.yml 模板写入未注释的 vendor 块** — 放弃。模板一旦有真值就成了第二份真相，用户改坏后无法与"出厂默认"区分；且模板是文本、注册表读结构化节点，两处漂移已在 `auth.json`/`auth.yml` 上发生过一次。
3. **`/login` 绕过注册表直接问 key** — 放弃。`IProviderSwitchService` 是供应商切换唯一入口（ADR 0170），开第二条写入路径会把 TASK150/TASK151 修好的"六项一次写齐"再打断。
4. **全部 9 个 vendor 都填默认端点** — 放弃。未核实的 URL 会静默打错地方，比"报错要求配 endpoint"更坏。

## 后果

- 正面：`jcc` → `/login deepseek` → 直接可用；手册第 2 步从"编辑 YAML + 导出环境变量"降为一条命令；未注册 vendor 不再静默走 OpenAI 端点。
- 负面：新增供应商需要在 `vendor_inferences.yml` 补条目（但**不需要改代码**，符合"配置大于代码"）；内置预设让 `GetRegisteredProviders()` 返回 6-7 项，未登录供应商也会出现在选择器里（视为特性：可见即可配）。
- 中性：`vendor_inferences.yml` 现在同时承载协议、key 环境变量、端点三件事，是供应商事实的单点；`ProviderEnvVar` 枚举仍是 key 名的唯一数据源（解析时校验）。
- 验证：见 TASK185 验收表 —— 干净 `~/.jcc` 下 `/login deepseek` 必须进入 key 输入提示而非"未配置任何 AI 服务供应商"。
