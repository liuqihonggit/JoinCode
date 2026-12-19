# TASK322 — 四轮模式化：看门狗通知投递链、GitHub 工具降级可观测、停止 Hook 轨迹

- 状态：completed（2026-12-20，源自 DSG065）
- 上游：DSG065、DSG064、TASK321、ADR 0036、ADR 0156、ADR 0194、ADR 0202
- 目标：按 DSG065 实施 P1 看门狗通知链配置化+轨迹、P2 GitHub 工具静默降级收敛、P3 停止 Hook 执行轨迹；每项测试/编译/真机探针后提交，完成后 PR。

## 1. 任务清单

- [x] P1 看门狗通知投递链：`watchdog_notice_sinks.yml` + `WatchdogNoticeSinkData` + `DispatchWithTraceAsync` + mailbox 假成功修复（提交 `1c66977`）
- [x] P2 GitHub 工具静默降级收敛：`GitHubToolFallback` + 全部 silent catch 接入 + `RebuildPaginatedObject` 诊断（提交 `5f0d8aad6`）
- [x] P3 停止 Hook 执行轨迹：`StopHookTraceEntry` + `StopHookResult.Trace` + 汇总诊断（提交 `2d557c105`）
- [x] 全量编译、受影响测试组、门禁、jcc 真机探针、文档回写与 PR（本提交）

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| P1 `WatchdogNoticeSinkData` + `watchdog_notice_sinks.yml`（schema/未知槽/重复/负优先级/未知字段/空链 fail-fast）、`ToolTaskWatchdogNoticeDispatcher.DispatchWithTraceAsync` + `WatchdogNoticeDispatchResult`/`WatchdogNoticeDeliveryAttempt`、内置 sink Priority 读取 YAML、mailbox 缺失返回 Fallback | `ToolTaskWatchdogNoticeDispatcher`、`AgentWakerNoticeSink`、`MailboxNoticeSink`、`CreateDefault` | ✅ | ✅ `Brain.Other.Tests` 过滤 `ToolTaskWatchdogModularityTests` 11 passed；内嵌资源反射命中 `JoinCode.Brain.Query.watchdog_notice_sinks.yml` |
| P2 `GitHubToolFallback`（`RawJson`/`Record` 输出 `[GH-TOOL] degraded op/category/error/reason`）、gh handlers + run_meta summarizers 全部原 `catch { return json/null/""/Ok(body) }` 接入、`RebuildPaginatedObject` 记录 `[GH-API] pagination rebuild degraded` | `GitHubToolHandlers.*`、`GitHubRunListSummarizer`/`GitHubRunViewSummarizer`、`GitHubApiClient.HttpHelpers` | ✅ | ✅ `Gh.Tests` 全量 872 passed；`GitHubClient.Tests` 过滤 `MergeJsonArrays` 5 passed |
| P3 `StopHookTraceEntry`（Hook/Priority/Outcome/Reason）、`StopHookResult.Trace`、逐 Hook `continued/stopped/error` 记录 + `LogDebug`/`Information`/`Error` + `[STOP-HOOK] chain complete` 诊断 | `QueryStopHookManager.ExecuteStopHooksAsync` 及调用方读取 `StopHookResult.Trace` | ✅ | ✅ `Brain.Other.Tests` 过滤 `QueryStopHookManagerTests` 16 passed（含停止/异常/全继续轨迹） |
| 全量编译、门禁、真机探针、文档回写与 PR（本提交） | 仓库验收与后续维护 | ✅ | ✅ 见 §3 |

## 3. 验收记录

### 3.1 编译（真实输出摘要）

命令：`pwsh -NoProfile -File non_deliverables_tools\scripts\Build-AllDomains.ps1`

```text
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 02:21.03
[build] 日志: D:\project\w1\.xxx\logs\build\20261220-023358-full.log
exit=0
```

### 3.2 受影响测试组（全量编译后复跑，真实输出摘要）

| 测试项目 | 过滤条件 | 结果 |
|---|---|---|
| `Brain.Other.Tests` | `ToolTaskWatchdogModularityTests` | 11 passed，0 failed，exit=0 |
| `Brain.Other.Tests` | `QueryStopHookManagerTests` | 16 passed，0 failed，exit=0 |
| `Gh.Tests` | 全量 | 872 passed，0 failed，exit=0 |
| `GitHubClient.Tests` | `MergeJsonArrays` | 5 passed，0 failed，exit=0 |

### 3.3 嵌入资源核验（PowerShell 反射 `GetManifestResourceNames()`，真实输出）

```text
JoinCode.Brain.Query.watchdog_notice_sinks.yml
```

### 3.4 jcc 真机探针（真实输出摘要）

| 命令 | 真实输出摘要 | exit |
|---|---|---|
| `jcc.exe --help` | `JoinCode - AI 智能体命令行工具` | 0 |
| `jcc.exe mcp_call bash '{"command":"echo probe-ok"}'` | `{"ok":true,"data":"probe-ok\\n\\| ExitCode \\| Success \\| Duration \\|..."}` | 0 |
| `jcc.exe mcp_call read '{"file_path":"resources/config/watchdog_notice_sinks.yml"}'` | 读取到 `schema_version: 1 / notice_chain: agent-waker 10 / mailbox 20` | 0 |
| `jcc.exe --dump-nodes --json` | 节点清单 JSON 完整闭合 | 0 |

覆盖路径：jcc 启动/帮助、MCP 工具调用（bash/read）、新配置可读、节点树导出。
**未覆盖路径及原因**：无真实 GitHub token / 真实 API 网络调用（本机不依赖真实外部服务），GitHub 工具降级由 `Gh.Tests` 全量 872 例与诊断事件断言覆盖；看门狗真实外部唤醒与停止 Hook 真实业务实现由注入 fake/mock 单测覆盖，未连接真实模型 API（无 API Key），PR CI 中 Mock Server E2E 与 MCP+CodeIndex Smoke 继续兜底通讯路径。

### 3.5 门禁脚本

- 特性提交前逐个通过 `Verify-LineEndings.py` / `Verify-NullForgivingBudget.py` / `Verify-FeatureFlagCatalog.py`（exit=0）。
- 本轮全量 `Verify-*.py`（除需真实 runner 参数的 `Verify-FastRunnerSubset.py`）运行结果 `TOTAL_FAIL=0`。
- `Verify-FastRunnerSubset.py` 需适配的 runner `--list` 参数，本地未用正确 runner DLL 调用，未计入本轮失败。

### 3.6 顺带修复的缺陷

1. **看门狗 mailbox 缺失假成功**：`MailboxNoticeSink` 在未注入 mailbox 时原返回 `Handled`，导致 Escalated 通知最终无投递却显示成功；现返回 `Fallback` + 诊断，整条链耗尽返回 `exhausted` 并输出 `[WATCHDOG] notice exhausted`。
2. **GitHub P4 搜索汇总异常吞为空串**：`SummarizeSearchResults` 原 `catch { return ""; }` 会把解析失败伪装成成功空结果；现返回原始 JSON + `[GH-TOOL] degraded` 诊断。
3. **GitHub 分页重建静默退化**：`RebuildPaginatedObject` 原异常直接返回合并数组无任何诊断；现保留返回行为并输出 `[GH-API] pagination rebuild degraded`。
4. **停止 Hook 异常黑盒**：原异常仅 LogError 无逐项轨迹；现 `StopHookResult.Trace` 记录 `continued/stopped/error` 与原因，支持定位哪个 Hook 失败或阻断。