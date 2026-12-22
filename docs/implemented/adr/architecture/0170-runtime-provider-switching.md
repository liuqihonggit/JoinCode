# ADR 0170 — 运行期供应商切换：配置原地写 + 路由型 QueryService 按指纹重建

> 根因：TASK150 把「切模型对后续回合生效」修成了一处原地写回：FastModeService.SetPrimaryModel 直接改装配期交给内核的那个 ProviderConfig 实例，四个 QueryService 每轮读它的 ModelId。
> 触发条件：涉及「运行期供应商切换：配置原地写 + 路由型 QueryService 按指纹重建」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-11-28 决策并实现）
- 日期：2026-11-28
- 关联：TASK050（DI 期按 ProtocolKind 选 QueryService）、TASK150（模型切换已生效，供应商只生效一半）、
  TASK151（本决策落地）

## 背景

TASK150 把「切模型对后续回合生效」修成了**一处原地写回**：`FastModeService.SetPrimaryModel` 直接改
装配期交给内核的那个 `ProviderConfig` 实例，四个 QueryService 每轮读它的 `ModelId`。

同一件事在**供应商**维度上只有一半成立：`/vendor anthropic` 之后 `Vendor` / `ModelId` 已改，
但 `Protocol` / `Endpoint` / `Definition` 仍是启动时那份，请求带着新供应商的模型名打到旧供应商的端点。
真实 API 回 `model not found`，比「没生效」更像故障。

原因是结构性而不是遗漏：

| 事实 | 位置 | 含义 |
|------|------|------|
| `IQueryService` 在 **DI 解析期一次性**构造，实现按 `providerConfig.ProtocolKind` 选定 | `modules/llm/core/dependency_injection/ServiceRegistration.cs` `CreateQueryService` | 「用哪个协议实现」是**启动决策**，不是一个字段 |
| `IQueryService` 实现有 12 个（含 Azure/Agnes/Jev/Responses/Pipe/Fallback 装饰器） | `modules/llm/**` | 换协议必须换实例，改配置改不出来 |
| `ProviderConfig.Protocol` / `Endpoint` / `Definition` 是 `init`-only | `ProviderConfig.cs:20/35/65` | 原地写也写不进去 |
| `Definition` 由 `ConfigLoader` 加载时注入，`QueryServiceBase` 缺它直接抛 | `QueryServiceBase.cs:46` | 运行期必须能重新解析出目标供应商的定义 |

## 决策

1. **配置原地写，不换对象。** `ProviderConfig.Protocol` / `Endpoint` / `Definition` 由 `init` 改为
   `get; set;`，与 `Vendor` / `ApiKey` / `ModelId` 同一口径。换整个 `ProviderConfig` 实例的代价是
   「所有持引用者同时过期」—— `FastModeService` 在构造期就缓存了这个实例（TASK150 的写回目标），
   `WorkflowConfig.Provider` 本身又是 `init`，换对象等于把已修好的模型切换再打断一次。
   原地写保持「一次装配、处处同一实例」这条既有契约。

2. **切协议 = 按指纹重建实现，不动消费者。** 新增 `ProviderRoutingQueryService`（`IQueryService` 装饰器）
   作为**真实实现的外层**：每次调用按 `(Vendor, Protocol, Endpoint, ApiKey, Definition 引用)` 算指纹，
   指纹变化才用同一份 `ProviderConfig` 走 `QueryServiceFactory` 重建内层，否则复用。
   17 处构造函数注入拿到的仍是同一个 `IQueryService` 引用，无需重建任何消费者。

3. **路由放在 fallback 装饰器内层。** 注册顺序为
   `BufferedStreamingDecorator(StreamingFallbackDecorator(ProviderRoutingQueryService(真实实现)))`：
   fallback 保持一层（它关心的是「流式失败转缓冲」，与供应商无关），重建的只是最里面的真实现。

4. **pipe 模式不路由。** `AddKernelWithPlugins(providerConfig, pipeEndpoint)` 走
   `AddPipeQueryService` 分支（Hub/管道形态，请求由外部进程执行），保持原有 `PipeQueryService` 装配，
   不套路由层 —— 那里没有「协议」这个概念可切。

5. **切换的唯一入口 = `IProviderSwitchService`。** `/vendor`（命令链）与 TUI 供应商选择器
   （`VendorPickerAssembly.ApplyVendor`）都调它，一次性把
   `Vendor / Protocol / Endpoint / Definition / ModelId / ApiKey` 六项按 `IProviderDefinition`
   与现有环境变量覆盖口径写齐，并处理 fast mode 关闭与主模型跟随。
   两个入口各写一半的历史就此结束（此前它们都只改 `Vendor` + `ModelId`）。

6. **环境变量覆盖优先于定义默认值。** `JCC_PROTOCOL` / `JCC_ENDPOINT` 显式设置时切换**保留**当前值，
   只改供应商与定义 —— 与 `SettingsMapper` 的「环境变量 > 设置 > 定义默认」优先级一致；
   否则会把开发者显式钉死的端点（本地 mock、企业网关）悄悄改回官方地址。

7. **端点属于用户意图，定义默认值只是兜底（TASK157 补）。** 决策 6 只覆盖了「环境变量钉住」这一支，
   漏了另一半：用户把端点写在 `settings.json` 的 `vendor.<名称>.endpoint` 里时，切换**必须跟随那个值**。
   `ApplyEndpoint` 现在是四级优先：

   | 优先级 | 来源 | 语义 |
   |--------|------|------|
   | 1（最高） | `JCC_ENDPOINT` | 开发者/探针的显式覆盖，切换不覆盖（决策 6） |
   | 2 | `settings.json` 的 `vendor.<名称>.endpoint` | **用户意图**：企业网关、区域代理、本地 mock |
   | 3 | `IProviderDefinition.DefaultEndpoint` | 用户没配过时的内置兜底（openai/anthropic 都是 `null`） |
   | 4（最低） | 协议内置官方地址 | 端点 `null` 时由 QueryService 决定 |

   数据来源是新的窄契约 `IProviderEndpointSource`（配置层）与 `SettingsEndpointSource`（装配层）：
   它走 `SettingsLoader.LoadAllSourcesAsync` —— 与 `ConfigLoader` 启动时喂给 `SettingsMapper` 的
   **同一条合并链**（User → Project → Local → Flag → Policy + `providers_llm/` 子文件），不是第二套解析。
   为什么不复用 `IProviderDefinitionRegistry`：注册表只留**定义**，把用户配置值塞进
   `DefaultEndpoint` 会让「用户配的」与「内置默认」两个概念不可区分 —— 而验收判据 2 恰恰要求
   配置缺失时能落到定义默认值。

   诚实边界：Hub 模式下供应商注册表是空的（`/vendor` 回「未知供应商」），本决策只在直接连接模式
   （`JCC_ALLOW_DIRECT_FALLBACK=1` 且 Hub 不可用，或 `JCC_ENDPOINT` 显式指定）下有实际意义。

## 备选方案（放弃）

- **换 `ProviderConfig` 实例（`config with { Provider = ... }`）**：最直觉，但 `FastModeService` 缓存了旧实例、
  其他持引用者也各有一份快照；要么给每个消费者加「重新取配置」的钩子，要么接受部分消费者读到旧值。
  TASK150 已经证明这条路在本仓是坑（三处都踩过）。
- **给 `IQueryService` 加 `Reconfigure(ProviderConfig)` 方法，12 个实现各写一遍**：协议无关的状态
  （HttpClient、认证头、端点）本来就在构造期定死，等于要求每个实现都支持热重置，改动面 12 倍且易漏。
- **重建整个 DI 容器 / 重开会话**：用户语义是「本会话换供应商」，重开会话会丢上下文；
  基准侧也是在同一会话内切换。

## 影响

- 契约：`ProviderConfig` 三个属性由 `init` 放宽为 `set`（写点集中在 `IProviderSwitchService` 一处）；
  新增 `IProviderSwitchService` 与 `ProviderRoutingQueryService`。
  端点语义（决策 7）另加窄契约 `IProviderEndpointSource` + 实现 `SettingsEndpointSource`，
  注册在 `AddConfigurationServices`（与 `IProviderDefinitionRegistry` 同一处装配）。
- 装配：`AddKernelWithPlugins`（无 pipe 分支）注册路由层；pipe 分支不变。
- 消费者：17 处 `IQueryService` 注入零改动；`FastModeService` 写回目标仍是同一实例。
- 观测：重建发生时打一条 `Diag` 生命周期日志（供应商/协议/是否换端点），便于「切了没生效」类问题定位。
- 风险：指纹含 `ApiKey`，GUI 模型页保存密钥会触发一次重建（本就是期望行为：密钥在构造期参与认证头）。

## 验收

见 TASK151 §4：两条 mock 服务端 + 指纹计数单测 + pipe 不路由单测 + 缺能力可归因。
