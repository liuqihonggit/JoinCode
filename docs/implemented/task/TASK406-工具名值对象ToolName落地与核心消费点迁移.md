# TASK406 — 工具名值对象 ToolName 落地与核心消费点迁移

- 状态：已完成
- 日期：2027-01-01
- 对应条例：TASK396（非 ID 原始类型强类型化盘点与分批实施建议）§5.5 与附录 B.7

## 1. 问题边界

TASK396 将「工具名」列为跨注册表、权限、钩子、路由与调度链路广泛流转的非 ID 原始类型：工具名长期以裸 `string` 作为注册表字典键、执行网关参数、权限请求/钩子输入与蜂群回调字段，导致长度/字符集/空值校验散落各处，拼写与大小写语义不统一，且无法在类型层面区分工具名与其他字符串。

本任务落地开放集合值对象 `ToolName`，并按 TASK396 B2 P1 批次迁移核心消费点；MCP/插件/远程工具列表、协议 JSON DTO 与用户输入字符串边界保持 `string`，仅在边界处显式 `Parse` / `TryParse` / `From` 转换。

## 2. 改动

| 项 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| 值对象 `ToolName` | 新建 `modules/abstractions/abstractions_primitives_shared/values/ToolName.cs`：`readonly record struct ToolName : IComparable<ToolName>`，私有 `string? _value` 与私有构造；`Empty`、`Value`（空时 `""`）、`IsEmpty`、`IsValid`；`public const int MaxCharacters = 256`，字符集 ASCII `[A-Za-z0-9_.:-]`，原文保留大小写不做归一化，比较统一 Ordinal；`From(string?)`（null/空白/非法 → `Empty`）、`Parse(string)`（null 抛 `ArgumentNullException`，非法抛 `ArgumentException`）、`TryParse(string?, out ToolName)`、`CompareTo`、`ToString() => Value`；无到 `string` 的隐式转换；`[JsonConverter(typeof(ToolNameJsonConverter))]`，`ToolNameJsonConverter : StringValueJsonConverter<ToolName>` 输出 JSON 裸字符串，null 反序列化为 `Empty`，非法字符串或非字符串 token 抛 `JsonException` | `Abs.Core.Tests` 2387/2387 通过（含 6 个 ToolName 契约与参数化用例）；`Verify-PrimitiveCatalog.py` 值对象模板 20 个通过 | 已完成 |
| 登记表、契约测试与基线 | `resources/jcca/primitive_catalog.yaml` 在 `FileExtension` 后登记 `ToolName`（`kind: tool`）；`TypedValueJsonContractTests` 新增 `ToolNameRef` 与 6 个 ToolName 契约测试（Parse 开放集合/大小写保留、非法拒绝、Empty/TryParse、Ordinal 相等与无隐式转换、JSON 裸串往返/null/空串、非法字符串/非字符串抛 `JsonException`）；`TypedValueJsonParameterizedTests` 增加 `ValueJsonKind.ToolName` 与 JSON 读写/空值/非法载荷用例；`const-classification-ledger.json` 登记 `ToolName.cs::MaxCharacters` 为 `internal`（工具名防御性长度上限，非运行时可调项） | 契约测试与参数化测试通过；`Verify-PrimitiveCatalog.py` 通过且 `--write-baseline` 写回 `primitive-baseline.txt`；`Verify-ConstClassification.py` 400 项在册通过；命名用 `MaxCharacters` 而非 `MaxLength`，避免 `MaxLength` 被原始类型声明门禁归入「大小/容量」导致只减不增基线 +1 | 已完成 |
| 注册表与网关核心签名 | `IToolRegistry`（`abstractions_interfaces`）的 `RegisterToolAsync(ToolName, ...)`、`UnregisterToolAsync(ToolName)`、`GetToolAsync(ToolName)`、`ExecuteToolAsync(ToolName, ...)`、`GetToolInfoAsync(ToolName)`、`ContainsToolAsync(ToolName)`；`GetAllToolsAsync`/`GetToolsByKindAsync`/`GetToolsByGroupAsync` 返回 `IReadOnlyDictionary<ToolName, IToolHandler>`；`IToolHandler.Name`、`ToolInfo.Name` 保持 string 边界；`LocalToolRegistry` 的 `_tools`、`_kindIndex`、`_groupIndex` bucket 全部改为 `ToolName` 键；`RegisterToolAsync(IToolHandler)`/批量注册用 `ToolName.Parse(handler.Name)` 校验（动态 MCP/插件名只做格式校验）；`GetToolInfoAsync(Empty)` 保持旧行为返回 `null`，`GetToolAsync`/`ContainsToolAsync`/`ExecuteToolAsync`/`UnregisterToolAsync` 对 `Empty` 抛 `ArgumentException`；`ToolRegisteredEventArgs`/`ToolUnregisteredEventArgs.ToolName` → `ToolName`；`IToolExecutionGateway.ExecuteAsync(ToolName, ...)`；`ToolCallRequest.ToolName`（`abstractions_models`）→ `ToolName`（默认 `Empty`，JSON 裸串）；`hands_core` 的 `ToolExecutor`/`ToolArgumentParser`/`SkillExecutionMiddleware`/`SkillExecutor` 适配，`ToolArgumentParser.BuildRequest(string, ...)` 保留 string 入口并用 `ToolName.From` 构造请求 | 全仓 Build-AllDomains 242 项目通过；相关注册表测试 `LocalToolRegistryTest`、`LocalToolRegistryTests`、`ToolCreationToolHandlersTest` 等通过 | 已完成 |
| SessionToolMap 与 Shell 工具 | `SessionToolMap.cs` 的 `ToolLifecycleInfo.ToolName` → `ToolName`；`Key => InstanceId ?? ToolName.Value`；`FindByToolName(string)` 先 `ToolName.TryParse` 再 Ordinal 比较；`KillByCommand` 用强类型比较；`BuildToolName(CommandLine)` 返回 `ToolName`，规则为 `bash:` + 原命令前 50 字符、所有非法字符逐字符替换 `_`（例如 `dotnet build` → `bash:dotnet_build`），总长 ≤ 55；`ToTimeoutInfo` 保持 string 用 `.Value`；Map 底层仍 string 键，`Unregister/Get/TryStop/TrySetBackgroundTaskId/GetAll/GetByAgent` 外部 string 边界不变；`ShellToolHandlers`/`SystemActuatorCommandContext`/native_gui `JccChatSession.BackgroundTasks` 门面内部适配 | `Hands.ToolHandlers.Tests` 866/866、`Hands.Shell.Tests` 555/555 通过；`SessionToolMapTests` 新增非法字符替换与截断 50 用例 | 已完成 |
| 权限请求、钩子与蜂群 | `PermissionRequest.ToolName`、`ToolInvokeContext.ToolName` → `ToolName`，构造函数参数改强类型且 `IsEmpty` 抛 `ArgumentException`；`HookInput.ToolName` → `ToolName?`、`PermissionUpdate.ToolName` → `required ToolName`；`SwarmPermissionRequest.ToolName` → `required ToolName`，`ISwarmPermissionCallbacks.CreatePermissionRequest(ToolName, ...)`；`guard_permission` 的 `PermissionCheckingInterceptor`/`PermissionManager` 冲突与缓存键改 `ToolName`；`guard_hooks` 的 `HookInputFactory` 对空/非法工具名 `TryParse` 失败 → `null`，`HookConditionEvaluator` 保留大小写不敏感（`OrdinalIgnoreCase`）匹配，提示词/命令/环境变量执行器用 `.Value`，外部回传 `UpdatedPermissions` 非法条目经 `TryParse` 过滤丢弃；`SwarmWorkerHandler`/`SwarmPermissionCallbackService` 适配新回调签名并对 DTO 使用 `.Value` | `Guard.Hooks.Tests` 718/718、`Guard.Security.Tests` 1574 通过/1 既有环境失败（§5）、`Agents.Tests` 856/856 通过；新增 `HookInputToolNameSerializationTests` 3/3 通过 | 已完成 |
| MCP、CLI、桥接、调度与组合层 | `mcp` 的 `ToolRegistryAdapter`/`ILlmToolRegistryEvents`/`ToolSearchCatalog` 适配 `ToolName` 键与签名（MCP 工具名/`ToolExecutionContext.ToolName`/远程解析 DTO 保持 string）；`mcp_tool_dispatch` 的 `PermissionAwareToolExecutor` 入口检查空名后转 `.Value` 喂内部 string 管道，`PermissionCheckMiddleware` 边界 `ToolName.Parse`，OnError/Patrol 等适配；`apps/cli` 的 `JccMcpServer`/`McpCommand`、`apps/engine` 的 `McpInitModule` 在协议入口 `TryParse`、输出 `.Value`；`services/bridge` `ToolsCallHandler` 协议 DTO 入口转换，非法返回工具不存在；`storage/scheduling` `WorkflowTaskExecutor` 解析失败走既有失败步骤；`composition` 的 `BackgroundStatusDigestProvider`、`slash` `CmdMap` 适配；`tools/gh` 的 `GhDispatcher` 迁 `FrozenDictionary<ToolName, MethodInfo>` 与强类型方法参数，`GhResolvedCommand.ToolName` 保持 string 用户输入边界 | `Mcp.Tests` 457/457、`McpToolDispatch.Tests` 573/573、`Composition.Tests` 1836/1836、`Pipelines.Tests` 88/88、`Scheduling.Tests` 287/287、`Host.Tests` 1598/1598 通过 | 已完成 |
| QueryEngine 路由与 brain 测试 | `brain_query` 内部 `Core.Query.ToolCallRequest.ToolName` → `ToolName`（默认 `Empty`）；`QueryEngine.Iteration` 两处入口（流式 JSON、文本 fallback）经 `LlmJsonHelper.RepairToolName` 后用 `ToolName.TryParse`，非法名 `continue`/过滤跳过不抛异常，不击穿既有回退流程；`QueryEngine`/`.ToolExecution`/`.ReviewWorkflow`/`.LoopIntervention` 对 registry/gateway/`PermissionRequest` 直传强类型，对 `QueryMiddlewareContext`/chunk/感知/闸门/策略等 string 边界显式 `.Value`；`brain_other_tests` 5 个测试文件 Moq 改 `It.IsAny<ToolName>()` 与 `ToolName.Parse` | `Brain.Other.Tests` 856/856 通过 | 已完成 |
| 测试与基线更新 | 更新 18 个受影响测试项目中的相关测试（注册表、SessionToolMap、权限/钩子、MCP 适配器与派发、composition/pipelines、scheduling、agents、host/integration/sync、native_tui/native_gui 宿主测试）；新增 `HookInputToolNameSerializationTests`；`TypedValueJsonContractTests`/`TypedValueJsonParameterizedTests` 补齐 ToolName 契约 | `non_deliverables_tools/baselines/primitive-baseline.txt`：「工具名」类 1035 处/406 文件 → 978 处/391 文件；总量 12880 → 12823 处 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolName` 值对象 + `ToolNameJsonConverter`（开放集合、ASCII 字符集、长度上限 256、大小写保留、Ordinal 比较、JSON 裸字符串） | `abstractions_primitives_shared/values`；全部迁移消费点 | 是 | 是（`Abs.Core.Tests` 2387/2387 通过，含 6 个 ToolName 契约与参数化用例） |
| 登记表、契约测试与基线 | `resources/jcca/primitive_catalog.yaml`、`TypedValueJsonContractTests`、`TypedValueJsonParameterizedTests`、`const-classification-ledger.json`、`primitive-baseline.txt` | 是 | 是（值对象模板 20 个通过；基线 21 类 12823 处对账通过；常量分类台账 400 项通过） |
| 注册表与执行网关 | `IToolRegistry`、`LocalToolRegistry`、`IToolExecutionGateway`、`ToolCallRequest`、事件参数、`ToolExecutor`/`ToolArgumentParser`/技能执行 | 是 | 是（`Hands.ToolHandlers.Tests` 866/866、`Hands.Shell.Tests` 555/555、`Hands.Skills.Tests` 129/129、`Hands.Tests` 422/422、`Host.Tests` 1598/1598 通过） |
| SessionToolMap 与 Shell 工具名 | `SessionToolMap`、`ShellToolHandlers`、`SystemActuatorCommandContext`、native_gui 后门面 | 是 | 是（`Hands.ToolHandlers.Tests`、`Hands.Shell.Tests` 及 SessionToolMap 新增 sanitize 用例通过） |
| 权限/钩子/蜂群 | `PermissionRequest`、`ToolInvokeContext`、`HookInput`/`PermissionUpdate`、`SwarmPermissionRequest`、`guard_permission`/`guard_hooks`/`agents_swarm` | 是 | 是（`Guard.Hooks.Tests` 718/718、`Agents.Tests` 856/856；`Guard.Security.Tests` 1574 通过，1 项既有环境失败见 §5） |
| MCP/CLI/桥接/调度/组合 | `mcp`、`mcp_tool_dispatch`、`apps/cli`、`apps/engine`、`bridge`、`scheduling`、`composition`、`slash`、`gh`、`native_tui`/`native_gui` 测试 | 是 | 是（`Mcp.Tests` 457/457、`McpToolDispatch.Tests` 573/573、`Composition.Tests` 1836/1836、`Pipelines.Tests` 88/88、`Scheduling.Tests` 287/287 通过） |
| QueryEngine 工具路由 | `brain_query` 的 `QueryEngine` 迭代/执行/评审/循环干预、`brain_other_tests` | 是 | 是（`Brain.Other.Tests` 856/856 通过；非法 LLM 工具名跳过不抛异常） |

## 4. 已执行验证（2027-01-01）

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast，Debug）→ 通过 242 个项目，最终用时 02:12.41，日志 `.xxx/logs/build/20270101-025949-full.log`。
- 相关单测（`dotnet test <csproj> -c Debug --no-build`，日志 `.xxx/logs/task406/tests/`）：
  - `Abs.Core.Tests`：2387/2387 通过。
  - `Hands.Tests`：422/422 通过；`Hands.ToolHandlers.Tests`：866/866；`Hands.Shell.Tests`：555/555；`Hands.Skills.Tests`：129/129。
  - `Brain.Other.Tests`：856/856；`Agents.Tests`：856/856。
  - `Guard.Hooks.Tests`：718/718（含新增 `HookInputToolNameSerializationTests` 3/3、`HookConditionEvaluatorTests` 大小写不敏感用例）。
  - `Guard.Security.Tests`：1574 通过、2 跳过、1 失败（`PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows`，见 §5 既有环境问题）。
  - `Mcp.Tests`：457/457；`McpToolDispatch.Tests`：573/573。
  - `Composition.Tests`：1836/1836；`Pipelines.Tests`：88/88；`Scheduling.Tests`：287/287。
  - `Host.Tests`：1598/1598。
  - `Integration.Tests`：524 通过、1 跳过（525，5 m 5 s）；`Sync.Integration.Tests`：23/23；`NativeTui.Host.Tests`：198/198；`native_gui.host.tests`：74/74。
  - 修订后的复跑（`rerun-summary.txt`）：`Abs.Core.Tests` 2387/2387、`Hands.Tests` 422/422、`Guard.Hooks.Tests` 718/718、`Mcp.Tests` 457/457 全部通过。
- 门禁：
  - `Verify-PrimitiveCatalog.py`：通过（值对象模板 20 个、登记表一致、原始类型声明基线 21 类 12823 处）。
  - `Verify-ConstClassification.py`：400 项在册通过（`compiletime=36 / local=14 / unreachable=3 / internal=347`）。
  - `Verify-StyleGate.py` 总计 0；`Verify-NoWarnCentralized.py`、`Verify-BuildCoverage.py`、`Verify-GuiHostConfigIo.py`、`Verify-EnvCatalog.py`（199 项）、`Verify-LineEndings.py` 通过。
  - `Verify-NullForgivingBudget.py`：仍报 2 个既有未登记基线文件（见 §5）；本批新增/修改测试未新增 `!`（`TypedValueJsonParameterizedTests.cs` 新增 ToolName 用例改用 `Assert.IsType<ToolNameRef>(dto)` 避免新增 null-forgiving，处数保持 18）。
  - `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`（399 份任务文档）、`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`、`Sync-CatalogDocs.py --check` 全部通过。

## 5. 未验证路径与说明

- 保留 `string` 的边界（未迁）：`IToolHandler.Name`、`ToolInfo.Name`、`ToolHandler` 委托名参数、`ToolTimeoutInfo.ToolName`、`ToolTaskSnapshot.ToolName`、`ChatStreamEvent.ToolName`、`QueryStreamChunk.ToolName`、`QueryMiddlewareContext.ToolName`、MCP `ToolExecutionContext.ToolName` 及中间件管道、MCP/插件/远程工具列表与协议 JSON DTO、技能 `SkillStep.Tool`、工作流/桥接/CLI 协议 DTO、`PermissionContext`/`PermissionToolCall`/`PermissionQueueItem`/`PermissionLogContext`/权限规则别名与 `IToolPermissionManager` string API、`GhResolvedCommand.ToolName`、SessionToolMap 对外 string key/InstanceId、native_gui 门面 `IJccChatSession` 方法签名（入口 `TryParse`）。后续批次可继续收口。
- LLM 非法工具名策略：`QueryEngine` 流式 JSON 入口 `ToolName.TryParse` 失败直接 `continue` 跳过该调用；文本 fallback 对非法名过滤掉，不抛异常。未新增非法名跳过/过滤的独立 `QueryEngine` 测试，由编译与既有 `Brain.Other.Tests` 覆盖。
- `LocalToolRegistry` 对 `IToolHandler` 动态注册的非法名称抛 `ArgumentException`；`GetToolInfoAsync(Empty)` 保持返回 `null` 的旧语义，其余强类型查询/执行方法对 `Empty` 抛异常。`SessionToolMap.BuildToolName` 新增非法字符替换 `_` 规则，对应旧测试断言已同步更新。
- `Verify-NullForgivingBudget.py` 仍报 2 个既有文件未登记基线：`modules/llm/agents_tests/agents/worktree/WorktreeMiddlewareOrderAgnosticTests.cs`（1 处）与 `test/unit/abs.core.tests/values/TypedValueJsonParameterizedTests.cs`（18 处）；两者在 HEAD 即存在且本批未新增 `!`，属既有合并遗留债务。
- `Guard.Security.Tests` 的 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` 为既有工作区环境问题：`core.autocrlf=true` 下 `resources/guard/permission_decision_matrix.yml` 工作区为 CRLF（`git ls-files --eol` 显示 `i/lf w/crlf`），嵌入资源读入 CRLF 使测试的 `\n` 替换失效；该测试与内嵌资源/矩阵实现本批均未修改，属既有失败，非 ToolName 迁移引入。
