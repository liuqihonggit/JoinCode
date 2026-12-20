# DSG067 — 看门狗通知耗尽兜底、GitHub 降级可感知与 StrictYaml 收敛

> 状态：**设计稿 v1（2026-12-20）** · 基线：`54f1d1cb5`（PR #1121 已合并，分支 `w1`）· 编号：DSG067（DSG066 已被 TASK323 占用）
>
> 上游：[ADR 0224](../../implemented/adr/architecture/0224-tool-task-watchdog-and-health-fsm.md)（看门狗与健康状态机）、[ADR 0225](../../implemented/adr/architecture/0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)（证据探针与升级票据）、[ADR 0227](../../implemented/adr/architecture/0227-tool-task-watchdog-modularity-and-notice-chain.md)（看门狗模块化与通知链）、[ADR 0231](../../implemented/adr/architecture/0231-tool-transient-failure-hosted-retry-and-ai-visibility-defense.md)（AI 可见面纵深防御）
>
> 影响面：`ToolTaskWatchdogMonitor` / `ToolTaskWatchdogSource`、`GitHubToolFallback` / `GitHubToolHandlers`（Formatting / Run / RunView / SecretVariable）、`Abstractions.Primitives.Utils` 新增 `StrictYaml`、既有 YAML 数据解析器
>
> 一句话：**通知链耗尽不能静默丢失（转步首必达投影兜底）；GitHub 解析降级不能只有运维日志（在工具最终输出追加模型可见标记）；重复严格 YAML 解析收敛到 `StrictYaml` 单一助手并补 handler 层集成测试。**

---

## 0. 结论（先看这里）

- **现状缺口**
  1. 看门狗通知链 `agent-waker → mailbox` 都 fallback/failed 时只写 `[WATCHDOG] notice exhausted` 诊断（默认 `JCC_DEBUGLOG` 不可见），AI 收不到任何信号；常规 `ScanEventsAsync` 返回事件虽然会在步首投影，但步首事件可能被同键去重压掉，且没有「这次通知实际未送达」这一事实。
  2. GitHub 工具解析失败通过 `GitHubToolFallback.RawJson/Record` 只输出 `[GH-TOOL] degraded ...` 运维日志，工具最终文本与正常汇总无区别；模型把原始 JSON 当成正常结果，无法判断解析已降级。
  3. 至少 12 个 YAML 数据解析器各自复制 `EnsureOnlyKeys` 与数值校验，错误口径/边界不一致，新解析器继续复制的概率高。
- **三项改造**
  - **D1 看门狗通知耗尽可见兜底**：`NotifyAsync` 保留投递轨迹；`exhausted` 时把通知写入 Monitor 的未送达台账（按 taskId 覆盖升级级别）；`ScanEventsAsync`（供 `ToolTaskWatchdogSource` 步首投影）把台账转成独立的 `watchdog-undelivered:{taskId}:{level}` 必达事件（`MustNotify`），并替换同日任务普通事件避免重复；投递成功、终态关单、会话清理均从台账移除。
  - **D2 GitHub 降级模型可感知**：`GitHubToolFallback` 新增 `AsyncLocal` 作用域；`Record/RawJson` 在作用域内收集降级记录并保持诊断行不变；`FormatGhOutput` 与直接调用 summarizer 的 handler 路径用 `scope.Complete(output)` 在最终文本末尾追加一条 `[⚠ 工具降级]` 提示（正常路径不加任何字符，summarizer 直接返回值不变）；`variable_get_parse` 直接原始 body 出口补 `RawBody` 装饰。
  - **D3 StrictYaml 收敛 + 集成测试**：`Abstractions.Primitives.Utils` 新增 `StrictYaml`（`EnsureOnlyKeys` / `RequireBool` / `RequireFiniteDouble` / `RequirePositiveInt` / `RequireNonNegativeInt` / `RequireNonNegativeDouble`），迁移各 YAML 数据解析器的重复 helper；补 `Gh.Tests` handler 层 malformed body 集成测试：非法响应体 → summarizer 降级 → handler 最终文本含模型可见标记，正常响应体不含标记。

---

## 1. 不变量

| # | 不变量 | 依据 |
|---|---|---|
| I1 | 通知链 `exhausted` 不得只写诊断；必须进入 Monitor 未送达台账，并在下一次步首投影返回 `MustNotify` 兜底事件 | ADR 0232 |
| I2 | 兜底事件沿用任务与级别身份，同一扫描重复返回稳定 `EventId`，不因后台循环重复调用而膨胀；投递成功或任务终态后立即清除 | ADR 0232 |
| I3 | 兜底事件文本保留原始通知正文、级别、投递轨迹（sink:outcome）与下一步处置建议 | 本设计 |
| I4 | GitHub 降级作用域外的 `Record/RawJson` 行为与既有诊断行完全不变（直接调用 summarizer 的返回契约不变） | 既有测试 |
| I5 | 仅在本次工具调用发生解析降级且进入模型输出时追加降级标记，标记位于分页/截断后的最终文本末尾；正常路径输出逐字符不变 | ADR 0232 |
| I6 | `StrictYaml` 只收敛重复校验，不改变任何现有 YAML 配置的语义、默认值与错误来源格式 | 本设计 |
| I7 | 后台循环与步首投影共享 Monitor 台账，`ScanEventsAsync` 是唯一投影入口，不引入第二套状态机 | ADR 0224 |

---

## 2. D1 看门狗通知耗尽可见兜底

### 2.1 调用链与缺口

```
后台常驻循环 QueryEngine/ToolTaskWatchdogMonitor.RunLoopAsync
  → ScanEventsAsync → ProcessSnapshotAsync → NotifyAsync
  → Dispatcher.DispatchWithTraceAsync(notice)
       agent-waker: Handled / Fallback(NoTarget/无waker)
       mailbox:     Handled / Fallback(无邮箱)
       ↳ exhausted: 只 Diag.WriteLine("[WATCHDOG] notice exhausted")
```

- `ProcessSnapshotAsync` 每次扫描都会返回 `PerceptionEvent`（`watchdog:{taskId}` 或 `watchdog-escalated:{taskId}`），步首投影会看到；但通知链的目标是**空闲会话主动唤醒/入邮箱**。链耗尽后没有任何主动投递发生，且如果进程无 waker/mailbox，靠步首投影需要下一次查询；若事件已被同键消费，则「未送达」事实彻底消失。
- 兜底目标：至少保证下一次步首投影一定看到这次未送达通知，文本明确「通知链耗尽、已转入步首必达投影」；空闲且无唤醒器时无法凭空发起模型调用，如实记录在文档/验收表。

### 2.2 设计

- `ToolTaskWatchdogMonitor` 增加 `ConcurrentDictionary<string, UndeliveredNotice>` 台账（key=taskId）；`UndeliveredNotice` 记录 `TaskId / SessionId / Level / Text / TicketId / Action / Attempts`。
- `NotifyAsync` 改为接收 `WatchdogNoticeDispatchResult`：
  - `delivered`：`TryRemove(taskId)` 清掉该任务历史未送达记录；
  - `exhausted`：写入/覆盖台账（Escalated 覆盖 Suspect），同时保留原 `[WATCHDOG] notice exhausted` 诊断。
- `ScanEventsAsync`：
  1. 处理全部快照并收集常规事件；终态路径 `CloseTerminal` 内移除台账；
  2. 对台账中每个仍在 `Running` 的任务，移除同日任务的常规事件（`watchdog:` / `watchdog-escalated:`），追加 `PerceptionEvent`：
     - `EventId = Marker = $"watchdog-undelivered:{taskId}:{level}"`
     - `Kind = Background`，`Severity = MustNotify`
     - `Text = "[看门狗通知未送达兜底] 后台任务 {taskId}（{tool}）{level} 通知经通知链仍未送达（attempts=[...]），已转入步首必达投影。{notice.Text}"`
  3. 台账中已不在当前 `Running` 集合的任务（宿主已移除）顺带清理。
- `ClearSession(sessionId)` / `ClearAll()` 同步清理台账；`CloseTerminal` 清理该任务台账。
- `ToolTaskWatchdogSource.CollectAsync` 无需改动：它调用 `ScanEventsAsync`，自动拿到兜底事件。

### 2.3 边界与测试

- 无 sink（`CreateDefault(null,null)`）→ `exhausted` → 模拟空闲期后台 `ScanEventsAsync` 丢弃事件后，查询步首 `ToolTaskWatchdogSource.CollectAsync` 收到 `watchdog-undelivered:*` 必达事件。
- 有 waker/mailbox 成功投递 → 不产生台账/兜底事件，原事件仍是 `watchdog-escalated:*`。
- Suspect 未送达后升级 Escalated 仍未送达 → 台账被 Escalated 覆盖，只有一条兜底事件且语义为 Escalated。
- 任务终态/清除会话 → 下一次扫描不再出现兜底事件。

---

## 3. D2 GitHub 降级模型可感知

### 3.1 设计

- `GitHubToolFallback`：
  - `internal sealed record GitHubDegradation(string Operation, string Category, string Error, string Reason)`
  - `AsyncLocal<List<GitHubDegradation>?>` 保存当前工具调用作用域；`BeginScope()` 返回 `IDisposable`（可嵌套，Dispose 恢复外层），`Complete(string output)` 若有记录则去重后追加一段：
    `\n\n[⚠ 工具降级] GitHub 响应解析/筛选失败，以下为回退后的原始内容（op=... category=... error=...）。请按原始文本理解，勿当作正常汇总。`
  - `Record` 保持诊断行；若当前有作用域则追加记录。`RawJson` 不变（记录 + 原样返回 json）。
  - 新增 `RawBody(operation, body, ex)`：记录 `raw-body` 并返回 `body + 标记`。
- 作用域接入点：
  - `ExecuteGhAsync`（覆盖绝大多数 handler）：整个 `apiCall` 包在 `BeginScope` 中；`Ok` 通过 `GitHubToolFallback.DecorateOutput(text)` 读取当前作用域降级记录并追加一次标记。RunList / RunView / PR 评论 / VariableGet 等直接 summarizer 或 `Record` 出口自动覆盖。
  - `FormatGhOutput`：自建内层作用域并在每个返回值走 `scope.Complete(...)`；`Complete` 装饰后清空本层记录，避免外层 `Ok` 重复追加；直接调用 `FormatGhOutput` 而不经 `ExecuteGhAsync` 的 handler（OrgKey / Gist / Search / Project 等）因此同样有标记。
  - 少数直调 `Summarize*` 且不经 `ExecuteGhAsync`/`FormatGhOutput` 的 handler（`GhRepoGitignoreList/View`、`GhRepoLicenseList/View`、`GhStatusAsync`）在方法入口自建作用域，最终输出走 `scope.Complete(...)`。
  - 正常路径（无降级记录、`verbosity=2`/`jq`/`json_fields` 且过滤成功）作用域无记录，输出逐字符不变；`TryExtractGraphQL` 等返回 null/内部诊断的 `Record` 不进入模型文本，不追加标记。
- 直接调用 `GitHubRunListSummarizer.SummarizeRunList(bad)` 仍原样返回 `bad`，既有测试契约成立。

### 3.2 测试

- `GitHubToolFallbackTests`：作用域内 `Complete` 追加标记并包含 op/category/error/原因；作用域外 `Complete`/`RawJson` 无标记；嵌套作用域不串扰；多次记录去重。
- handler 集成测试：构造 `GitHubToolHandlers` + fake API 返回 malformed body：
  - `gh run list`（默认 verbosity）输出包含原始坏 JSON 与 `[⚠ 工具降级]`；
  - `gh run view`（默认 verbosity）同理；
  - 正常 JSON 输出不包含 `[⚠ 工具降级]`；
  - `verbosity=2` 不触发 summarize，不加标记。

---

## 4. D3 StrictYaml 收敛

### 4.1 助手 API（`JoinCode.Abstractions.Utils.StrictYaml`）

- `EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope)`
- `RequireBool(YamlMappingNode map, string key, string source)`（只接受 `true`/`false`）
- `RequireFiniteDouble(YamlMappingNode map, string key, string source)`（InvariantCulture、有限）
- `RequirePositiveInt(YamlMappingNode map, string key, string source)`
- `RequireNonNegativeInt(YamlMappingNode map, string key, string source)`
- `RequireNonNegativeDouble(YamlMappingNode map, string key, string source)`
- 全部错误用 `SimpleYaml.Fail(source, map, ...)`（带 `来源:行:列`），缺失/非法值与既有数据类文案保持一致（迁移时逐类核对测试）。

### 4.2 迁移范围

- 先迁移所有 `EnsureOnlyKeys` 私有副本：`StreamingFallbackData`、`SubAgentRecoveryData`、`MemoryRelevanceData`、`SearchProviderChainData`、`CompressionStrategyData`、`QueryRoutingData`、`WatchdogNoticeSinkData`、`CollapseClassifierData`、`PermissionDecisionMatrix`、`LoopDetectionData`、`RetryPolicyData`、`WriteDefenseRules`、`SsrfGuardRules`（不同参数签名统一为 `(map, allowed, source, scope)`）。
- 同步用 `RequireBool/RequireFiniteDouble/RequirePositiveInt/RequireNonNegativeInt/RequireNonNegativeDouble` 收敛 `StreamingFallbackData`、`MemoryRelevanceData`、`WatchdogNoticeSinkData` 等重复数值/布尔校验；其余类只迁移 key 白名单，避免无谓行为变更。
- 公开 API 需 XML 注释（JCC10004）；新 helper 文件放 `modules/abstractions/abstractions_primitives_utils/src/yaml/StrictYaml.cs`。

### 4.3 测试

- 新增 `StrictYamlTests`（落 `Abstractions.Primitives.Utils` 对应测试项目；若不存在则在已有 utils 测试项目补）：覆盖未知 key、非标量 key、bool/double 非有限/负数/正整数、缺失字段与错误文案。
- 既有各 YAML 数据类测试继续全绿（迁移行为契约）。

---

## 5. 验收策略

1. 每个阶段：定向编译 + 定向测试 + `Verify-LineEndings.py` → git commit。
2. 收尾：`Build-AllDomains.ps1` 全仓编译；`Brain.Other.Tests`、`Gh.Tests`、utils 测试、相关 composition/abstractions 测试；全量 `Verify-*.py`（除需 runner 参数的 FastRunnerSubset）；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py`。
3. 真机探针：`jcc.exe --help`、`jcc prompt --section tools`、真实读取 yml、看门狗/降级关键路径通过测试与 Mock/真机可执行物验证；无真实 LLM/GitHub API Key 的路径如实标注。

<!-- 🤖 Auto Decision: 兜底放在 Monitor.ScanEventsAsync 而不是新增独立感知源，避免后台循环与步首投影读两套状态；事件去重用既有 EventId 契约；验证：Monitor/Source 测试，ADR 0232。 -->
<!-- 🤖 Auto Decision: GitHub 降级标记通过 AsyncLocal 作用域收集、在最终输出末尾追加，不改变 RawJson/Summarize 直接返回契约（既有测试断言原样返回）；验证：fallback 单测 + handler malformed body 集成测试。 -->
<!-- 🤖 Auto Decision: StrictYaml 只收敛校验，不做万能链式框架；验证：迁移后原有解析测试全绿 + StrictYamlTests。 -->