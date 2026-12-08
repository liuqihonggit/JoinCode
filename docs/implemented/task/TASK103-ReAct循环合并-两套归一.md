# TASK103 — ReAct 循环合并：两套归一

- 状态：implemented（2026-11-21 完成，S1-S13）
- 日期：2026-11-21
- 来源：TASK102 用户决策"一套规则 + 合并立项（推荐）"
- 关联 ADR：[0159](../../archived/adr/architecture/0159-round-gate-turn-termination.md)、[0160 并行工具执行](../adr/architecture/0160-query-engine-parallel-tool-execution.md)
- 结果：ChatService 与 QueryEngine 只保留一条 ReAct 循环（`QueryLoopMiddleware` 为 query 后端桥接），legacy 执行器归档至 `.xxx/task103_legacy_archive/`；并行工具执行按 ADR 0160 在 QueryEngine 内恢复。

## 现状（证据）

| 循环 | 位置 | 消费方 |
|------|------|--------|
| `QueryEngine` | `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs` | 主代理（`EngineAgentFactory`）、子代理、工作流、`-p` |
| `QueryLoopMiddleware` | `modules/cognition/brain_context_services/chat/core/QueryLoopMiddleware.cs` | `ChatService.StreamWithEventsAsync`：GUI/TUI 回退路径（`SessionController` 无主代理时）、slash 命令（如 `AskClarifyCommand`）、Bridge `MessageHandlers` |

两套循环都实现"无工具调用 → 收尾"，并各自维护：

- 空响应干预（QueryEngine `IEmptyResponseTracker` / QueryLoop `IEmptyResponseTracker`）
- 循环检测（QueryLoop `InformationEntropyGuardian`；QueryEngine 无）
- Stop hook 回灌（QueryEngine `StopHookBlockingMessages`；QueryLoop 无）
- 轮次闸门（TASK102 已抽为 `RoundGatePolicy` 单源）

## 能力矩阵

| 能力 | QueryEngine | QueryLoopMiddleware |
|------|-------------|---------------------|
| 流式工具执行（并发分类） | ❌ | ✅ `StreamingToolExecutor` / Actor 版 |
| 轮内 steer 注入 | ❌ | ✅ `ISteerInputMailbox` |
| 子代理事件通道 | ❌（回合级在 SessionController） | ✅ `SubAgentEventChannel` |
| LLM 输出循环检测 + 三级干预 | ❌ | ✅ `InformationEntropyGuardian` + `LoopInterventionMiddleware` |
| 空响应/异常输出干预 | ✅（空白响应 + XML fallback，S6） | ✅（空响应 + XML 标签输出） |
| Stop hook 阻断回灌 | ✅ | ❌ |
| 结构化输出合成工具 | ✅ | ❌ |
| 迭代重试/退避 | ✅ | ❌（交给外层） |
| Token/USD 预算中间件 | ✅（query-pipeline） | ✅（chat-pipeline） |
| 内容替换/历史裁剪 | ✅ | ❌（chat 侧由 compact 管线承担） |
| 上下文预算守卫（ADR 0156） | ✅（S8 请求前守卫） | ✅（GuardContextBudget） |
| 轮次闸门 | ✅ | ✅（TASK102 共享策略） |
| 事件协议 | `QueryStreamChunk` | `ChatStreamEvent` |

结论：两边各有独有能力，**不能直接删任何一边**。合并方向应为 **ChatService 收敛到 QueryEngine**（query2 是 TS 对齐目标），把 ChatService 循环的独有能力迁入 QueryEngine 后再下线旧循环。

## 迁移步骤（建议）

1. **规则单源冻结（已完成）**：闸门（`RoundGatePolicy`）、循环上限（`LoopLimits`：`JCC_MAX_TOOL_CALL_ITERATIONS` / `JCC_MAX_STOP_HOOK_REPLY_ROUNDS`）已抽为共享单源；新规则禁止写进任一循环。
   - 已完成证据：TASK102 第二轮，两套循环共同消费，单测覆盖默认/覆盖/非法回退。
2. **事件适配层（已完成）**：`QueryStreamChunkAdapter`（`modules/abstractions/abstractions_interfaces/interfaces/llm/QueryStreamChunkAdapter.cs`）覆盖全部 chunk 类型；`JCC_CHAT_LOOP_BACKEND=legacy|query` 开关（`ChatLoopBackendPolicy`）曾用于灰度，S9 旧循环归档后随 legacy 一并移除（2026-11-21）。
   - 映射决策：`Error → SystemNotice`（失败原因上屏，不静默丢弃）；`ThinkingEnd` 无对应事件返回 null；`Complete → Done` 透传 usage/model/stopReason。
   - 单测：`QueryStreamChunkAdapterTests`（全类型映射）+ `ChatLoopBackendPolicyTests`（默认值/别名/非法回退）。
3. **能力迁移（部分完成）**：
   a. 流式工具执行器迁入 QueryEngine（或作为 QueryEngine 中间件）— ❌ 未迁（`JCC_ACTOR_TOOL_EXECUTOR` 仍仅 chat legacy 使用）。
   b. steer 邮箱与子代理事件通道迁入 QueryEngine — 🟡 子代理事件已由适配层合流；steer 仅步首注入（循环内 drain 待补）。
   c. 循环检测 + 三级干预（软提示/硬撤回重连/压缩）迁入 QueryEngine 中间件 — 🟡 检测已在适配层复现，三级干预仍由 chat 管线 `LoopInterventionMiddleware` 消费。
4. **默认切换 + 旧循环归档（已落地）**：`ChatService.StreamWithEventsAsync` 只路由 `IQueryEngine`（S9 移除 legacy 分支与开关）；GUI 同源会话 E2E 通过；native_gui 真机人工验收 ○ 待补。
5. **下线旧循环（已完成，S9）**：`QueryLoopMiddleware` 仅保留 query 桥接；legacy 循环与执行器/处理器归档到 `.xxx/task103_legacy_archive/`，legacy 测试同步归档，round gate 等价测试由 QueryEngine 套件承担。
6. **统一终止策略对象**：把闸门/空响应/循环检测/Stop hook 的优先级与计数收敛到一个 `TurnTerminationPolicy`，两阶段迁移期由新旧循环共同消费。

## S4 灰度接线（已实现，默认关闭）

- `QueryLoopMiddleware` 整轮循环委托 QueryEngine（S9 起为唯一实现，无 legacy 回退）。
- 历史去重：ChatPreprocessor 已落库当前用户消息 → 快照剥离末尾同内容 user 消息，QueryEngine 重新加入；结束后按角色把增量回写 `IChatContextManager`（跳过重复 user）。
- 事件：`QueryStreamChunkAdapter` 全类型映射；Complete 截留为最终 Done；Error → SystemNotice。
- 流式修复：QueryEngine 原先把整轮 Content 聚合后才入队（GUI 首末分片时间差≈0）；现改为收到即入 `OutputChunks`，并以 `HasEmittedStreamContent` 禁止"部分输出后整轮重试"造成重复文本。
- 子代理事件：回合级 `SubAgentEventChannel` 作用域 + 50ms 轮询合流（对齐旧循环）。
- 执行设置：`QueryOptions.ExecutionOverrides` 透传 ChatOptionsFactory 产物（温度/思考/延迟工具/PromptCacheKey 等）；`ApplyExecutionOverrides` / `CloneExecutionSettings` 保证 model/effort 覆盖不丢其余字段。
- 循环检测：工具调用序列 + 纯文本指纹在适配层复现，下游 `LoopInterventionMiddleware` 继续消费 LoopDetected。
- 轮内 steer（S5）：`QueryOptions.OnIterationStart` 在每次 LLM 请求前把邮箱内输入写入实时历史并排队 `SteerInput` 事件；`HasPendingIterationInput` 在收尾前发现待注入时继续一轮。
- 单测：`QueryLoopQueryBackendTests`（4）+ `QueryExecutionOverridesTests`（2）+ `QueryIterationInputTests`（2）。

## S6 XML fallback 迁移（已实现）

- 抽象层新增 `TextToolCallFallback.cs`（`ITextToolCallFallbackParser` + 调用/结果 DTO）；`TextToolCallParserChain`（chat 域）双 `[Register]` 暴露接口实现，query 域不反向引用 chat。
- 共享干预文案 `OutputInterventionPrompts`（abstractions.utils）：可疑 XML 标签检测 + 纠正提示词 + 上限 3，chat 循环（`QueryLoopMiddleware` / `MalformedOutputTracker`）与 QueryEngine 同源消费。
- QueryEngine 无工具调用分支新增 `ApplyTextToolCallFallback`：协议层 0 调用 → 文本解析（成功则替换为剩余纯文本并执行工具）；解析失败且含可疑标签 → 注入 `<system-reminder>` 纠正提示并 `RequestsAnotherTurn` 再来一轮；超 3 次上屏警告放行收尾。
- 工具路径 assistant 消息保留工具块外纯文本（`AddToolResultToHistory(..., assistantContent)`），对齐 chat 循环。
- 单测：`QueryEngineTextFallbackTests`（3）覆盖解析成功执行/纠正回灌/超限强制结束。

## S7 取消语义对齐（已实现）

- `ExecuteToolAsync` 不再把取消吞成"工具调用失败"错误结果：`OperationCanceledException` 且令牌已取消 → 原样上抛。
- 工具执行循环改为下标遍历，`ExecuteToolAsync` / ToolCallEnd / `AddToolResultToHistory` 包在 `when (cancellationToken.IsCancellationRequested)` 捕获中：取消时 `WriteAbortedToolResults` 为当前及剩余调用补写 `assistant + "(aborted)"` 结果后重抛（对齐 chat 循环 `ToolExecutionHandler.WriteAbortedToolResultsAsync`）。
- 单测：`QueryEngineCancellationTests`（1）断言取消后历史含 2 条 aborted 结果且每条前有 assistant 工具调用消息。

## S8 请求前上下文预算守卫（已实现）

- 新增 `PreRequestBudgetGuardMiddleware`（query 域 `IQueryMiddleware`）：`BeforeIterationHooks` 每轮 LLM 请求前用 ADR 0156 内容类型感知估算（CJK 1.5 字/token、非 CJK 4 字/token、每条消息 +4）对比 `IChatContextManager.GetContextMaxTokens()`。
- 分级处理：≥0.7 预防性裁剪到 65% 窗口；≥1.0 紧急裁剪到 50%；依赖缺失（无 `IHistorySnipService`/`IChatContextManager`）时不注册钩子。
- 补位关系：`HistorySnipMiddleware` 只在工具调用后触发，单轮内工具输出突增会漏检；本中间件在请求前兜底（对齐 chat 循环 `GuardContextBudget`）。
- 单测：`PreRequestBudgetGuardTests`（4）覆盖阈值以下不裁剪/预防性/紧急/依赖缺失。

## 默认翻转（2026-11-21，已落地）

- `ChatLoopBackendPolicy.Read()` 未设置/非法值 → `Query`；`JCC_CHAT_LOOP_BACKEND=legacy` 曾作为逃生开关，S9 归档 legacy 后随开关一并删除。
- 翻转依据：S6/S7/S8 已关闭 query 后端能力差距；GUI 回退与 slash 共用 `ChatService.StreamWithEventsAsync` 路径且默认模式 E2E 通过；bridge `mainAgent` 路径不经 ChatService，不受开关影响。
- 未覆盖项：slash 独立宿主 E2E（宿主 `SkipProviderConfig=true`）与 native_gui 真机人工验收 ○ 待用户。

## S9 旧循环归档（已落地）

- `QueryLoopMiddleware` 重写为纯 query 桥接：构造依赖收敛为 notification/telemetry/contextManager/queryEngine + 可选 services/loopDetection/steerMailbox；删除 legacy 循环、流式工具执行分支、空响应干预、闸门回灌、fallback 解析与预算守卫等约 600 行（archive 副本 `.xxx/task103_legacy_archive/QueryLoopMiddleware.full.20261121.del`）。
- 归档文件（`.xxx/task103_legacy_archive/`）：`LLMInvocationHandler`、`ToolExecutionHandler`、`StreamingToolExecutor`、`StreamingToolExecutorActor`、`ToolConcurrencyClassifier`、`ChatToolOrchestrator`、`IChatToolOrchestrator`、`MalformedOutputTracker`/`IMalformedOutputTracker`、`ChatLoopBackendPolicy` 及其对应测试（`QueryLoopMiddlewareTests`/`RoundGateEnforcementTests`/`StreamingToolExecutor*Tests`/`ToolConcurrencyClassifierTests`/`ChatLoopBackendPolicyTests`）。
- 开关清理：`JCC_CHAT_LOOP_BACKEND`、`JCC_ACTOR_TOOL_EXECUTOR` 枚举成员删除；`QueryLoopServices` 移除 `TextToolCallParserChain`/`MalformedOutputTracker`/`ContentReplacer`/`FileContextService` 四个仅 legacy 使用的可选服务。
- 行为变化：`UseStreamingToolExecution` / `MaxParallelToolExecution` 设置随执行器归档一并从 `ToolExecutionSettings` 删除（query 后端按非流式顺序执行）；`LoopInterventionMiddleware` 保留（消费 query 事件流的 LoopDetected）。
- 验证：`Brain.Context.Tests` 935 通过（legacy 套件归档后统计）、`Brain.Other.Tests` 498 通过、默认模式 MockServer E2E 3/3、`Build-AllDomains` 全绿。

### 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `QueryStreamChunkAdapter`（abstractions.interfaces） | `QueryLoopMiddleware.RunQueryBackendAsync` + `AgentStreamChunkAdapter` 同级协议桥 | ✅ | ✅ S11 native_gui 真机 DSH RPC（文本 3 分片流式上屏 + Done） |
| `ChatLoopBackendPolicy` + `JCC_CHAT_LOOP_BACKEND` | `QueryLoopMiddleware.InvokeAsync` 分支（默认 query，legacy 逃生） | ✅（S9 已删除，双后端灰度结束） | — 能力随 S9 归档移除 |
| 历史去重与增量回写 | `BuildQueryHistoryAsync` / `PersistQueryDeltaQuietlyAsync` | ✅ | ✅ S11 真机第二轮请求携带首轮 tool result（MockServer Request #1） |
| 轮内 steer 注入 | `QueryOptions.OnIterationStart` / `HasPendingIterationInput` + `DrainSteerIntoQueryHistoryAsync` | ✅ | ❌ 未走 ADR 0080 真机 exe；单测覆盖步首注入/事件/落库与收尾继续 |
| 子代理事件合流 | `ConsumeQueryBackendAsync` + `SubAgentEventChannel` | ✅ | ❌ 未走 ADR 0080 真机 exe；`SubAgentEventStreamE2ETests` query 2/2 通过 |
| 闸门/执行设置透传 | `BuildQueryOptions` + `ApplyExecutionOverrides` | ✅ | ❌ 未走 ADR 0080 真机 exe；单测已覆盖设置透传/model 覆盖不丢字段 |
| 流式增量输出 | `QueryEngine.ExecuteIterationInternalAsync` 即收即入队 | ✅ | ✅ S11 native_gui 真机 DSH RPC（MockServer 3 个文本分片逐段上屏） |
| 文本工具调用 fallback | `ITextToolCallFallbackParser`（abstractions.interfaces）+ `TextToolCallParserChain` 实现 + `QueryEngine.ApplyTextToolCallFallback` | ✅ | ❌ 未走 ADR 0080 真机 exe；`QueryEngineTextFallbackTests` 3 通过 + 两后端 MockServer E2E 回归通过 |
| 异常输出干预同源 | `OutputInterventionPrompts` 被 `MalformedOutputTracker` / `QueryLoopMiddleware` / QueryEngine 共同消费 | ✅ | ❌ 未走 ADR 0080 真机 exe；单测覆盖纠正回灌与超限放行 |
| 取消语义对齐 | `QueryEngine.ExecuteToolAsync` 取消上抛 + `WriteAbortedToolResults` | ✅ | ❌ 未走 ADR 0080 真机 exe；`QueryEngineCancellationTests` 通过 + query 模式 E2E 回归通过 |
| 请求前预算守卫 | `PreRequestBudgetGuardMiddleware`（BeforeIterationHooks + IHistorySnipService + IChatContextManager） | ✅ | ❌ 未走 ADR 0080 真机 exe；`PreRequestBudgetGuardTests` 4 通过 + query 模式 E2E 回归通过 |
| 并行工具执行（ADR 0160） | `IToolConcurrencyClassifier` + `QueryEngine` 合批 + `ReadOnlyCommandProbe` 注册 | ✅ | ✅ S13 `jcc -p` 真机：`[TOOL-PARALLEL] batch=2 tools=grep,read`，两工具均 OK，次轮正常收尾 |

### 验证记录（2026-11-21）

| 验证项 | 结果 |
|--------|------|
| `Brain.Context.Tests` 全量 | 976 通过（含 S5 后新增用例，最新全量见提交记录） |
| `Brain.Other.Tests` 全量 | 499 通过（流式改造后 Query 子集 230 通过） |
| steer 专项 | `QueryLoopQueryBackendTests` 4 通过 + `QueryIterationInputTests` 2 通过 |
| `StreamingIncrementalE2ETests`（MockServer + GUI 同源会话） | query 模式通过；legacy 模式通过 |
| `SubAgentEventStreamE2ETests` | query 模式 2/2 通过；legacy 模式通过 |
| `jcc slash_call ask` 真机尝试 | ❌ 工具元命令宿主 `SkipProviderConfig=true`，不加载供应商配置，无法连接 MockServer；不构成验收证据 |
| S6 后 `Brain.Other.Tests` 全量 | 504 通过（含 `QueryEngineTextFallbackTests` 3） |
| S6 后 `Brain.Context.Tests` 全量 | 977 通过 |
| S6 后 MockServer E2E（query + legacy 双模式） | `StreamingIncrementalE2ETests` + `SubAgentEventStreamE2ETests` 3/3 通过 ×2 |
| S6 后全仓编译 | `Build-AllDomains.ps1` 全部通过（solution/native_tui/native_gui） |
| S7 后 `Brain.Other.Tests` 全量 | 505 通过（含 `QueryEngineCancellationTests`） |
| S7 后 MockServer E2E（query 模式） | `StreamingIncrementalE2ETests` + `SubAgentEventStreamE2ETests` 3/3 通过（取消路径未破坏泵收尾） |
| S8 后 `Brain.Other.Tests` 全量 | 509 通过（含 `PreRequestBudgetGuardTests` 4） |
| S8 后 MockServer E2E（query 模式） | 3/3 通过（守卫钩子默认不触发，聊天行为无回归） |
| S8 后全仓编译 | `Build-AllDomains.ps1` 全部通过 |
| 默认翻转后 `Brain.Other.Tests` 全量 | 509 通过（`ChatLoopBackendPolicyTests` 默认断言改为 query） |
| 默认翻转后 `Brain.Context.Tests` 全量 | 977 通过 |
| 默认翻转后 MockServer E2E（默认模式） | 3/3 通过（未设置环境变量即 query 后端） |
| 默认翻转后 MockServer E2E（legacy 逃生） | 3/3 通过（`JCC_CHAT_LOOP_BACKEND=legacy`） |
| S9 归档后 `Brain.Context.Tests` 全量 | 935 通过（legacy 中间件/执行器测试随代码归档） |
| S9 归档后 `Brain.Other.Tests` 全量 | 498 通过 |
| S9 归档后 MockServer E2E（唯一 query 循环） | 3/3 通过 |
| S9 归档后全仓编译 | `Build-AllDomains.ps1` 全部通过 |
| S10 自对话实弹（bridge_serve） | PASS：握手/token_delta/tool_call/tool_result/turn_completed 全齐 |
| S10 TUI 双侧自对话（NativeTui.Demo --bridge-selftest） | PASS：跨进程 NDJSON roundtrip |
| S11 GUI 真机自验收（DSH RPC + MockServer） | PASS：请求#0 → bash 工具执行 → 请求#1 带工具结果 → 文本流回合完成 |
| S10 清理后全仓编译 | `Build-AllDomains.ps1` 全部通过 |

### 已知差距（现状）

1. ~~可疑 XML 标签 fallback 解析仍为 chat-only~~ → 已解决（S6：接口下沉 abstractions，QueryEngine 经 DI 消费同一解析链）。
2. ~~上下文预算守卫（ADR 0156 请求前裁剪）为 chat-only~~ → 已解决（S8：query 中间件每轮请求前守卫，按 0.7/1.0 分级裁剪）。
3. ~~流式工具执行~~ → S9 随 legacy 一并归档，设置项成为 no-op，query 后端按非流式顺序执行（原默认行为）；如需恢复流式调度应作为 QueryEngine 新能力单独立项。
4. ~~取消语义差异~~ → 已解决（S7：取消上抛 + `(aborted)` 补写，历史合法性对齐 legacy）。
5. 宿主验收：GUI 同源会话 E2E + **native_gui 真机 DSH RPC 自验收（S11 PASS：流式/工具/权限/结果回灌/二次请求）**；slash 与 GUI 回退共用同一 `ChatService.StreamWithEventsAsync` 路径（slash 元命令宿主 `SkipProviderConfig=true` 无法连 MockServer，缺独立 E2E）；bridge `mainAgent` 路径绕过 ChatService（`SessionController.cs:210`）。GUI 渲染层另有手工冒烟；legacy 回退已不存在，异常需修 query 后端或回滚提交。

## S10 自我验收与残留清理（已落地）

- 自对话实弹：MockServer（LLM 服务端）+ `jcc bridge_serve`（引擎服务端，真实 exe）+ NDJSON 协议客户端（`.xxx/self_accept_bridge.py`）三进程自测。结果：`session_info` 握手 → `turn_started` → `tool_call`(bash) → `tool_result`（echo self-accept 输出正确）→ `turn_completed`；RESULT: PASS。
- TUI 双侧自对话：`NativeTui.Demo.exe --bridge-selftest`（同一 exe 以客户端与 echo 服务端两进程互连）输出 `BRIDGE SELFTEST OK — 跨进程 stdin/stdout 管道 + 行分格 JSON 协议 roundtrip 全部通过`。
- 残留清理：`ToolExecutionSettings.UseStreamingToolExecution` / `MaxParallelToolExecution` 删除（无消费者）；`QueryLoopServices` 删除 `ContentReplacer`/`FileContextService`；`IChatToolOrchestrator`/`ChatToolOrchestrator` 归档后的引用注释全部改为当前实现（网关/QueryEngine）表述。
- 说明：bridge 走主代理 `mainAgent` 路径（QueryEngine 直连），不经 ChatService；ChatService 桥接路径由 MockServer GUI 同源 E2E 覆盖。

## S11 native_gui 真机自验收（DSH RPC，无人工）

- 方式：启动真实 `NativeGui.Host.exe`（env 指向 MockServer），解析 `.jcc/dumps/startup_timing.log` 的 `[DSH-WEB] listening` 端口，通过 DSH RPC 全链路驱动：`settings/mutate`（permission/defaultPreset=bypass）→ `session/create` → `session/prompt`。harness：`.xxx/gui_accept/gui_rpc_accept.py`。
- 证据（PASS）：
  - MockServer Request #0 含用户消息 `run bash echo gui-self-accept`，按脚本返回工具调用；
  - 工具在真实 GUI 进程中执行（bash，ExitCode 0，输出 hello）；
  - Request #1 携带 `[tool] hello ... {"exit_code":0,...}` 工具结果，模型返回文本流（3 chunks），回合完成。
- 结论：GUI 真机路径 `JccChatSession → ChatService.StreamWithEventsAsync → QueryLoopMiddleware → QueryEngine` 的流式、工具调用、权限放行、结果回灌、二次 LLM 调用全部打通。GUI 渲染层另有手工冒烟（截图确认消息/工具卡片上屏）；真机权限对话框也实测出现（标准代理预设下 bash 触发审批）。
- 注意：GUI 的权限预设以持久化设置为准，`JCC_PERMISSION_MODE` 环境变量不覆盖已存预设；自动化验收通过 `settings/mutate` 写 bypass。

## 验收标准

- GUI 回退路径、slash 命令、Bridge 三类宿主的 E2E 场景全部通过，事件序列与旧循环一致（工具开始/结束、文本、Complete）。
- `QueryLoopMiddleware` 删除后，`chat-pipeline` 仍保留非循环类节点（审计/转录/保存上下文），或这些节点迁入 QueryEngine 管线。
- 全仓编译 + 相关域测试全绿；真机 `jcc` 交互与 `-p` 行为一致。

## 风险

- 事件协议差异导致 GUI 渲染回归（需事件适配层 + 快照对比）。
- 流式工具执行迁移影响并发调度与取消语义（需保留现有并发测试）。
- slash 命令对延迟敏感（合并后需实测首 token 延迟）。

## 排除项

- 不在合并任务中引入新功能；闸门等新能力已按共享策略落地。
- 不改变 TS 对齐方向（query2 为目标架构）。

## native_gui 真机验收清单（ADR 0080，默认 query 后端）

> 目的：S9 后 ChatService 只有 QueryEngine 一个循环（无开关、无 legacy 回退），验证真实 exe 下 GUI 回退路径的流式、工具、子代理、取消与异常恢复。
> 全部为真实进程运行，禁止用单元测试替代；每项验收后在下表勾选并记录异常。

### 前置准备

1. 编译（Debug，不做 AOT 发布）：
   ```
   dotnet build native_gui/apps/NativeGui.Host/NativeGui.Host.csproj -c Debug
   dotnet build test/mock/open_ai.mock_server/OpenAI.MockServer.csproj -c Debug
   ```
   exe 路径（实测）：
   - GUI：`artifacts/bin/NativeGui.Host/Debug/net10.0-windows10.0.26100.0/NativeGui.Host.exe`
   - MockServer：`artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe`
2. MockServer 脚本配置（仓库已预置，按场景换用并重启 MockServer）：
   - `.xxx/mockserver_gui_stream.json` — 场景 1：60 词长文本按 word 分片
   - `.xxx/mockserver_gui_tool.json` — 场景 2：`bash` 工具调用 + 收尾文本
   - `.xxx/mockserver_gui_xml.json` — 场景 5：含 `<antml:invoke>` 的异常文本 + 恢复文本
   - 场景 3（子代理）/4（取消）/6（预算）/7（legacy）沿用当前配置或真实供应商即可。
   - 注意：预处理/意图分类可能先消耗一个脚本轮次；工具调用未触发时，在 `scripted_turns` 前补一个文本轮或调大 `default_response`。
3. 启动 MockServer 并记录就绪行端口：
   ```
   artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe --config .xxx/mockserver_gui_stream.json --port 0 --no-open-browser
   ```
   就绪标志：`[OpenAI]   URL: http://localhost:<port>/`
4. 以环境变量启动 GUI（cmd/PowerShell 均可）：
   ```
   set JCC_ENDPOINT=http://localhost:<port>
   set OPENAI_API_KEY=sk-test-gui-accept
   set JCC_VENDOR=openai
   set JCC_MODEL_ID=gpt-4o
   rem GUI 权限以持久化预设为准（JCC_PERMISSION_MODE 不覆盖已存预设）；自动化请用 settings/mutate 写 permission/defaultPreset=bypass
   set JCC_DEBUGLOG=1
   artifacts/bin/NativeGui.Host/Debug/net10.0-windows10.0.26100.0/NativeGui.Host.exe
   ```

### 验收场景

| # | 场景 | 操作 | 期望 | 观察点 |
|---|------|------|------|--------|
| 1 | 流式增量 | 发送"给我讲一个很长的故事" | 文本逐段上屏（非整块一次性出现），结束后有 Done | 首 token 延迟、末 token 时间；日志 `[LOOP-QUERY]` |
| 2 | 工具调用 | 发送"用 Bash 执行 echo hello" | 工具开始/结束事件、结果回填、模型继续收尾 | `ToolCallStart/ToolCallEnd`、无重复文本 |
| 3 | 子代理事件 | 发送需要 fork 子代理的任务 | 子代理进度事件实时显现 | `SubAgentEventChannel` 50ms 合并无丢失 |
| 4 | 取消（Esc/中断） | 长工具执行中打断 | 回合停止，无崩溃；历史保持合法（可继续下一轮对话） | 日志无未捕获异常；下一轮请求不报 tool_calls 无结果 |
| 5 | XML fallback 干预 | MockServer 脚本返回含 `<antml:invoke ...>` 的文本 | 自动解析执行或注入纠正提示后继续；连续 3 次后警告结束 | 日志 `[XML-FALLBACK]` |
| 6 | 预算守卫 | 构造接近窗口的历史（重复长对话/大工具输出） | 请求前自动裁剪，不出现 `prompt_too_long` 崩溃 | 日志 `[BUDGET-GUARD]`（阈值以下不出现属正常） |
| 7 | 长会话稳定性 | 连续多轮对话 + 工具调用（≥10 轮） | 无内存/事件丢失；每轮 Done 正常；历史条数单调增长 | 日志 `[LOOP-QUERY]` 每轮一条；无异常栈 |

### 回退与报告

- 任一场景失败：记录场景号 + 日志片段（grep `[LOOP-QUERY]` / `[XML-FALLBACK]` / `[BUDGET-GUARD]` / 异常栈）并反馈；legacy 回退已随 S9 归档移除，修复方向为修正 query 后端或回滚对应提交。
- 通过后：本表勾选，作为“已验收”证据回填四列验收表对应行的最后一列。

### 验收记录（○ 待用户填写）

| # | 场景 | 结果（✅/❌） | 备注（日志/耗时/截图路径） |
|---|------|--------------|------------------------------|
| 1 | 流式增量 | ○ | |
| 2 | 工具调用 | ○ | |
| 3 | 子代理事件 | ○ | |
| 4 | 取消 | ○ | |
| 5 | XML fallback 干预 | ○ | |
| 6 | 预算守卫 | ○ | |
| 7 | 长会话稳定性 | ○ | |

## S12 — MCP 服务端 ↔ 外部客户端真机自测（2026-11-21）

> 目的：验证 `jcc mcp_serve`（Streamable HTTP, 2025-11-25 协议）作为真实服务端与独立 HTTP 客户端（Python 标准库，`.xxx/mcp_accept/mcp_client.py`）全链路通讯，不使用单元测试替代。

### 命令与结果

| 步骤 | 命令/请求 | 结果 |
|------|-----------|------|
| 启动服务端 | `jcc mcp_serve --transport http --port 9915 --token accepttoken123 --await 900`（`JCC_PERMISSION_MODE=bypass`） | 启动横幅显示 `暴露 369 个工具`，token 打印成功 |
| initialize | POST `/mcp/` + `Authorization: Bearer` | 200；`protocolVersion=2025-11-25`、`serverInfo=jcc-mcp/1.0.0`、instructions 含 369 个工具 |
| initialized 通知 | `notifications/initialized` | 202（无响应体，符合规范） |
| tools/list | `tools/list` | 200；369 个工具（file_insert_lines / grep / search_code / task_list …） |
| tools/call | `tools/call get_process_info {}` | 200；`isError=false`，返回真实电脑名/PID/父进程链 |
| 鉴权拒绝 | 无 Authorization 头发 initialize | 401 + `WWW-Authenticate: Bearer realm="mcp"` + 中文引导文案 |
| 默认权限（非 bypass） | `tools/call get_process_info` | 200 + `permission_denied(PD002)`，非交互环境拒绝符合预期 |
| 端口占用 | 同端口再启一个 `mcp_serve` | 退出码 1，输出「请更换 --port 指定其他端口，或停止占用该端口的进程后重试」 |

### 自测发现并修复的问题

1. **initialize 暴露 0 个工具**：`ExecuteServeAsync` 在插件后台链完成前计数（`GetCountAsync`），instructions 与启动横幅显示 `暴露 0 个工具`，而 tools/list 实际返回 369。修复：计数前 `await McpPluginBootstrapHandle.Completion`，插件失败仅降级为 Debug 日志、不阻断服务端。
2. **监听失败走致命错误页**：HttpListener 与 TcpListener 降级均失败（如端口被占用返回 WSAEACCES）时，SocketException 逸出到全局致命错误处理器，无引导。修复：`ExecuteServeAsync` 捕获 `SocketException`，输出可操作提示并返回退出码 1。

### 产物

- 外部客户端与证据输出：`.xxx/mcp_accept/mcp_client.py`、`list3.out`、`call3.out`、`.xxx/logs/mcp_serve3.log`。
- 结论：MCP 服务端仅暴露 tools 能力（initialize 能力声明 `tools.listChanged=false`）；本任务循环合并未改动 MCP 协议层，自测通过作为跨进程通讯回归基线。

## S13 — 并行工具执行恢复（ADR 0160，2026-11-21）

> 合并前 ChatService 侧 `StreamingToolExecutor(Actor)` + `ToolConcurrencyClassifier` 提供的并行能力在 S9 归档后丢失，QueryEngine 全部工具串行。本节按 ADR 0160 恢复：并发安全工具合批并行、结果按调用顺序回写、取消补写 aborted。

### 实现要点

| 组件 | 位置 | 说明 |
|------|------|------|
| `IToolConcurrencyClassifier` / `ToolConcurrencyClassifier` | `modules/cognition/brain_query/query2/token_budget/tools/` | `[Register]` 自动注册；消费生成器 `SafeToolNames`；Bash/PowerShell 经 `ReadOnlyCommandProbe` 只读探测；交互工具强制独占 |
| `ReadOnlyCommandProbe` 注册 | `modules/composition/composition/dependency_injection/core/ServiceRegistration.cs` | 委托 `IReadOnlyCommandDetector.CheckReadOnlyConstraints`，避免 brain.query 反向依赖 guard |
| 合批执行 | `QueryEngine.ExecuteCoreLoopAsync` | 连续并发安全调用同批先全部启动、再按原调用顺序逐条 await/回写；非并发安全调用独占批次 |
| 诊断打点 | `QueryEngine` | `[TOOL-PARALLEL] batch=N tools=...`（JCC_DEBUGLOG 控制） |

### 验证记录

| 验证 | 方式 | 结果 |
|------|------|------|
| 红测试 | `QueryEngineParallelToolExecutionTests`（并行互等 / 完成顺序反转 / 并行取消）+ `ToolConcurrencyClassifierTests`（7 项） | 实现前编译红（IToolConcurrencyClassifier 不存在） |
| 绿测试 | `dotnet test Brain.Other.Tests --filter Core.Tests.Query.Parallel` | 10/10 通过 |
| 回归 | `Brain.Other.Tests` 全量 | 508/508 通过 |
| 全仓编译 | `Build-AllDomains.ps1` | solution + native_tui + native_gui 全部通过 |
| 真实 exe | `jcc -p` + MockServer（首轮 `grep`+`read` 双只读调用，次轮收尾文本） | 日志 `[TOOL-PARALLEL] batch=2 tools=grep,read`；两个工具均 `[OK]` 并返回真实结果；次轮请求正常收尾 |
| 风格门禁 | `Verify-StyleGate.py` | 0 findings（顺带修复 native_tui `UltrathinkHighlighter.cs` 遗留文件级 using） |
| E2E 文本解析适配 | `ConversationOutputParser` 改为 pending 列表 + 按工具名 FIFO 匹配（并行批次先集中 `[Tool]` 再按序 `[OK]`） | 新增 3 个解析器测试（批量开始/结果映射、同名 FIFO、原串行行为）；`E2E - Tools` 全组本地 60/60 通过（CI 首轮该组曾因旧解析器误配结果而红） |

## S14 — 后台回调到达即关闭 ask（事件驱动，2026-11-21）

> 现象：后台任务监控运行期间，前台 `ask_user_question` / `confirm_action` 用阻塞 `Console.ReadLine()` 等待输入，期间后台回调无法被处理，表现为“后台死了”。首版用 30 秒空闲超时，用户否决：要求**后台始终可读，只有钩子/回调真正触发时才关闭 ask**，不是到期关闭。

### 设计（默认行为，无开关）

| 项 | 决策 |
|----|------|
| 唤醒条件 | 等待输入期间轮询两条件：输入就绪 → 正常读取；后台通知待处理 → 立即关闭本次提问返回 `Deferred` |
| 无超时 | 用户不输入且无后台回调时，ask 保持等待（原阻塞语义），不按时间关闭 |
| 控制权 | 工具调用正常结束（非错误）；`QueryLoopMiddleware` 在每轮迭代步首排空后台通知并注入查询实时历史，模型可立即看到回调并按引导重问 |
| 回合收尾 | `HasPendingIterationInput` 同时纳入 steer 输入与待处理后台通知，避免模型收尾时通知被留到下一用户回合 |
| 答案语义 | 绝不假定未作答问题的答案；`confirm_action` 明确 `NOT executed`；多问题已答部分放入 `PartialAnswers` |
| 非交互路径 | `TerminalHelper.IsHeadless` 保持原 `FailureResult`；`ForceInteractive + 重定向` 无控制台句柄时（`KeyAvailable` 抛 `InvalidOperationException`/`IOException`）退化为立即读取 |
| 无开关 | 用户明确要求默认行为，不引入 `JCC_*` 开关 |

### 需求落地四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `InteractiveInputWaiter`（`modules/abstractions/abstractions_utils/core/misc/InteractiveInputWaiter.cs`）轮询输入就绪/后台唤醒信号，无超时 | `TerminalInteractiveService.WaitForInputOrDeferAsync`（CLI 所有 ask 提示） | ✅ | ✅ 单元测试 6/6（就绪/信号/优先级/轮询/取消） |
| `AskUserQuestionResult.Deferred/PartialAnswers/DeferredResult`（`InteractiveModels.cs`） | `TerminalInteractiveService`、`UserInteractionToolHandlers` | ✅ | ✅ 编译 + 处理器测试 |
| `TerminalInteractiveService` 注入 `IAgentNotificationQueue`，等待输入期间检测待处理通知，到达即返回 `Deferred`（单选/多选/自由输入/多问题逐题） | `UserInteractionToolHandlers.AskUserQuestionAsync` / `ConfirmActionAsync` | ✅ | ⚠️ 真实控制台“等待中后台回调到达”路径需真实 TTY + 后台任务触发，无法无人值守自动驱动；等待器单测 + 处理器映射测试覆盖逻辑 |
| `AvaloniaInteractiveService` 注入 `IAgentNotificationQueue`，DSH 问答卡片挂起期间收到回调即取消卡片并返回 `Deferred` | `DshWebUiWindow.AskUserQuestionsCallback` → `DshUserQuestionBroker.RequestAsync`（取消触发 cancel 帧） | ✅ | ✅ `AvaloniaInteractiveServiceTests` 3/3（回调唤醒/先答后通知/外层取消传播） |
| `TuiAskBridge` + `TuiInteractiveService`（`native_tui/apps/NativeTui.Host/`）— 引擎线程 ask → shell 问答对话框同步桥；`TuiInteractionModule` 注册覆盖 Core Planning 自动首选项占位；未绑定/空问题集返回 Failure 诱导不挂起 | `IInteractiveService`（`UserInteractionToolHandlers.AskUserQuestionAsync/ConfirmActionAsync`）；`EngineSession` 组装点 + `Program` shell 绑定 | ✅ | ✅ `TuiAskInteractionTests` 11/11（单问/多问/多选/取消/Deferred 部分答案/Failure/通知探测） |
| `AskQuestionCoordinator` + `AskQuestionDialogItem` + ReplShell 模态路由（`native_tui/src/NativeTui.Core/repl/`）— 上下/Enter/Space/数字直选/Esc；帧拍通知探测自动 Deferred；回合结束自动取消 | `ReplShell.AskUserQuestions`（引擎后台线程同步阻塞等按键）；`AskQuestionInterruptProbe` 绑定 `TuiAskBridge.HasPendingNotification` | ✅ | ✅ `AskQuestionTests` 15/15 + 全量 NativeTui.Tests 3159/3159 |
| `IBackgroundNotificationHandler.DrainPendingNotificationTexts/HasPendingNotifications` + `QueryLoopMiddleware` 步首注入 | QueryEngine 每轮迭代（`OnIterationStart`）、回合收尾判定（`HasPendingIterationInput`） | ✅ | ✅ `BackgroundNotificationHandlerTests` 4/4 + `QueryLoopQueryBackendTests` 步首注入用例 |
| Deferred → 成功工具结果 + 引导文本（收到后台回调、不得假定答案、处理通知后重问） | QueryEngine 工具结果 → 下一轮迭代注入回调 | ✅ | ✅ `UserInteractionToolHandlersTests` 11/11（含 defer 双路径与部分答案） |

### 验证记录

| 验证 | 方式 | 结果 |
|------|------|------|
| 单元测试 | `dotnet test Abs.Core.Tests --filter InteractiveInputWaiterTests` | 6/6 通过 |
| 单元测试 | `dotnet test Mcp.Tests --filter UserInteractionToolHandlersTests` | 11/11 通过 |
| 单元测试 | `dotnet test Brain.Context.Tests --filter BackgroundNotificationHandlerTests` | 4/4 通过 |
| 单元测试 | `dotnet test NativeGui.Host.Tests --filter AvaloniaInteractiveServiceTests` | 3/3 通过 |
| 单元测试 | `dotnet test NativeTui.Tests --filter AskQuestionTests` | 15/15 通过 |
| 单元测试 | `dotnet test NativeTui.Host.Tests --filter TuiAskInteractionTests` | 11/11 通过（主机全量 162/162） |
| 全量单元测试 | `dotnet test NativeTui.Tests` | 3159/3159 通过（首轮 `RawStdinPumpTests.IncompleteEscapePrefix_AccumulatesAcrossFeeds` 偶发失败，隔离与复跑均通过 — 既有输入泵时序测试，与本项无关） |
| 单元测试 | `dotnet test Brain.Context.Tests --filter QueryLoopQueryBackendTests` | 全绿（含新增步首通知注入用例） |
| 编译 | `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` | 0 警告 0 错误 |
| 全仓编译 | `Build-AllDomains.ps1` | 16 域 + native_tui + native_gui 全部通过 |
| 风格门禁 | `Verify-StyleGate.py` | 0 findings |
| 取消语义修正 | `UserInteractionToolHandlers` 将 `Cancelled` 判定提前到 `!Success` 之前（原顺序导致取消永远落到通用错误） | 取消测试断言更新为 `declined` 并通过 |

### S14 真实 exe 自验收（2026-11-21，无人工）

| 场景 | 方式 | 结果 |
|------|------|------|
| CLI ask 等待中后台回调到达 | pywinpty 真实 PTY 启动探针（TerminalInteractiveService + 真实 AgentNotificationQueue，无输入；1.5s 后入队通知） | 先显示问题与选项；随后输出 `[ask] 检测到后台任务回调，先关闭本次提问返回控制权…`；`PROBE deferred=True`；进程退出 0 |
| 主代理路径回调注入 | MockServer 三轮脚本（后台 echo → 前台等待 2s → 收尾）+ 真实 jcc `--trust -p`（JCC_ENDPOINT 直连） | 后台任务 `RanToCompletion` 后 `[NOTIFY-QUEUE] enqueue`；第 3 次请求历史含真实 `<task-notification><task-id>…</task-id>` 用户消息；`[BACKGROUND-NOTIFY] 轮内注入进入主代理历史`；EXIT=0 |
| native TUI 问答真实按键作答 | 真实 `jcc.exe` TUI（pywinpty 40x120）+ DeepSeek MockServer（首轮 `ask_user_question` 两选项，次轮固定文本），无人工：输入提示后按数字 `2` | 对话框渲染 `Question 1/1` + 选项 + `↑/↓ 移动 · Enter 确认 · Esc 取消`；数字 `2` 提交后工具结果 `User has answered your questions: "请选择部署环境？"="生产"`；次轮文本 `TUI_ASK_ACCEPT_OK` 上屏 |
| native TUI 问答挂起时后台回调唤醒 | 同一 PTY + MockServer 首轮并行 `bash(run_in_background=true)` + `ask_user_question`，**全程无按键** | 对话框已显示后后台任务完成；工具结果自动变为 `A background task notification arrived while waiting for user input. … Do NOT assume any answer … re-ask`（Deferred）；次轮 `TUI_WAKE_ACCEPT_OK` 上屏，无需用户输入 |

#### 自验收发现并修复的根因（关键）

1. **后台任务被中间件提前释放**：`ShellBackgroundMiddleware` 用 `await using var cmdContext`，注册后立即 Dispose，取消进程等待并杀死仍在执行的后台进程，导致完成回调永不触发、通知永不入队（此前所有"后台监控"链路实际是死的）。修复：所有权移交注册表，仅注册失败时 Dispose；新增 `ShellBackgroundMiddlewareTests` 2/2 防回归。
2. **主代理路径绕过 QueryLoopMiddleware**：CLI `-p`/bridge 主路径走 `AgentBase.ExecuteStreamAsync`，通知既不步首注入也不阻止收尾。修复：`AgentBase` 增加 `IterationStartInjector` / `HasPendingIterationInput`（BuildChatOptions 透传），`SessionController` 绑定 `IAgentNotificationQueue`，每轮步首排空并通过 `AgentNotificationQueueExtensions.DrainFormatted` 注入；`AgentBaseRetryNotifierTests` 扩至 4/4。

#### 已知边界（如实记录）

- native_tui 自由输入问答（`AskUserQuestionAsync` 无选项）返回 Failure 并给出“至少需要 2 个选项”的诱导：TUI 对话框只呈现结构化选项，不提供自由文本输入模态（避免与主输入行争抢键盘）。
- native_tui 多选答案以 `", "` 连接后回传；选项标签本身包含该分隔串时会被拆分（当前工具选项标签不含逗号，后续如需支持需扩展 `TuiAskResult` 保留原始选中集合）。
- 后台任务通知入队诊断 `[NOTIFY-QUEUE]`、注入诊断 `[BACKGROUND-NOTIFY]` 保留，受 `JCC_DEBUGLOG` 控制。
- `RawStdinPumpTests` 时序竞态已修复（2026-11-21）：根因是 `Drain` 的 50ms 前缀滞留策略使用真实时钟，测试假设 Feed 与首次 Drain 在此窗口内完成；全量并行调度偶发超窗时 `ESC [` 被强制拆成 `Escape` + `[`。修复：`RawStdinPump` 构造注入 `Func<long>` 时钟（默认 `Environment.TickCount64`，生产行为不变），相关用例改用 `ManualClock` 显式推进，删除 3 处 `Thread.Sleep`；新增 16 轮跨块攒齐回归用例。验证：`RawStdinPumpTests` 19/19 连续 16 轮全绿，NativeTui.Tests 3160/3160。
