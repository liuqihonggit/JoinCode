# TASK322 — 四轮模式化：看门狗通知投递链、GitHub 工具降级可观测、停止 Hook 轨迹

- 状态：in_progress（2026-12-20，源自 DSG065）
- 上游：DSG065、DSG064、TASK321、ADR 0036、ADR 0156、ADR 0194、ADR 0202
- 目标：按 DSG065 实施 P1 看门狗通知链配置化+轨迹、P2 GitHub 工具静默降级收敛、P3 停止 Hook 执行轨迹；每项测试/编译/真机探针后提交，完成后 PR。

## 1. 任务清单

- [ ] P1 看门狗通知投递链：`watchdog_notice_sinks.yml` + `WatchdogNoticeSinkData` + `DispatchWithTraceAsync` + mailbox 假成功修复
- [ ] P2 GitHub 工具静默降级收敛：`GitHubToolFallback` + 全部 silent catch 接入 + `RebuildPaginatedObject` 诊断
- [ ] P3 停止 Hook 执行轨迹：`StopHookTraceEntry` + `StopHookResult.Trace` + 汇总诊断
- [ ] 全量编译、受影响测试组、门禁、jcc 真机探针、文档回写与 PR

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| P1 看门狗通知链 YAML/数据/轨迹（待实现） | `ToolTaskWatchdogNoticeDispatcher`、两个内置 sink | ⏳ | ⏳ |
| P2 GitHub 降级诊断助手与全部 catch 接入（待实现） | `GitHubToolHandlers.*`、`GitHubRun*Summarizer`、`GitHubApiClient.HttpHelpers` | ⏳ | ⏳ |
| P3 停止 Hook 轨迹（待实现） | `QueryStopHookManager.ExecuteStopHooksAsync` 调用方读取 `StopHookResult.Trace` | ⏳ | ⏳ |
| 全量编译/门禁/真机/文档/PR（待完成） | 仓库验收与后续维护 | ⏳ | ⏳ |

## 3. 验收记录

（实施完成后回写真实命令输出摘要与未覆盖路径。）