# 模块地图

> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。

> 数据源：`modules/*/README.md` 标题（定位）+ 各 `*.csproj` 的 `<Description>` / `<OutputType>` / `<ProjectReference>`（依赖域）+ `resources/config/feature_flags/params-*.yaml`（参数目录）。
> 共 **18 个域 / 239 个工程**；改 csproj/目录结构后重跑 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py`。
> 找代码：先按域定位责任，再按工程表的 `<Description>` 下钻；域内完整项目清单见对应 `README.md`。

## 域总览

| 域 | 定位 | 工程数（生产 / 测试） | 可执行入口 | 依赖域 | 参数目录 |
|---|---|---|---|---|---|
| [`abstractions`](#domain-abstractions) | 抽象接口+基础设施+异步原语 | 51（47 / 4） | — | `collections`、`generators`、`llm` | [params-abstractions.yaml](../../resources/config/feature_flags/params-abstractions.yaml)（310 项） |
| [`apps`](#domain-apps) | 应用入口(CLI+GUI+TUI+SDK) | 5（5 / 0） | `JoinCode`、`JccUpdate` | `abstractions`、`cognition`、`composition`、`generators`、`guard`、`llm`、`mcp`、`native_tui`、`perception`、`persistence`、`plugins`、`services`、`storage`、`tools` | [params-apps.yaml](../../resources/config/feature_flags/params-apps.yaml)（87 项） |
| [`async_primitives`](#domain-async_primitives) | 传输实现层 | 2（1 / 1） | — | `abstractions` | [params-async_primitives.yaml](../../resources/config/feature_flags/params-async_primitives.yaml)（71 项） |
| [`cognition`](#domain-cognition) | 认知核心(提示词+大脑+工具手) | 28（20 / 8） | — | `abstractions`、`generators`、`guard`、`mcp`、`services`、`storage`、`tools` | [params-cognition.yaml](../../resources/config/feature_flags/params-cognition.yaml)（224 项） |
| [`collections`](#domain-collections) | 纯数据结构功能域 | 2（1 / 1） | — | — | — |
| [`composition`](#domain-composition) | 应用组合(组合+斜杠+管道) | 5（3 / 2） | — | `abstractions`、`cognition`、`generators`、`guard`、`llm`、`mcp`、`perception`、`persistence`、`plugins`、`services`、`storage` | [params-composition.yaml](../../resources/config/feature_flags/params-composition.yaml)（41 项） |
| [`generators`](#domain-generators) | 源码生成器集合 | 23（20 / 3） | — | `abstractions` | — |
| [`guard`](#domain-guard) | 安全守卫 | 13（9 / 4） | — | `abstractions`、`collections`、`generators`、`plugins`、`tools` | [params-guard.yaml](../../resources/config/feature_flags/params-guard.yaml)（72 项） |
| [`llm`](#domain-llm) | LLM引擎+Agent+推理 | 25（21 / 4） | — | `abstractions`、`cognition`、`generators`、`mcp`、`plugins` | [params-llm.yaml](../../resources/config/feature_flags/params-llm.yaml)（73 项） |
| [`mcp`](#domain-mcp) | MCP协议+工具分发 | 7（5 / 2） | — | `abstractions`、`async_primitives`、`cognition`、`generators`、`guard`、`llm`、`persistence`、`plugins`、`storage`、`tools` | [params-mcp.yaml](../../resources/config/feature_flags/params-mcp.yaml)（55 项） |
| [`perception`](#domain-perception) | 感知+索引 | 8（3 / 5） | — | `abstractions`、`collections`、`generators`、`persistence`、`plugins`、`storage`、`tools` | [params-perception.yaml](../../resources/config/feature_flags/params-perception.yaml)（17 项） |
| [`persistence`](#domain-persistence) | LSM树持久化 | 2（2 / 0） | — | `abstractions` | — |
| [`plugins`](#domain-plugins) | 插件系统 | 3（2 / 1） | — | `abstractions`、`generators` | [params-plugins.yaml](../../resources/config/feature_flags/params-plugins.yaml)（9 项） |
| [`services`](#domain-services) | 服务层(桥接+浏览器+梦境+更新+沙箱) | 13（8 / 5） | `Hub`、`PerceptionDaemon`、`SandboxSatellite` | `abstractions`、`async_primitives`、`generators`、`guard`、`llm`、`plugins`、`storage` | [params-services.yaml](../../resources/config/feature_flags/params-services.yaml)（94 项） |
| [`storage`](#domain-storage) | 存储+调度+下载 | 10（5 / 5） | — | `abstractions`、`composition`、`generators`、`guard`、`llm`、`mcp`、`persistence`、`tools` | [params-storage.yaml](../../resources/config/feature_flags/params-storage.yaml)（52 项） |
| [`tools`](#domain-tools) | 辅助/非交付工具 | 28（23 / 5） | `CtorScanner`、`gh`、`OnnxEmbeddingVerify`、`rg`、`SimdVectorVerify` | `abstractions`、`cognition`、`generators`、`guard`、`mcp`、`perception`、`persistence`、`storage` | [params-tools.yaml](../../resources/config/feature_flags/params-tools.yaml)（90 项） |
| [`native_tui`](#domain-native_tui) | 原生终端界面（TUI） | 10（5 / 5） | — | — | — |
| [`native_gui`](#domain-native_gui) | 原生桌面界面（GUI） | 4（2 / 2） | `NativeGui.Host` | `abstractions`、`apps`、`composition`、`generators`、`guard`、`storage` | [params-native_gui.yaml](../../resources/config/feature_flags/params-native_gui.yaml)（31 项） |

## 说明

- **定位**取自域 README 首行标题；`modules/*/README.md` 的项目表由 `Update-ModuleReadme.ps1` 维护。
- **依赖域**由本域所有 csproj 的 `ProjectReference` 反推（去重、不含自身）；域内依赖不列出。
- **参数目录**按域同名分域文件统计；全局 flags/thresholds 与域全表见 [`params.md`](params.md)。
- 相关组织层页面：[`params.md`](params.md) · [`errors.md`](errors.md) · [`gates.md`](gates.md) · [`pipelines.md`](pipelines.md) · [`env-vars.md`](env-vars.md)。

<a id="domain-abstractions"></a>

## abstractions

- **定位**：抽象接口+基础设施+异步原语
- **可执行入口**：—
- **依赖域**：`collections`、`generators`、`llm`
- **参数目录**：[params-abstractions.yaml](../../resources/config/feature_flags/params-abstractions.yaml)（310 项）
- **项目清单**：[`modules/abstractions/README.md`](../../modules/abstractions/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Abstractions`](../../abstractions/abstractions/Abstractions.csproj) | 库 | JoinCode 抽象层 — 纯接口 + DTO + 管道契约 + 特性标记，零实现代码 |
| [`Abstractions.Configuration`](../../abstractions/abstractions_configuration/Abstractions.Configuration.csproj) | 库 | JoinCode 抽象配置层 — WorkflowConfig/ModelCatalog/ActorSettings/Settings 校验，零 abs_core 依赖 |
| [`Abstractions.Entity`](../../abstractions/abstractions_entity/Abstractions.Entity.csproj) | 库 | JoinCode 抽象实体层 — Entity 基类 + SessionRouter + ObjectId 系统 |
| [`Abstractions.Interfaces`](../../abstractions/abstractions_interfaces/Abstractions.Interfaces.csproj) | 库 | JoinCode 抽象接口层 — 纯接口定义 + 管道契约 + 特性标记 |
| [`Abstractions.Models`](../../abstractions/abstractions_models/Abstractions.Models.csproj) | 库 | JoinCode 抽象数据模型层 — 纯 DTO/record/enum，零接口定义 |
| [`Abstractions.Primitives.Attributes`](../../abstractions/abstractions_primitives_attributes/Abstractions.Primitives.Attributes.csproj) | 库 | JoinCode 抽象特性层 — Attribute 类定义（RegisterOptions/ToolPrompt/McpTool 等） |
| [`Abstractions.Primitives.Clock`](../../abstractions/abstractions_primitives_clock/Abstractions.Primitives.Clock.csproj) | 库 | JoinCode 抽象时钟服务 — IClockService + SystemClockService |
| [`Abstractions.Primitives.Collections`](../../abstractions/abstractions_primitives_collections/Abstractions.Primitives.Collections.csproj) | 库 | JoinCode 抽象集合扩展 — DictionaryView |
| [`Abstractions.Primitives.Commands`](../../abstractions/abstractions_primitives_commands/Abstractions.Primitives.Commands.csproj) | 库 | JoinCode 抽象命令层 — Slash 命令定义/ChatCommands 等 |
| [`Abstractions.Primitives.Config`](../../abstractions/abstractions_primitives_config/Abstractions.Primitives.Config.csproj) | 库 | JoinCode 抽象配置根接口 — IConfigRoot/IConfigLayer/IConfigSection/IProjectLocator |
| [`Abstractions.Primitives.Configuration`](../../abstractions/abstractions_primitives_configuration/Abstractions.Primitives.Configuration.csproj) | 库 | JoinCode 抽象配置层 — AppData/WorkflowConstants/LLM/Providers/Settings/Execution |
| [`Abstractions.Primitives.Exceptions`](../../abstractions/abstractions_primitives_exceptions/Abstractions.Primitives.Exceptions.csproj) | 库 | JoinCode 抽象异常定义 — ErrorCode/CodeExecutionResult |
| [`Abstractions.Primitives.Execution`](../../abstractions/abstractions_primitives_execution/Abstractions.Primitives.Execution.csproj) | 库 | JoinCode 抽象执行上下文 — ExecutionContext |
| [`Abstractions.Primitives.Http`](../../abstractions/abstractions_primitives_http/Abstractions.Primitives.Http.csproj) | 库 | JoinCode 抽象 HTTP 客户端接口 — IHttpClientProvider/IResilientHttpClientProvider/HttpClientRef/SocketsHttpHandlerFactory |
| [`Abstractions.Primitives.Interfaces`](../../abstractions/abstractions_primitives_interfaces/Abstractions.Primitives.Interfaces.csproj) | 库 | JoinCode 抽象接口层 — 服务接口/缓存接口/状态接口等 |
| [`Abstractions.Primitives.Localization`](../../abstractions/abstractions_primitives_localization/Abstractions.Primitives.Localization.csproj) | 库 | JoinCode 抽象本地化 — L/StringKey 国际化键值 |
| [`Abstractions.Primitives.Models`](../../abstractions/abstractions_primitives_models/Abstractions.Primitives.Models.csproj) | 库 | JoinCode 抽象模型层 — Agent/Chat/Code/System/Telemetry/Goal/Plan 等领域模型 |
| [`Abstractions.Primitives.Pipeline`](../../abstractions/abstractions_primitives_pipeline/Abstractions.Primitives.Pipeline.csproj) | 库 | JoinCode 抽象管道层 — 中间件管道/钩子管道/会话钩子等 |
| [`Abstractions.Primitives.Security`](../../abstractions/abstractions_primitives_security/Abstractions.Primitives.Security.csproj) | 库 | JoinCode 抽象安全枚举 — PermissionMode/PermissionBehavior |
| [`Abstractions.Primitives.Shared`](../../abstractions/abstractions_primitives_shared/Abstractions.Primitives.Shared.csproj) | 库 | JoinCode 抽象共享类型 — 跨模块共享的枚举/常量/接口，打破 Primitives 三角循环依赖 |
| [`Abstractions.Primitives.Shell`](../../abstractions/abstractions_primitives_shell/Abstractions.Primitives.Shell.csproj) | 库 | JoinCode 抽象 Shell 接口 — IShellToolGateService/IShellProcessWatchdog/ShellPermissionCheckResult/PathCommand |
| [`Abstractions.Primitives.Tools`](../../abstractions/abstractions_primitives_tools/Abstractions.Primitives.Tools.csproj) | 库 | JoinCode 抽象工具 Schema + CLI 节点契约与 YAML 基础工具清单 |
| [`Abstractions.Primitives.Tools.Tests`](../../abstractions/abstractions_primitives_tools_tests/Abstractions.Primitives.Tools.Tests.csproj) | 测试 | CLI 节点契约层单元测试 — ADR 0157 v2（基础工具 YAML 注册 / -h 自描述 / CLI 搜索下钻） |
| [`Abstractions.Primitives.Utils`](../../abstractions/abstractions_primitives_utils/Abstractions.Primitives.Utils.csproj) | 库 | JoinCode 抽象工具/常量/枚举 — AgentToolName/ToolCategory/ExitCode/ChatCommandName 等 |
| [`Abstractions.Protocol`](../../abstractions/abstractions_protocol/Abstractions.Protocol.csproj) | 库 | JCC 统一协议契约 — 命令空间/配置空间/对象空间的单一真相模型、投影与 JSON 源生成上下文（ADR 0271） |
| [`Abstractions.Protocol.Tests`](../../abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj) | 测试 | JCC 统一协议契约单测 — 模型 JSON 往返、--path/--depth 投影裁剪（ADR 0271 / TASK422 P1） |
| [`Abstractions.Utils`](../../abstractions/abstractions_utils/Abstractions.Utils.csproj) | 库 | JoinCode 抽象工具层 — JSON 修复/序列化/状态机/作用域工具，零 abs_core 依赖 |
| [`Abstractions.Agents`](../../abstractions/agents/Abstractions.Agents.csproj) | 库 | JoinCode 抽象层 — 代理契约（Agent/Team/HotSpot/SubAgent） |
| [`Abstractions.AI`](../../abstractions/ai/Abstractions.AI.csproj) | 库 | JoinCode 抽象层 — AI/LLM 契约（Chat/MCP/Prompts/Decision） |
| [`AsyncLock`](../../abstractions/async_lock/AsyncLock.csproj) | 库 | — |
| [`AsyncLock.Tests`](../../abstractions/async_lock_tests/AsyncLock.Tests.csproj) | 测试 | JoinCode AsyncLock + LockRegistry 诊断锁单元测试 |
| [`BclBridge`](../../abstractions/bcl_bridge/BclBridge.csproj) | 库 | — |
| [`JoinCode.BclBridge.Tests`](../../abstractions/bcl_bridge_tests/JoinCode.BclBridge.Tests.csproj) | 测试 | JoinCode BclBridge 单元测试（BclFileIO BOM 检测+字节解码） |
| [`Abstractions.Brain`](../../abstractions/brain/Abstractions.Brain.csproj) | 库 | JoinCode 抽象层 — 脑力契约（Chat/Context/Query） |
| [`Abstractions.Composition`](../../abstractions/composition/Abstractions.Composition.csproj) | 库 | JoinCode 抽象层 — 组合契约（Mode/Presentation/Registry） |
| [`Abstractions.Exceptions`](../../abstractions/exceptions/Abstractions.Exceptions.csproj) | 库 | JoinCode 抽象层 — 异常类型（WorkflowException/ApiException/ConfigurationException 等） |
| [`Abstractions.Guard`](../../abstractions/guard/Abstractions.Guard.csproj) | 库 | JoinCode 抽象层 — 安全守卫契约（Security/Permission/Sandbox/Network） |
| [`Abstractions.Hands`](../../abstractions/hands/Abstractions.Hands.csproj) | 库 | JoinCode 抽象层 — 手部契约（工具/命令/调度/技能） |
| [`Infrastructure`](../../abstractions/infrastructure/Infrastructure.csproj) | 库 | — |
| [`Infrastructure.Cache`](../../abstractions/infrastructure_cache/Infrastructure.Cache.csproj) | 库 | — |
| [`Infrastructure.Configuration`](../../abstractions/infrastructure_configuration/Infrastructure.Configuration.csproj) | 库 | — |
| [`Infrastructure.HotSpot`](../../abstractions/infrastructure_hot_spot/Infrastructure.HotSpot.csproj) | 库 | — |
| [`Infrastructure.Http`](../../abstractions/infrastructure_http/Infrastructure.Http.csproj) | 库 | — |
| [`Infrastructure.Localization`](../../abstractions/infrastructure_localization/Infrastructure.Localization.csproj) | 库 | — |
| [`Infrastructure.Process`](../../abstractions/infrastructure_process/Infrastructure.Process.csproj) | 库 | — |
| [`Infrastructure.Resilience`](../../abstractions/infrastructure_resilience/Infrastructure.Resilience.csproj) | 库 | — |
| [`Infrastructure.Telemetry`](../../abstractions/infrastructure_telemetry/Infrastructure.Telemetry.csproj) | 库 | — |
| [`Abstractions.Memory`](../../abstractions/memory/Abstractions.Memory.csproj) | 库 | JoinCode 抽象层 — 记忆契约（Conversation/FileIO） |
| [`Abstractions.Perception`](../../abstractions/perception/Abstractions.Perception.csproj) | 库 | JoinCode 抽象层 — 感知契约（CodeIndex/Eyes/Vision） |
| [`Abstractions.Primitives`](../../abstractions/primitives/Abstractions.Primitives.csproj) | 库 | JoinCode 抽象原语层 — 纯 BCL 包装（时钟/字典/执行上下文/HTTP/Shell 接口），零 JoinCode.Abstractions 依赖 |
| [`Transport.Contracts`](../../abstractions/transport_contracts/Transport.Contracts.csproj) | 库 | — |

<a id="domain-apps"></a>

## apps

- **定位**：应用入口(CLI+GUI+TUI+SDK)
- **可执行入口**：`JoinCode`、`JccUpdate`
- **依赖域**：`abstractions`、`cognition`、`composition`、`generators`、`guard`、`llm`、`mcp`、`native_tui`、`perception`、`persistence`、`plugins`、`services`、`storage`、`tools`
- **参数目录**：[params-apps.yaml](../../resources/config/feature_flags/params-apps.yaml)（87 项）
- **项目清单**：[`modules/apps/README.md`](../../modules/apps/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`JoinCode`](../../apps/cli/JoinCode.csproj) | 可执行入口 | JoinCode 命令行工具 |
| [`JoinCode.Engine`](../../apps/engine/JoinCode.Engine.csproj) | 库 | JoinCode 引擎库 — 会话/回合驱动/协议层（ADR 0143：GUI/TUI/CLI 多宿主共享，协议层唯一数据源） |
| [`NativeTui.Host`](../../apps/native_tui_host/NativeTui.Host.csproj) | 库 | NativeTui 宿主 — 进程内直连 jcc 引擎（ADR 0143 阶段二：IEventConsumer 事件直喂 ReplView，零协议税） |
| [`Sdk`](../../apps/sdk/Sdk.csproj) | 库 | JoinCode SDK 聚合包 — 一行代码启动通用编程智能体 |
| [`JccUpdate`](../../apps/updater/JccUpdate.csproj) | 可执行入口 | JoinCode 自更新器 — 等待主程序退出后按整包 zip 校验替换安装目录并重启宿主（ADR 0254） |

<a id="domain-async_primitives"></a>

## async_primitives

- **定位**：传输实现层
- **可执行入口**：—
- **依赖域**：`abstractions`
- **参数目录**：[params-async_primitives.yaml](../../resources/config/feature_flags/params-async_primitives.yaml)（71 项）
- **项目清单**：[`modules/async_primitives/README.md`](../../modules/async_primitives/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Transport.Impl`](../../async_primitives/transport_impl/Transport.Impl.csproj) | 库 | — |
| [`Transport.Impl.Tests`](../../async_primitives/transport_impl_tests/Transport.Impl.Tests.csproj) | 测试 | JoinCode Transport.Impl 确定性单元测试 |

<a id="domain-cognition"></a>

## cognition

- **定位**：认知核心(提示词+大脑+工具手)
- **可执行入口**：—
- **依赖域**：`abstractions`、`generators`、`guard`、`mcp`、`services`、`storage`、`tools`
- **参数目录**：[params-cognition.yaml](../../resources/config/feature_flags/params-cognition.yaml)（224 项）
- **项目清单**：[`modules/cognition/README.md`](../../modules/cognition/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Brain`](../../cognition/brain/Brain.csproj) | 库 | JoinCode Brain 子系统 — 查询引擎、上下文管理、提示词构建、计划模式、成本追踪 |
| [`Brain.Cache`](../../cognition/brain_cache/Brain.Cache.csproj) | 库 | JoinCode Brain 缓存 — 只追加日志、缓存破坏检测 |
| [`Brain.CompactGuard`](../../cognition/brain_compact_guard/Brain.CompactGuard.csproj) | 库 | JoinCode Brain 压缩输出校验 — 乱码检测、重复检测、格式校验 |
| [`Brain.ContextCollapse`](../../cognition/brain_context_collapse/Brain.ContextCollapse.csproj) | 库 | JoinCode Brain 上下文塌缩 — 塌缩策略、塌缩服务 |
| [`Brain.ContextCompact`](../../cognition/brain_context_compact/Brain.ContextCompact.csproj) | 库 | JoinCode Brain 上下文压缩 — 自动/反应式/微压缩/会话记忆服务与中间件 |
| [`Brain.ContextCompression`](../../cognition/brain_context_compression/Brain.ContextCompression.csproj) | 库 | JoinCode Brain 上下文压缩 — 策略接口、压缩器实现 |
| [`Brain.ContextCore`](../../cognition/brain_context_core/Brain.ContextCore.csproj) | 库 | JoinCode Brain 上下文核心 — 层级管理、文件历史、内容替换、路径提取 |
| [`Brain.Context.FastRunner`](../../cognition/brain_context_fastrunner/Brain.Context.FastRunner.csproj) | 测试运行器 | — |
| [`Brain.ContextFold`](../../cognition/brain_context_fold/Brain.ContextFold.csproj) | 库 | JoinCode Brain 上下文折叠 — 决策器与执行器 |
| [`Brain.ContextResolution`](../../cognition/brain_context_resolution/Brain.ContextResolution.csproj) | 库 | JoinCode Brain 上下文引用解析 — 代码引用解析器 |
| [`Brain.ContextServices`](../../cognition/brain_context_services/Brain.ContextServices.csproj) | 库 | JoinCode Brain 上下文服务 — 聊天管理、预处理、循环检测、流处理、管理命令 |
| [`Brain.Context.Tests`](../../cognition/brain_context_tests/Brain.Context.Tests.csproj) | 测试 | JoinCode Brain Context 单元测试 |
| [`Brain.CostTracking`](../../cognition/brain_cost_tracking/Brain.CostTracking.csproj) | 库 | JoinCode Brain 成本追踪系统 — 特征标志、告警、预算守卫、模型定价表 |
| [`Brain.Other.Tests`](../../cognition/brain_other_tests/Brain.Other.Tests.csproj) | 测试 | JoinCode Brain Other(Query+CostTracking+Planning) 单元测试 |
| [`Brain.Planning`](../../cognition/brain_planning/Brain.Planning.csproj) | 库 | JoinCode Brain 计划模式系统 — PlanModeManager、PlanFileStore、状态转换 |
| [`Brain.Prompts.Tests`](../../cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj) | 测试 | JoinCode Brain Prompts 单元测试 |
| [`Brain.Query`](../../cognition/brain_query/Brain.Query.csproj) | 库 | JoinCode Brain Query 子系统 — 查询引擎/Token 预算/状态转换/停止钩子 |
| [`Brain.Summary`](../../cognition/brain_summary/Brain.Summary.csproj) | 库 | JoinCode Brain 离开摘要服务 — AwaySummaryService 及 DTO |
| [`Hands`](../../cognition/hands/Hands.csproj) | 库 | JoinCode Hands 子系统 — 技能执行、工具处理器、Shell、Web、Notebook、API、缓存 |
| [`Hands.Api`](../../cognition/hands_api/Hands.Api.csproj) | 库 | JoinCode Hands API 子系统 — HTTP API 客户端、VCR 录像/回放、速率限制、重试策略 |
| [`Hands.Api.Tests`](../../cognition/hands_api_tests/Hands.Api.Tests.csproj) | 测试 | JoinCode Hands Api+Web+Network 单元测试 |
| [`Hands.Core`](../../cognition/hands_core/Hands.Core.csproj) | 库 | JoinCode Hands 核心 — 工具处理器 + 桌面自动化 + 技能系统 + 场景（强连通核心，不可分割） |
| [`Hands.Shell`](../../cognition/hands_shell/Hands.Shell.csproj) | 库 | JoinCode Hands Shell 子系统 — Shell 命令执行中间件管道、SystemActuator、防休眠服务 |
| [`Hands.Shell.Tests`](../../cognition/hands_shell_tests/Hands.Shell.Tests.csproj) | 测试 | JoinCode Hands Shell+Voice+FileOps 单元测试 |
| [`Hands.Skills.Tests`](../../cognition/hands_skills_tests/Hands.Skills.Tests.csproj) | 测试 | JoinCode Hands Skills 单元测试 |
| [`Hands.ToolHandlers.Tests`](../../cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj) | 测试 | JoinCode Hands ToolHandlers 单元测试 |
| [`Hands.Web`](../../cognition/hands_web/Hands.Web.csproj) | 库 | JoinCode Hands Web 子系统 — Web 搜索/抓取工具处理器、中间件管道、Provider 目录 |
| [`Prompts`](../../cognition/prompts/Prompts.csproj) | 库 | JoinCode Brain Prompts 子系统 — 系统提示词构建、段落管理、模板、测试触发、计划提示词 |

<a id="domain-collections"></a>

## collections

- **定位**：纯数据结构功能域
- **可执行入口**：—
- **依赖域**：—
- **参数目录**：—
- **项目清单**：[`modules/collections/README.md`](../../modules/collections/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Structura`](../../collections/structura/Structura.csproj) | 库 | — |
| [`Structura.Tests`](../../collections/structura_tests/Structura.Tests.csproj) | 测试 | JoinCode Structura 单元测试 |

<a id="domain-composition"></a>

## composition

- **定位**：应用组合(组合+斜杠+管道)
- **可执行入口**：—
- **依赖域**：`abstractions`、`cognition`、`generators`、`guard`、`llm`、`mcp`、`perception`、`persistence`、`plugins`、`services`、`storage`
- **参数目录**：[params-composition.yaml](../../resources/config/feature_flags/params-composition.yaml)（41 项）
- **项目清单**：[`modules/composition/README.md`](../../modules/composition/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Composition`](../../composition/composition/Composition.csproj) | 库 | JoinCode Composition 子系统 — 系统集成层，负责协调所有组件的依赖注入注册和桥接服务 |
| [`Composition.Tests`](../../composition/composition_tests/Composition.Tests.csproj) | 测试 | JoinCode Composition 子系统单元测试（Agents + MCP Protocol） |
| [`Pipelines`](../../composition/pipelines/Pipelines.csproj) | 库 | JoinCode Pipelines — 共享中间件管道注册，供 CLI 与 GUI 宿主统一复用，消除两套管道注册漂移 |
| [`Pipelines.Tests`](../../composition/pipelines_tests/Pipelines.Tests.csproj) | 测试 | JoinCode Pipelines 中间件确定性单元测试 — mock 消除 IO/异步依赖，无时序 |
| [`Slash`](../../composition/slash/Slash.csproj) | 库 | JoinCode 斜杠命令子系统 — 所有 /xxx 命令的实现与注册 |

<a id="domain-generators"></a>

## generators

- **定位**：源码生成器集合
- **可执行入口**：—
- **依赖域**：`abstractions`
- **参数目录**：—
- **项目清单**：[`modules/generators/README.md`](../../modules/generators/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`AotHandler.Generator`](../../generators/aot_handler_generator/AotHandler.Generator.csproj) | 源码生成器 | — |
| [`AotSafety.Generator`](../../generators/aot_safety_generator/AotSafety.Generator.csproj) | 源码生成器 | — |
| [`AotSafety.Shared`](../../generators/aot_safety_shared/AotSafety.Shared.csproj) | 库 | — |
| [`AotSafety.Tests`](../../generators/aot_safety_tests/AotSafety.Tests.csproj) | 测试 | AotSafety 分析器单元测试 |
| [`AppModule.Generator`](../../generators/app_module_generator/AppModule.Generator.csproj) | 源码生成器 | — |
| [`CliOption.Generator`](../../generators/cli_option_generator/CliOption.Generator.csproj) | 源码生成器 | — |
| [`CliPermission.Analyzer`](../../generators/cli_permission_analyzer/CliPermission.Analyzer.csproj) | 库 | CLI 参数权限对账分析器 — 源码参数与嵌入策略 YAML 双向校验（ADR 0168） |
| [`CliPermission.Analyzer.Tests`](../../generators/cli_permission_analyzer_tests/CliPermission.Analyzer.Tests.csproj) | 测试 | CLI 参数权限分析器测试 — ADR 0168 有参无权/有权无参双向对账 |
| [`CodeFixes`](../../generators/code_fixes/CodeFixes.csproj) | 库 | — |
| [`EnumMetadata.Generator`](../../generators/enum_metadata_generator/EnumMetadata.Generator.csproj) | 源码生成器 | — |
| [`FastCase.Generator`](../../generators/fast_case_generator/FastCase.Generator.csproj) | 源码生成器 | — |
| [`Fsm.Generator`](../../generators/fsm_generator/Fsm.Generator.csproj) | 源码生成器 | — |
| [`Fsm.Generator.Tests`](../../generators/fsm_generator_tests/Fsm.Generator.Tests.csproj) | 测试 | Fsm 源码生成器单元测试 |
| [`JccProtocol.Generator`](../../generators/jcc_protocol_generator/JccProtocol.Generator.csproj) | 源码生成器 | — |
| [`Localization.Generator`](../../generators/localization_generator/Localization.Generator.csproj) | 源码生成器 | — |
| [`McpToolDispatch.Generator`](../../generators/mcp_tool_dispatch_generator/McpToolDispatch.Generator.csproj) | 源码生成器 | — |
| [`NodeFactory.Generator`](../../generators/node_factory_generator/NodeFactory.Generator.csproj) | 源码生成器 | — |
| [`ParamMetadata.Generator`](../../generators/param_metadata_generator/ParamMetadata.Generator.csproj) | 源码生成器 | — |
| [`PartCatalog.Generator`](../../generators/part_catalog_generator/PartCatalog.Generator.csproj) | 源码生成器 | — |
| [`PromptSection.Generator`](../../generators/prompt_section_generator/PromptSection.Generator.csproj) | 源码生成器 | — |
| [`Scenario.Generator`](../../generators/scenario_generator/Scenario.Generator.csproj) | 源码生成器 | — |
| [`StringId.Generator`](../../generators/string_id_generator/StringId.Generator.csproj) | 源码生成器 | — |
| [`ToolPrompt.Generator`](../../generators/tool_prompt_generator/ToolPrompt.Generator.csproj) | 源码生成器 | — |

<a id="domain-guard"></a>

## guard

- **定位**：安全守卫
- **可执行入口**：—
- **依赖域**：`abstractions`、`collections`、`generators`、`plugins`、`tools`
- **参数目录**：[params-guard.yaml](../../resources/config/feature_flags/params-guard.yaml)（72 项）
- **项目清单**：[`modules/guard/README.md`](../../modules/guard/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Guard`](../../guard/guard/Guard.csproj) | 库 | JoinCode Guard 子系统 — 权限管理、安全护栏、Hook 系统、配置加载、OAuth 认证 |
| [`Guard.Config.FastRunner`](../../guard/guard_config_fastrunner/Guard.Config.FastRunner.csproj) | 测试运行器 | — |
| [`Guard.Config.Tests`](../../guard/guard_config_tests/Guard.Config.Tests.csproj) | 测试 | JoinCode Guard Config 子系统单元测试（Configuration + Policy + Plugins + 枚举扩展） |
| [`Guard.Configuration`](../../guard/guard_configuration/Guard.Configuration.csproj) | 库 | JoinCode Guard Configuration 子系统 — 配置加载/管线/变更追踪/模型映射/提供者定义 |
| [`Guard.DangerClassification`](../../guard/guard_danger_classification/Guard.DangerClassification.csproj) | 库 | JoinCode Guard DangerClassification 子系统 — 危险命令目录/分类器/路径敏感守卫 |
| [`Guard.Hooks`](../../guard/guard_hooks/Guard.Hooks.csproj) | 库 | JoinCode Guard Hooks 子系统 — Hook 执行器/拦截器/生命周期/工具权限 |
| [`Guard.Hooks.Tests`](../../guard/guard_hooks_tests/Guard.Hooks.Tests.csproj) | 测试 | JoinCode Guard Hooks 子系统单元测试（Hooks + Permission） |
| [`Guard.OAuth`](../../guard/guard_oauth/Guard.OAuth.csproj) | 库 | JoinCode Guard OAuth 子系统 — OAuth 2.0 客户端、PKCE 生成、Token 存储与刷新调度 |
| [`Guard.Permission`](../../guard/guard_permission/Guard.Permission.csproj) | 库 | JoinCode Guard Permission 子系统 — 权限检查/中间件管线/风险处理器/安全检测器 |
| [`Guard.Policy`](../../guard/guard_policy/Guard.Policy.csproj) | 库 | JoinCode Guard Policy 子系统 — 远程策略拉取、缓存与评估 |
| [`Guard.Sandbox`](../../guard/guard_sandbox/Guard.Sandbox.csproj) | 库 | JoinCode Guard Sandbox 子系统 — 沙箱管理器、IPC 客户端、沙箱提供者(Bubblewrap/Docker/Process/Soft) |
| [`Guard.Security`](../../guard/guard_security/Guard.Security.csproj) | 库 | JoinCode Guard Security 子系统 — 安全检测器/Shell 验证/PowerShell 验证/路径验证/Bash AST Walker |
| [`Guard.Security.Tests`](../../guard/guard_security_tests/Guard.Security.Tests.csproj) | 测试 | JoinCode Guard Security 子系统单元测试（Security + BashAst + Sandbox） |

<a id="domain-llm"></a>

## llm

- **定位**：LLM引擎+Agent+推理
- **可执行入口**：—
- **依赖域**：`abstractions`、`cognition`、`generators`、`mcp`、`plugins`
- **参数目录**：[params-llm.yaml](../../resources/config/feature_flags/params-llm.yaml)（73 项）
- **项目清单**：[`modules/llm/README.md`](../../modules/llm/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Agents`](../../llm/agents/Agents.csproj) | 库 | JoinCode Agents 子系统 — Agent 协调、生命周期管理、多模型协作、Fork/Team/Swarm |
| [`Agents.Configuration`](../../llm/agents_configuration/Agents.Configuration.csproj) | 库 | JoinCode Agents 配置层 — TeammateInitContext |
| [`Agents.Coordinator.Backend`](../../llm/agents_coordinator_backend/Agents.Coordinator.Backend.csproj) | 库 | JoinCode Agents 终端面板后端 — Tmux/iTerm2/InProcess Pane 实现 |
| [`Agents.Coordinator.Core`](../../llm/agents_coordinator_core/Agents.Coordinator.Core.csproj) | 库 | JoinCode Agents Coordinator Core — AgentCoordinator + Lifecycle + Liveness + AgentFactory + AgentServiceImpl |
| [`Agents.Core`](../../llm/agents_core/Agents.Core.csproj) | 库 | JoinCode Agents 核心层 — AgentActivityHistory/ProgressTracker/AgentsJsonContext/Extensions |
| [`Agents.Discovery`](../../llm/agents_discovery/Agents.Discovery.csproj) | 库 | JoinCode Agents Discovery — 跨进程 Agent 发现服务 |
| [`Agents.DualModel`](../../llm/agents_dual_model/Agents.DualModel.csproj) | 库 | JoinCode Agents DualModel — 双模型协调器（Planner + Executor） |
| [`Agents.FastRunner`](../../llm/agents_fastrunner/Agents.FastRunner.csproj) | 测试运行器 | — |
| [`Agents.Fork`](../../llm/agents_fork/Agents.Fork.csproj) | 库 | JoinCode Agents Fork — Agent 基类 + Fork 中间件管道 + 子代理管理 |
| [`Agents.Interfaces`](../../llm/agents_interfaces/Agents.Interfaces.csproj) | 库 | JoinCode Agents 接口层 — Agent 执行引擎接口定义 |
| [`Agents.Messaging`](../../llm/agents_messaging/Agents.Messaging.csproj) | 库 | JoinCode Agents Messaging — 邮箱中枢 + 消息路由 + 平台适配器 |
| [`Agents.Output`](../../llm/agents_output/Agents.Output.csproj) | 库 | JoinCode Agents Output 子系统 — 子代理输出封装/截断/摘要 + 内建 Agent 工具处理器 |
| [`Agents.Pipeline`](../../llm/agents_pipeline/Agents.Pipeline.csproj) | 库 | JoinCode Agents Pipeline — Agent 释放管道中间件 |
| [`Agents.Services.Support`](../../llm/agents_services_support/Agents.Services.Support.csproj) | 库 | JoinCode Agents 服务支撑层 — Prompt构建/Worktree服务/定义提供/角色注册/插件加载 |
| [`Agents.Spawn`](../../llm/agents_spawn/Agents.Spawn.csproj) | 库 | JoinCode Agents Spawn 管道 — 统一 Spawn 中间件 + 上下文 |
| [`Agents.Swarm`](../../llm/agents_swarm/Agents.Swarm.csproj) | 库 | JoinCode Agents Swarm — 权限消息路由 + Plan 审批 + 权限桥接 |
| [`Agents.Team`](../../llm/agents_team/Agents.Team.csproj) | 库 | JoinCode Agents Team — 团队管理 + 队友初始化 + 邮箱 Actor + 聊天室 |
| [`Agents.Team.Serialization`](../../llm/agents_team_serialization/Agents.Team.Serialization.csproj) | 库 | JoinCode Agents Team JSON 序列化上下文 — Mailbox/TeammateInit JsonContext |
| [`Agents.Tests`](../../llm/agents_tests/Agents.Tests.csproj) | 测试 | JoinCode Agents 子系统单元测试 |
| [`Agents.Worktree.Lifecycle`](../../llm/agents_worktree_lifecycle/Agents.Worktree.Lifecycle.csproj) | 库 | JoinCode Agents Worktree 生命周期管理 — Guard/Diagnoser |
| [`Agents.Worktree.Pipeline`](../../llm/agents_worktree_pipeline/Agents.Worktree.Pipeline.csproj) | 库 | JoinCode Agents Worktree 管道 — 创建上下文/中间件/管道核心 |
| [`Llm`](../../llm/core/Llm.csproj) | 库 | JoinCode LLM 适配器 — OpenAI/Anthropic/Azure/Pipe 查询服务 |
| [`Llm.Tests`](../../llm/llm_tests/Llm.Tests.csproj) | 测试 | JoinCode LLM 适配器单元测试 |
| [`Reasoning`](../../llm/reasoning/Reasoning.csproj) | 库 | JoinCode Reasoning 子系统 — 结构化推理引擎、三权分立Agent、证据验证 |
| [`Reasoning.Tests`](../../llm/reasoning_tests/Reasoning.Tests.csproj) | 测试 | JoinCode Reasoning 子系统单元测试 |

<a id="domain-mcp"></a>

## mcp

- **定位**：MCP协议+工具分发
- **可执行入口**：—
- **依赖域**：`abstractions`、`async_primitives`、`cognition`、`generators`、`guard`、`llm`、`persistence`、`plugins`、`storage`、`tools`
- **参数目录**：[params-mcp.yaml](../../resources/config/feature_flags/params-mcp.yaml)（55 项）
- **项目清单**：[`modules/mcp/README.md`](../../modules/mcp/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Mcp`](../../mcp/mcp/Mcp.csproj) | 库 | — |
| [`Mcp.Protocol`](../../mcp/mcp_protocol/Mcp.Protocol.csproj) | 库 | JoinCode MCP 协议服务端 — JSON-RPC 消息分发、HTTP/TCP 传输、序列化 |
| [`Mcp.Protocol.Contracts`](../../mcp/mcp_protocol_contracts/Mcp.Protocol.Contracts.csproj) | 库 | JoinCode MCP 协议契约 — JSON-RPC 常量、JSON 序列化上下文、资源模型 |
| [`Mcp.Tests`](../../mcp/mcp_tests/Mcp.Tests.csproj) | 测试 | JoinCode MCP 子系统单元测试（Protocol + Transport + Client） |
| [`McpToolDispatch`](../../mcp/mcp_tool_dispatch/McpToolDispatch.csproj) | 库 | JoinCode McpToolDispatch 子系统 — MCP 工具调度、执行管道、权限检查 |
| [`McpToolDispatch.Tests`](../../mcp/mcp_tool_dispatch_tests/McpToolDispatch.Tests.csproj) | 测试 | JoinCode McpToolDispatch 子系统单元测试 |
| [`Mcp.ToolHandlers`](../../mcp/mcp_tool_handlers/Mcp.ToolHandlers.csproj) | 库 | JoinCode MCP 工具处理器 — 通信、开发、任务、终端、用户交互等工具 |

<a id="domain-perception"></a>

## perception

- **定位**：感知+索引
- **可执行入口**：—
- **依赖域**：`abstractions`、`collections`、`generators`、`persistence`、`plugins`、`storage`、`tools`
- **参数目录**：[params-perception.yaml](../../resources/config/feature_flags/params-perception.yaml)（17 项）
- **项目清单**：[`modules/perception/README.md`](../../modules/perception/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`CodeIndex`](../../perception/code_index/CodeIndex.csproj) | 库 | — |
| [`CodeIndex.E2E.Tests`](../../perception/code_index_e2e_tests/CodeIndex.E2E.Tests.csproj) | 测试 | JoinCode CodeIndex E2E 集成测试 |
| [`CodeIndex.FastRunner`](../../perception/code_index_fastrunner/CodeIndex.FastRunner.csproj) | 测试运行器 | — |
| [`CodeIndex.Tests`](../../perception/code_index_tests/CodeIndex.Tests.csproj) | 测试 | CodeIndex 组件单元测试 |
| [`Eyes`](../../perception/eyes/Eyes.csproj) | 库 | JoinCode Eyes 子系统 — 代码索引服务、LSP 语言服务 |
| [`Eyes.Tests`](../../perception/eyes_tests/Eyes.Tests.csproj) | 测试 | JoinCode.Eyes 单元测试 |
| [`Vision`](../../perception/vision/Vision.csproj) | 库 | JoinCode Vision 子系统 — 多模态隐喻显露工具（四叉树标注/隐喻拓扑/时序隐喻/测量） |
| [`Vision.Tests`](../../perception/vision_tests/Vision.Tests.csproj) | 测试 | JoinCode.Vision 单元测试 |

<a id="domain-persistence"></a>

## persistence

- **定位**：LSM树持久化
- **可执行入口**：—
- **依赖域**：`abstractions`
- **参数目录**：—
- **项目清单**：[`modules/persistence/README.md`](../../modules/persistence/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`KvStore`](../../persistence/kv_store/KvStore.csproj) | 库 | PithosDB KV 存储适配层 — IKvStore 实现、租约与 DI 注册 |
| [`PithosDB.Core`](../../persistence/pithosdb/PithosDB.Core.csproj) | 库 | — |

<a id="domain-plugins"></a>

## plugins

- **定位**：插件系统
- **可执行入口**：—
- **依赖域**：`abstractions`、`generators`
- **参数目录**：[params-plugins.yaml](../../resources/config/feature_flags/params-plugins.yaml)（9 项）
- **项目清单**：[`modules/plugins/README.md`](../../modules/plugins/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Plugins.Contracts`](../../plugins/plugins_contracts/Plugins.Contracts.csproj) | 库 | — |
| [`Plugins.Infrastructure`](../../plugins/plugins_infrastructure/Plugins.Infrastructure.csproj) | 库 | — |
| [`Plugins.Tests`](../../plugins/plugins_tests/Plugins.Tests.csproj) | 测试 | JoinCode Plugins 系统测试 — 契约+实现+native DLL E2E |

<a id="domain-services"></a>

## services

- **定位**：服务层(桥接+浏览器+梦境+更新+沙箱)
- **可执行入口**：`Hub`、`PerceptionDaemon`、`SandboxSatellite`
- **依赖域**：`abstractions`、`async_primitives`、`generators`、`guard`、`llm`、`plugins`、`storage`
- **参数目录**：[params-services.yaml](../../resources/config/feature_flags/params-services.yaml)（94 项）
- **项目清单**：[`modules/services/README.md`](../../modules/services/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Bridge`](../../services/bridge/Bridge.csproj) | 库 | — |
| [`Bridge.Config`](../../services/bridge_config/Bridge.Config.csproj) | 库 | JoinCode Bridge 配置 — 轮询配置、V2 桥配置 |
| [`Bridge.FastRunner`](../../services/bridge_fastrunner/Bridge.FastRunner.csproj) | 测试运行器 | — |
| [`Bridge.Tests`](../../services/bridge_tests/Bridge.Tests.csproj) | 测试 | JoinCode Bridge 子系统单元测试（Remote Control + Session + Transport） |
| [`Browser`](../../services/browser/Browser.csproj) | 库 | JoinCode Browser 插件 - 基于 PuppeteerSharp 的浏览器自动化（卫星包） |
| [`Browser.Tests`](../../services/browser_tests/Browser.Tests.csproj) | 测试 | JoinCode Browser 插件单元测试 |
| [`Dream`](../../services/dream/Dream.csproj) | 库 | JoinCode Dream 插件 - 记忆整合功能 |
| [`Dream.Tests`](../../services/dream_tests/Dream.Tests.csproj) | 测试 | JoinCode Dream 插件单元测试 |
| [`Hub`](../../services/hub/Hub.csproj) | 可执行入口 | JoinCode Hub — 多 Agent 中央服务器（模型代理网关 + Agent 消息转发中枢） |
| [`Hub.Tests`](../../services/hub_tests/Hub.Tests.csproj) | 测试 | JoinCode Hub 子系统单元测试（AgentHubServer + AgentRegistry + Bootstrap） |
| [`PerceptionDaemon`](../../services/perception_daemon/PerceptionDaemon.csproj) | 可执行入口 | JoinCode 感知独立进程 — 接受 AI 投递的 watch 任务并实时评估文件/进程/Git 条件（ADR 0244） |
| [`SandboxSatellite`](../../services/sandbox_satellite/SandboxSatellite.csproj) | 可执行入口 | JoinCode 沙箱卫星进程 — 在隔离环境中执行高风险命令，通过 stdin/stdout NDJSON 与主进程通信 |
| [`Update`](../../services/update/Update.csproj) | 库 | JoinCode 虚拟更新服务器 — 托管 manifest.json + exe 二进制，用于自更新测试和本地部署 |

<a id="domain-storage"></a>

## storage

- **定位**：存储+调度+下载
- **可执行入口**：—
- **依赖域**：`abstractions`、`composition`、`generators`、`guard`、`llm`、`mcp`、`persistence`、`tools`
- **参数目录**：[params-storage.yaml](../../resources/config/feature_flags/params-storage.yaml)（52 项）
- **项目清单**：[`modules/storage/README.md`](../../modules/storage/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`Clock`](../../storage/clock/Clock.csproj) | 库 | JoinCode ⏰ Clock 子系统 — 目标引擎、工作流宿主 |
| [`Clock.Tests`](../../storage/clock_tests/Clock.Tests.csproj) | 测试 | JoinCode Clock 子系统单元测试（Goal + Cron） |
| [`Downloader`](../../storage/downloader/Downloader.csproj) | 库 | — |
| [`Downloader.Tests`](../../storage/downloader_tests/Downloader.Tests.csproj) | 测试 | JoinCode Downloader 单元测试 |
| [`Scheduling`](../../storage/scheduling/Scheduling.csproj) | 库 | JoinCode Scheduling 子系统 — 任务调度、Cron 管理、文件持久化 |
| [`Scheduling.Tests`](../../storage/scheduling_tests/Scheduling.Tests.csproj) | 测试 | JoinCode Scheduling 子系统单元测试 |
| [`Vault`](../../storage/vault/Vault.csproj) | 库 | JoinCode Vault 子系统 — 记忆目录、状态持久化、待办事项、通知、用户交互 |
| [`Vault.Memdir.Tests`](../../storage/vault_memdir_tests/Vault.Memdir.Tests.csproj) | 测试 | JoinCode Vault Memdir 单元测试 |
| [`Vault.Other.Tests`](../../storage/vault_other_tests/Vault.Other.Tests.csproj) | 测试 | JoinCode Vault Other(State+LLM+Services+Todo) 单元测试 |
| [`Vault.Testing.Common`](../../storage/vault_testing_common/Vault.Testing.Common.csproj) | 库 | JoinCode Vault 测试共享辅助类 |

<a id="domain-tools"></a>

## tools

- **定位**：辅助/非交付工具
- **可执行入口**：`CtorScanner`、`gh`、`OnnxEmbeddingVerify`、`rg`、`SimdVectorVerify`
- **依赖域**：`abstractions`、`cognition`、`generators`、`guard`、`mcp`、`perception`、`persistence`、`storage`
- **参数目录**：[params-tools.yaml](../../resources/config/feature_flags/params-tools.yaml)（90 项）
- **项目清单**：[`modules/tools/README.md`](../../modules/tools/README.md)

| 工程 | 角色 | 说明 |
|---|---|---|
| [`jcc_tool_agent`](../../tools/cli_nodes/groups/agent/jcc_tool_agent.csproj) | 库 | agent 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_code`](../../tools/cli_nodes/groups/code/jcc_tool_code.csproj) | 库 | code 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_file`](../../tools/cli_nodes/groups/file/jcc_tool_file.csproj) | 库 | file 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_git`](../../tools/cli_nodes/groups/git/jcc_tool_git.csproj) | 库 | git 工具分组独立 CLI.exe — 说明复用现有 [McpTool] 特性，零引擎依赖 |
| [`jcc_tool_github`](../../tools/cli_nodes/groups/github/jcc_tool_github.csproj) | 库 | github 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_mcp`](../../tools/cli_nodes/groups/mcp/jcc_tool_mcp.csproj) | 库 | mcp 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_media`](../../tools/cli_nodes/groups/media/jcc_tool_media.csproj) | 库 | media 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_search`](../../tools/cli_nodes/groups/search/jcc_tool_search.csproj) | 库 | search 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_shell`](../../tools/cli_nodes/groups/shell/jcc_tool_shell.csproj) | 库 | shell 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_slash`](../../tools/cli_nodes/groups/slash/jcc_tool_slash.csproj) | 库 | 斜杠命令独立 CLI.exe — -h 复用现有 [ChatCommand] 特性说明 |
| [`jcc_tool_system`](../../tools/cli_nodes/groups/system/jcc_tool_system.csproj) | 库 | system 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_tools`](../../tools/cli_nodes/groups/tools/jcc_tool_tools.csproj) | 库 | tools 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_web`](../../tools/cli_nodes/groups/web/jcc_tool_web.csproj) | 库 | web 工具分组独立 CLI.exe — -h 复用现有 MCP 特性说明 |
| [`jcc_tool_sample`](../../tools/cli_nodes/sample/jcc_tool_sample.csproj) | 示例/探针 | 独立工具分组最小样板 — ADR 0267 现行 CliNodeRunner / help.txt / 集中授权链路 |
| [`CtorScanner`](../../tools/ctor_scanner/CtorScanner.csproj) | 可执行入口 | — |
| [`gh`](../../tools/gh/gh.csproj) | 可执行入口 | — |
| [`Gh.FastRunner`](../../tools/gh_fastrunner/Gh.FastRunner.csproj) | 测试运行器 | — |
| [`Gh.Tests`](../../tools/gh_tests/Gh.Tests.csproj) | 测试 | JoinCode Gh 独立工具单元测试 |
| [`GitHubClient`](../../tools/github_client/GitHubClient.csproj) | 库 | — |
| [`GitHubClient.Tests`](../../tools/github_client_tests/GitHubClient.Tests.csproj) | 测试 | JoinCode GitHub REST 客户端单元测试 |
| [`JoinCode.LegacyProcessToolHandlers`](../../tools/legacy_process_tool_handlers/JoinCode.LegacyProcessToolHandlers.csproj) | 库 | 已剥离的 process 放置工具旧宿主实现 — 仅供历史行为测试引用，不进入 jcc 编译闭包 |
| [`OnnxEmbeddingExe`](../../tools/onnx_embedding/OnnxEmbeddingExe.csproj) | 库 | ONNX 嵌入类库 — 量化模型推理，AOT 兼容 |
| [`OnnxEmbedding.Tests`](../../tools/onnx_embedding_tests/OnnxEmbedding.Tests.csproj) | 测试 | OnnxEmbedding 组件单元测试 — 扁平化向量数值正确性验证 |
| [`OnnxEmbeddingVerify`](../../tools/onnx_embedding_verify/OnnxEmbeddingVerify.csproj) | 可执行入口 | — |
| [`rg`](../../tools/rg/rg.csproj) | 可执行入口 | — |
| [`Rg.Tests`](../../tools/rg_tests/Rg.Tests.csproj) | 测试 | JoinCode Rg 独立工具单元测试 |
| [`SimdVectorVerify`](../../tools/simd_vector_verify/SimdVectorVerify.csproj) | 可执行入口 | — |
| [`ToolCore.File`](../../tools/tool_core/file/ToolCore.File.csproj) | 库 | file 工具纯核 — 零 DI、零 IO、零会话的文本变换算法，宿主 FileEditLogic 与 jcc-tool-file 共享 |

<a id="domain-native_tui"></a>

## native_tui

- **定位**：原生终端界面（TUI）
- **可执行入口**：—
- **依赖域**：—
- **参数目录**：—

| 工程 | 角色 | 说明 |
|---|---|---|
| [`NativeTui.Demo`](../../native_tui/apps/NativeTui.Demo/NativeTui.Demo.csproj) | 示例/探针 | NativeTui 手动验收 demo — REPL 全链路（raw mode + 50ms 动画 + diff 输出），ADR 0080 |
| [`NativeTui.Highlighting.AotProbe`](../../native_tui/apps/NativeTui.Highlighting.AotProbe/NativeTui.Highlighting.AotProbe.csproj) | 示例/探针 | NativeTui 高亮 AOT 探针 — PublishAot 发布实测 TextMateSharp/Onigwrap 原生依赖链（验证后保留为 AOT 回归工具） |
| [`NativeTui.Core`](../../native_tui/src/NativeTui.Core/NativeTui.Core.csproj) | 库 | NativeTui 自研终端渲染框架 — 像素级对齐 Claude Code（ADR 0140） |
| [`NativeTui.Highlighting`](../../native_tui/src/NativeTui.Highlighting/NativeTui.Highlighting.csproj) | 库 | NativeTui 语法高亮卫星项目 — TextMateSharp 隔离在本层（ADR 0140：Onigwrap 原生依赖不进 Core，Core 只消费 HighlightedSpan DTO） |
| [`NativeTui.Markdown`](../../native_tui/src/NativeTui.Markdown/NativeTui.Markdown.csproj) | 库 | NativeTui Markdown 卫星项目 — Markdig AST 投影为 Core 块模型（ADR 0140：Markdig 隔离在本层，Core 保持零依赖） |
| [`NativeTui.FastRunner`](../../native_tui/tests/NativeTui.FastRunner/NativeTui.FastRunner.csproj) | 测试 | — |
| [`NativeTui.Highlighting.Tests`](../../native_tui/tests/NativeTui.Highlighting.Tests/NativeTui.Highlighting.Tests.csproj) | 测试 | NativeTui 高亮器测试（TextMateSharp 卫星实现 — 语言解析/跨行状态/色段映射/降级） |
| [`NativeTui.Host.Tests`](../../native_tui/tests/NativeTui.Host.Tests/NativeTui.Host.Tests.csproj) | 测试 | NativeTui 宿主直连测试 — InProcessEventConsumer 翻译 + EngineTurnClient 回合生命周期（ADR 0143 阶段二） |
| [`NativeTui.Markdown.Tests`](../../native_tui/tests/NativeTui.Markdown.Tests/NativeTui.Markdown.Tests.csproj) | 测试 | NativeTui Markdown 投影器测试（Markdig AST → Core 块模型） |
| [`NativeTui.Tests`](../../native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj) | 测试 | NativeTui 三层校准测试（L1 cell golden / L3 动画帧级） |

<a id="domain-native_gui"></a>

## native_gui

- **定位**：原生桌面界面（GUI）
- **可执行入口**：`NativeGui.Host`
- **依赖域**：`abstractions`、`apps`、`composition`、`generators`、`guard`、`storage`
- **参数目录**：[params-native_gui.yaml](../../resources/config/feature_flags/params-native_gui.yaml)（31 项）

| 工程 | 角色 | 说明 |
|---|---|---|
| [`NativeGui.Host`](../../native_gui/apps/NativeGui.Host/NativeGui.Host.csproj) | 可执行入口 | JoinCode 桌面客户端 — WebView2 + Avalonia 表现层 + JccChatSession 引擎装配（ADR 0145；协议核心在 NativeGui.Core） |
| [`NativeGui.Core`](../../native_gui/src/NativeGui.Core/NativeGui.Core.csproj) | 库 | NativeGui 协议核心 — DSH web_host 协议层/hosting 契约/persistence/theming 数据面（ADR 0145，纯 net10.0 零 Avalonia/WebView2 依赖） |
| [`NativeGui.Core.Tests`](../../native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj) | 测试 | NativeGui 协议核心测试（ADR 0145 B3）：web_host/webview/persistence/hosting 契约 — 纯 net10.0 零 Avalonia，ubuntu CI 可跑 |
| [`NativeGui.Host.Tests`](../../native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj) | 测试 | — |
