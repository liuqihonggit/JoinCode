# ADR 0232 — AI 可见面兜底与工具降级标记不变量

> 根因：1. 看门狗通知链耗尽必须进入步首必达投影：ToolTaskWatchdogNoticeDispatcher.DispatchWithTraceAsync 返回 exhausted 时，Monitor 必须把该通知记入未送达台账（按任务覆盖升级级别），并由 ScanEventsAsync 以独立 EventId = watchdog-undelivered:{taskId}:{level}、Severity = MustNotify 的 PerceptionEvent 投影给 AI；同日任务普通事件不再重复投影。
> 触发条件：涉及「AI 可见面兜底与工具降级标记不变量」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-20）
- 背景：看门狗通知链耗尽只写诊断、GitHub 工具解析降级只写运维日志，都会让 AI 在默认配置下看不到「通知没送到 / 结果是降级原始内容」这一事实。
- 决策：
  1. **看门狗通知链耗尽必须进入步首必达投影**：`ToolTaskWatchdogNoticeDispatcher.DispatchWithTraceAsync` 返回 `exhausted` 时，Monitor 必须把该通知记入未送达台账（按任务覆盖升级级别），并由 `ScanEventsAsync` 以独立 `EventId = watchdog-undelivered:{taskId}:{level}`、`Severity = MustNotify` 的 `PerceptionEvent` 投影给 AI；同日任务普通事件不再重复投影。投递成功、任务终态、`ClearSession`/`ClearAll` 必须清理台账。禁止新增第二条「只看诊断日志」的静默吞口。
  2. **工具解析降级必须让模型可感知**：GitHub 工具 handler 在解析/筛选降级且结果进入最终模型输出时，必须在最终文本末尾追加 `[⚠ 工具降级]` 标记（含 op/category/error 与「原始内容非正常汇总」提示）；正常路径输出不得改变。降级收集用调用级 `AsyncLocal` 作用域（`ExecuteGhAsync` / `FormatGhOutput` / 少数直调 `Summarize*` 的 handler 入口建立，`Ok` 与作用域 `Complete` 统一装饰，内层 `Complete` 清空记录防重复），不改变 summarizer 直接调用返回原始 JSON 的契约，也不改变既有 `[GH-TOOL] degraded` 诊断行。
  3. **严格 YAML 校验单一入口**：新增 YAML 数据解析器不得再复制 `EnsureOnlyKeys`/数值/布尔校验，统一使用 `JoinCode.Abstractions.Utils.StrictYaml`。
- 影响：`ToolTaskWatchdogMonitor`、`GitHubToolFallback` 及 GitHub handler 输出入口、`Abstractions.Primitives.Utils.StrictYaml`；后续新增通知槽/工具 summarizer/YAML 解析器必须沿用。
- 替代方案：把兜底放进独立感知源（与 Monitor 状态分裂，后台循环与步首投影可能读到不同状态，否决）；把降级标记塞进每个 summarizer（破坏直接调用返回原始 JSON 的既有测试契约且重复，否决）；做通用 YAML 链式框架（超出校验收敛范围、NativeAOT 与可读性成本高，否决）。
- 验证：`ToolTaskWatchdogMonitorTests` / `ToolTaskWatchdogModularityTests`、`GitHubToolFallbackTests` + handler malformed body 集成测试、`StrictYamlTests` 与既有解析测试；见 TASK324。
