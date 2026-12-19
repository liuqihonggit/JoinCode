# DSG065 — 四轮模式化：看门狗通知投递链、GitHub 工具降级可观测收敛与停止 Hook 轨迹

> 状态：**已全部实施并由 TASK322 验收（2026-12-20）** · 仓库：`D:\project\w1` · 基线：`4ae5ac8e3`（PR #1119 合并，TASK321 三轮深化已落地）
>
> 实施提交：文档 `6f4e709d8`、P1 `1c66977`、P3 `2d557c105`、P2 `5f0d8aad6`；验收明细与四列验收表见 TASK322 §2/§3。
>
> 实施偏差回写（以代码为准）：P1 `notice_chain` 允许裁剪为内置槽子集（非空、仅内置名、不重复），被裁剪内置槽不参与默认链但构造时仍有兜底 Priority；P2 P4 搜索汇总异常从返回空串改为返回原始 JSON；P2 `GitHubToolFallback` 只记录结构化诊断并保持既有回退返回值，不改变正常路径输出；P3 轨迹同时写入 `StopHookResult.Trace` 与 `[STOP-HOOK]` 诊断行。

## 1. 背景与结论

TASK320/321 已完成看门狗装配、子代理恢复、搜索/流式/查询降级、记忆/压缩评分等链式与状态机化。本轮不再扩大全仓铺开范围，只选 3 个对“AI 感知工具与后台状态、工具调用正确性”直接有价值的缺口：

| 候选 | 位置 | 问题 |
|---|---|---|
| P1 看门狗通知投递链 | `ToolTaskWatchdogNoticeDispatcher` + `AgentWakerNoticeSink` / `MailboxNoticeSink` | `Priority` 硬编码；失败仅 `Diag.WriteLine`；整条链耗尽后没有结构化结果；`MailboxNoticeSink` 在 mailbox 未装配时返回 `Handled` 假成功（升级通知被静默丢弃） |
| P2 GitHub 工具静默降级 | `GitHubToolHandlers.*` 大量 `catch { return json; }`；`GitHubApiClient.HttpHelpers.RebuildPaginatedObject` `catch { return mergedArray; }` | 反序列化/重建失败后返回原始 JSON 或空串，过程无结构化诊断，模型与调试者无法感知工具已降级；P4 搜索汇总异常还直接返回空串 |
| P3 停止 Hook 轨迹 | `QueryStopHookManager.ExecuteStopHooksAsync` | 顺序已由 `orders.yaml` 单源，但每个 hook 的继续/停止/异常结果没有统一轨迹，只有零散日志 |

不做的事：不给简单集合/阈值逻辑硬套状态机；不抽“万能链框架”强行统一语义不同的链；不改变正常路径的工具返回格式。

## 2. 设计

### P1 看门狗通知投递链（YAML 单源 + 具名有序链 + 轨迹）

- 新建 `resources/config/watchdog_notice_sinks.yml`：
  ```yaml
  schema_version: 1
  notice_chain:
    - name: agent-waker
      priority: 10
    - name: mailbox
      priority: 20
  ```
- 新建 `WatchdogNoticeSinkData`（internal）：严格解析，`schema_version=1`；链非空；仅允许内置 sink 名 `agent-waker` / `mailbox`，不可重复；每项只允许 `name`/`priority`，priority 为非负整数；未知字段/未知 sink 均 fail-fast；嵌入 `JoinCode.Brain.Query.watchdog_notice_sinks.yml`。
- `AgentWakerNoticeSink.Priority` / `MailboxNoticeSink.Priority` 从配置读取（默认值来源 YAML，不再硬编码字面量）；内置 sink 若未列在配置中，构造时返回默认兜底优先级但不参与默认链。
- `ToolTaskWatchdogNoticeDispatcher`：
  - 顺序 = YAML `notice_chain` 声明的已注入内置 sink；未列入配置的自定义 sink 追加在后，按 `Priority` 再 `Name` 排序（兼容外部扩展）；
  - 同名为重复 sink 构造抛错；
  - 新增 `DispatchWithTraceAsync` 返回 `WatchdogNoticeDispatchResult`（`Outcome=delivered|exhausted`、`DeliveredBy`、`Attempts` 每项含 `Sink/Priority/Outcome(handled|fallback|failed)/Reason`）；`DispatchAsync` 委托并丢弃结果，保持调用方签名不变；
  - 单 sink 抛异常 → 记录 `failed` + 异常类型/消息并继续后续 sink；链耗尽 → `exhausted` + `Diag.WriteLine("[WATCHDOG] notice exhausted ...")`；
  - 修复 `MailboxNoticeSink` 未装配 mailbox 时对 Escalated 返回 `Fallback`（而非假 `Handled`），使链耗尽可见。

### P2 GitHub 工具静默降级收敛（统一诊断助手 + 零正常路径格式变化）

- 新增 `GitHubToolFallback`（`modules/tools/gh/handlers`，internal static）：
  - `RawJson(operation, json, ex)`：输出含 `op/category/error/reason` 的结构化诊断行（`Diag.WriteLine("[GH-TOOL] degraded ...")`），原样返回 `json`；
  - `Empty(operation, ex)`、`Null<T>(operation, ex)`、`Ignore(operation, ex)`、`Record(operation, category, ex)` 同类接口。
- 将 `modules/tools/gh/handlers` 中全部 `catch { return json; }` 替换为 `catch (Exception ex) { return GitHubToolFallback.RawJson("<method_slug>", json, ex); }`；`catch { return null/""; }` 按语义替换为 `Null/Empty/Ignore/Record`（P4 `SummarizeSearchResults` 由返回空串改为返回原始 JSON + 诊断，避免“成功但空结果”误导）；`GitHubRunListSummarizer` / `GitHubRunViewSummarizer` 的 catch 同样接入。正常路径输出零变化，既有回退测试只多一条诊断事件。
- `GitHubApiClient.HttpHelpers.RebuildPaginatedObject` 的 catch 记录 `[GH-API] pagination rebuild degraded` 诊断后仍返回 `mergedArray`，行为不变。
- 不改已明确 `return Fail(...)` 的错误路径（它们已对模型可见）。

### P3 停止 Hook 执行链诊断化（不重复造顺序单源）

- `StopHookResult` 新增 `IReadOnlyList<StopHookTraceEntry> Trace { get; init; } = []`；
- `StopHookTraceEntry(Hook, Priority, Outcome, Reason)`，`Outcome ∈ continued|stopped|error`；`Reason` 为停止原因/`Message`/异常 `类型: 消息`；
- `ExecuteStopHooksAsync` 逐 hook 记录轨迹：继续追加 `continued` 并 `LogDebug`；停止追加 `stopped`、`LogInformation`、记录指标并按原逻辑短路；抛异常追加 `error`、`LogError`、记录失败指标并继续下一个 hook；链结束写 `LogDebug` 汇总 + `Diag.WriteLine("[STOP-HOOK] chain complete ...")`；返回的 `StopHookResult` 携带当次轨迹。顺序仍完全由现有 `orders.yaml` 决定。

## 3. 验收口径

- 每项：新增配置/数据解析非法用例 fail-fast、正常链/短路/异常轨迹黄金用例、既有测试全绿；
- 全量 `Build-AllDomains.ps1` 通过；全部门禁通过；
- jcc 真机探针：`--help`、`mcp_call bash`、`mcp_call read` 新配置、`--dump-nodes --json`；
- 无 API Key：LLM/工具链以本地 fake/mock 与 handler 单测覆盖，不依赖真实外部通讯；
- 完成后回写 TASK322 四列验收表并创建 PR、守 CI、auto-merge、同步 `w1`。