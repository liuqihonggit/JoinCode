# TASK324 — 看门狗通知耗尽兜底、GitHub 降级可感知与 StrictYaml 收敛

- 状态：in-progress（2026-12-20，源自 DSG067，基线 `54f1d1cb5` / PR #1121 已合并）
- 上游：DSG067、ADR 0224、ADR 0225、ADR 0227、ADR 0231、ADR 0232
- 目标：一次性完成三项收尾：P1 看门狗通知链耗尽的 AI 可见兜底；P2 GitHub 工具解析降级的模型可感知轻量标记；P3 `StrictYaml` 公共解析助手收敛 + GitHub handler malformed body 集成测试。每个阶段 commit，完成后 PR、守 CI、auto-merge。

## 1. 任务清单

- [ ] P0 文档落盘：DSG067、TASK324、ADR 0232（编号避开 TASK323/DSG066/ADR 0231）
- [ ] P1 看门狗通知耗尽可见兜底：Monitor 未送达台账 + `ScanEventsAsync` 必达兜底事件 + `CloseTerminal/ClearSession/ClearAll` 清理；单测 + 编译 + 提交
- [ ] P2 GitHub 降级模型可感知：`GitHubToolFallback` AsyncLocal 作用域 + `FormatGhOutput`/RunList/RunView/VariableGet 接入；单测 + handler 集成测试 + 编译 + 提交
- [ ] P3 `StrictYaml` 公共解析助手：新增 helper + 迁移重复 `EnsureOnlyKeys`（及选定数值/布尔校验）；`StrictYamlTests` + 编译 + 提交
- [ ] P4 全量验收、文档回写、真机探针与 PR：`Build-AllDomains.ps1`、受影响测试、全量门禁、jcc 真机探针、参考文档生成、四列验收表回写

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 看门狗未送达台账 + 兜底必达事件（`ToolTaskWatchdogMonitor`） | `ToolTaskWatchdogSource.CollectAsync` 步首投影 / `ScanEventsAsync` | ⏳ | ⏳ |
| 兜底事件清理（投递成功 / 终态关单 / ClearSession / ClearAll） | `NotifyAsync` / `CloseTerminal` / `ClearSession` / `ClearAll` | ⏳ | ⏳ |
| `GitHubToolFallback` 作用域 + 模型可见降级标记 | `FormatGhOutput`、`GhRunListAsync`、`DetailModeAsync`、`EnhanceDefaultViewWithJobsAsync`、`GhVariableGetAsync` | ⏳ | ⏳ |
| 直接调用 summarizer 契约不变 | `GitHubRunListSummarizerTests` / `GitHubToolFallbackTests` | ⏳ | ⏳ |
| handler 层 malformed body 降级集成测试 | `Gh.Tests` | ⏳ | ⏳ |
| `StrictYaml` 公共助手 | `Abstractions.Primitives.Utils` | ⏳ | ⏳ |
| 既有 YAML 数据解析器迁移去重 | `StreamingFallbackData` 等 12 处 | ⏳ | ⏳ |
| 全仓编译 / 受影响测试 / 全量门禁 / 真机探针 | CI + 本表 §3 | ⏳ | ⏳ |

## 3. 验收记录

（施工中，完成后补齐真实命令输出与未验证路径说明）

<!-- 🤖 Auto Decision: 编号取 DSG067 / TASK324 / ADR 0232，避开已被 PR #1121 合并占用的 DSG066 / TASK323 / ADR 0231；验证：落盘前检索无同名文件 + Verify-TaskNumbering/Verify-AdrNumbering。 -->