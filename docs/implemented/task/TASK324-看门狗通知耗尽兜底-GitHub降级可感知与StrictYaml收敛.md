# TASK324 — 看门狗通知耗尽兜底、GitHub 降级可感知与 StrictYaml 收敛

- 状态：completed（2026-12-20，源自 DSG067，基线 `54f1d1cb5` / PR #1121 已合并）
- 上游：DSG067、ADR 0224、ADR 0225、ADR 0227、ADR 0231、ADR 0232
- 目标：一次性完成三项收尾：P1 看门狗通知链耗尽的 AI 可见兜底；P2 GitHub 工具解析降级的模型可感知轻量标记；P3 `StrictYaml` 公共解析助手收敛 + GitHub handler malformed body 集成测试。每个阶段 commit，完成后 PR、守 CI、auto-merge。

## 1. 任务清单

- [x] P0 文档落盘：DSG067、TASK324、ADR 0232（编号避开 TASK323/DSG066/ADR 0231，提交 `1bd823b3a`）
- [x] P1 看门狗通知耗尽可见兜底：Monitor 未送达台账 + `ScanEventsAsync` 必达兜底事件 + `CloseTerminal/ClearSession/ClearAll` 清理；单测 + 编译 + 提交（提交 `ab49b27a1`）
- [x] P2 GitHub 降级模型可感知：`GitHubToolFallback` AsyncLocal 作用域 + `ExecuteGhAsync` / `FormatGhOutput` / 直调 handler 作用域 + `Ok` 统一装饰；单测 + handler 集成测试 + 编译 + 提交（提交 `02309504d`）
- [x] P3 `StrictYaml` 公共解析助手：新增 helper + 迁移 12 个 YAML 数据类重复校验；`StrictYamlTests` + 编译 + 提交（提交 `6703fd13f`）
- [x] P4 全量验收、文档回写、真机探针与 PR：`Build-AllDomains.ps1`、受影响测试、全量门禁、jcc 真机探针、参考文档生成、四列验收表回写

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 看门狗未送达台账 + 兜底必达事件（`ToolTaskWatchdogMonitor`） | `ToolTaskWatchdogSource.CollectAsync` 步首投影 / `ScanEventsAsync` | ✅ `_undelivered` 台账 + `AppendUndeliveredEvents` + `BuildUndeliveredEvent`（`watchdog-undelivered:{taskId}:{level}`，`MustNotify`，含 attempts 轨迹） | ✅ `Brain.Other.Tests` 过滤器 `ToolTaskWatchdog` 32 passed（含 `Monitor_NoticeExhausted_StepProjectionReceivesUndeliveredMustNotify`、升级覆盖 + 终态清理）；全仓编译通过 |
| 兜底事件清理（投递成功 / 终态关单 / ClearSession / ClearAll） | `NotifyAsync` / `CloseTerminal` / `ClearSession` / `ClearAll` | ✅ delivered 移除；exhausted 覆盖升级级别；终态/会话/全清同步移除 | ✅ `Monitor_UndeliveredNotice_UpgradesAndClearsOnTerminal` 通过；成功投递保持普通事件（`Monitor_UsesInjectedEvidenceAndNoticeParts` 断言事件 id 为 `watchdog-escalated:*`）；`SourceTests` 断言 level 递增仍换新 EventId |
| `GitHubToolFallback` 作用域 + 模型可见降级标记 | `ExecuteGhAsync`、`FormatGhOutput`、`GhRepoGitignore*`/`GhRepoLicense*`、`GhStatusAsync`、`Ok` | ✅ `AsyncLocal` 作用域 + `Complete`/`DecorateOutput` + `[⚠ 工具降级]` 标记（op/category/error/reason）；内层 Complete 清空记录防外层重复 | ✅ `GitHubToolFallbackTests` 10 passed（作用域单测、正常路径无标记、嵌套不泄漏、RunList/RunView/PrView/VariableGet/RepoGitignore malformed body 集成） |
| 直接调用 summarizer 契约不变 | `GitHubRunListSummarizerTests` / `GitHubToolFallbackTests` | ✅ `SummarizeRunList` 直接调用仍原样返回坏 JSON，仅在作用域内通过 `Complete/Ok` 追加标记 | ✅ `Gh.Tests` 全量 898 passed / 0 failed |
| handler 层 malformed body 降级集成测试 | `modules/tools/gh_tests/handlers/GitHubToolFallbackTests.cs` | ✅ FakeGitHubApiClient 返回 `{not-json` 驱动真实 handler 路径 | ✅ 同上 10 passed（PrView 断言恰好 1 个标记，防重复） |
| `StrictYaml` 公共助手 | `Abstractions.Primitives.Utils/src/yaml/StrictYaml.cs` | ✅ `EnsureOnlyKeys` / `RequireBool` / `RequireFiniteDouble` / `RequireNonNegativeDouble` / `RequireInt` / `RequirePositiveInt` / `RequireNonNegativeInt`，统一 `SimpleYaml.Fail` 带来源坐标 | ✅ `Abs.Core.Tests` 过滤 `StrictYamlTests` 15 passed |
| 既有 YAML 数据解析器迁移去重 | `WatchdogNoticeSinkData`、`LoopDetectionData`、`SearchProviderChainData`、`SubAgentRecoveryData`、`MemoryRelevanceData`、`CollapseClassifierData`、`RetryPolicyData`、`StreamingFallbackData`、`WriteDefenseRules`、`SsrfGuardRules`、`PermissionDecisionMatrix`、`CompressionStrategyData` | ✅ 12 类全部删除私有 `EnsureOnlyKeys`；Streaming/Memory/Compression 同时删除数值/布尔重复 helper | ✅ 受影响测试全绿：Brain.Context 34、Hands.Api 95、McpToolDispatch 8、Vault.Memdir 5、Llm 8、Agents 9、Hands.ToolHandlers 11、Guard.Security 17（0 failed） |
| 全仓编译 / 受影响测试 / 全量门禁 / 真机探针 | CI + 本文 §3 | ✅ 全仓编译 239 项目通过；39 个 `Verify-*.py` 全过；参考文档重新生成 | ✅ §3 真实输出见下；缺失项：无 API Key 的真实 GitHub API / 真实 LLM 会话路径未跑（见 §3.3） |

## 3. 验收记录

### 3.1 真实命令与输出（2026-12-20）

**全仓编译**（`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1`）：

```text
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 02:04.57
[build] 日志: D:\project\w1\.xxx\logs\build\20261220-212622-full.log
```

**受影响测试**（`dotnet test --no-build`，原样摘要）：

```text
Abs.Core.Tests.csproj :: StrictYamlTests :: 已通过! - 失败: 0，通过: 15，已跳过: 0，总计: 15
Brain.Other.Tests.csproj :: ToolTaskWatchdog :: 已通过! - 失败: 0，通过: 32，已跳过: 0，总计: 32
Gh.Tests.csproj :: . :: 已通过! - 失败: 0，通过: 898，已跳过: 0，总计: 898
Brain.Context.Tests.csproj :: CompressionStrategyFactoryTests|LoopDetectionDataTests :: 已通过! - 失败: 0，通过: 34，已跳过: 0，总计: 34
Hands.Api.Tests.csproj :: RetryPolicyTests|SearchProviderCoordinatorTests|PrivateNetworkGuardTests :: 已通过! - 失败: 0，通过: 95，已跳过: 0，总计: 95
McpToolDispatch.Tests.csproj :: CollapseClassifierDataTests :: 已通过! - 失败: 0，通过: 8，已跳过: 0，总计: 8
Vault.Memdir.Tests.csproj :: MemoryRelevanceDataTests :: 已通过! - 失败: 0，通过: 5，已跳过: 0，总计: 5
Llm.Tests.csproj :: StreamingFallbackRuleChainTests :: 已通过! - 失败: 0，通过: 8，已跳过: 0，总计: 8
Agents.Tests.csproj :: SubAgentRecoveryTests :: 已通过! - 失败: 0，通过: 9，已跳过: 0，总计: 9
Hands.ToolHandlers.Tests.csproj :: WriteDefenseChainTests :: 已通过! - 失败: 0，通过: 11，已跳过: 0，总计: 11
Guard.Security.Tests.csproj :: PermissionDecisionMatrixTests :: 已通过! - 失败: 0，通过: 17，已跳过: 0，总计: 17
```

**全量门禁**（排除需要 runner 参数的 `Verify-FastRunnerSubset.py`）：

```text
TOTAL=39 FAILED=0
```

覆盖：`Verify-TaskNumbering`、`Verify-AdrNumbering`、`Verify-LineEndings`、`Verify-StyleGate`、`Verify-NullForgivingBudget`、`Verify-FeatureFlagCatalog`、`Verify-ErrorCatalog`、`Verify-ToolExecutionPolicy`、`Verify-PromptYamlConsistency` 等全部通过。

**参考文档生成**：

```text
[OK] docs/reference/slash-commands.md
[OK] docs/reference/cli-flags.md
[OK] docs/reference/env-vars.md
[OK] docs/reference/config-files.md
=== 汇总: 97 命令 / 35 CLI 参数 / 153 环境变量 ===
[OK] 已生成 docs/reference/params.md
[OK] 已生成 docs/reference/errors.md
[OK] 已生成 docs/reference/gates.md
[OK] 已生成 docs/reference/modules.md
```

### 3.2 真机 `jcc.exe` 探针（真实运行输出）

路径：`D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`（由全仓 Debug 构建产出）。

- `jcc.exe --help` 正常输出命令帮助（退出码 0）。
- `jcc.exe mcp_call read '{"file_path":"resources/config/watchdog_notice_sinks.yml"}'` 成功读取看门狗通知槽配置，返回 `ok:true`，包含 `schema_version: 1` 与 `agent-waker(10) / mailbox(20)` 链。
- `jcc.exe mcp_call bash '{"command":"echo probe-ok"}'` 成功执行，返回 `{"ok":true,...,"exit_code":0,"success":true}`。

### 3.3 未验证路径及原因

- **真实 GitHub API malformed body**：本机无 GitHub API Key/受控坏响应服务端，无法在真实网络请求中制造解析失败；由 `FakeGitHubApiClient` 驱动真实 `GitHubToolHandlers`（RunList / PrView / VariableGet / RepoGitignoreView）覆盖。
- **真实 LLM 会话触发看门狗通知链耗尽**：由于无 API Key 且需要长时间挂起工具 + 真实会话事件循环，未跑真实模型对话链路；已通过 `ToolTaskWatchdogMonitor` + `ToolTaskWatchdogSource` 真实对象组合测试覆盖步首投影、升级覆盖、终态清理，并在全仓 Debug 产物上跑通 `jcc` 工具面探针。空闲且无 waker/mailbox 时系统无法凭空发起下一轮模型调用，兜底保证下一次步首投影必达，该边界已在 DSG067 如实记录。

### 3.4 验证中顺带修复的缺陷

- `RetryPolicyTests.Parse_MissingProfileField_FailFast` 的 fixture `.Replace("    jitter_factor: 0.1\n", ...)` 在 Windows CRLF 工作树（raw string 保留 CRLF）下匹配不到，导致测试红色且与本次改动无关；改为去掉换行锚点 `.Replace("    jitter_factor: 0.1", ...)` 后本地与 LF/CRLF 环境均稳定通过。

## 4. 提交记录

- 文档阶段：`docs: 落盘看门狗兜底与降级可见性及严格YAML收敛设计计划`
- 阶段 1：`feat: 看门狗通知链耗尽转为步首必达兜底事件`
- 阶段 2：`feat: GitHub解析降级追加模型可见标记`
- 阶段 3：`refactor: 抽取StrictYaml收敛严格YAML解析`
- 收尾：文档验收表回写 + 参考文档同步（本提交）

<!-- 🤖 Auto Decision: 看门狗兜底放 Monitor._undelivered 台账并在 ScanEventsAsync 投影，避免新增第二套状态机；未送达事件独立 EventId 防既有同键去重吞掉；验证：Brain.Other.Tests ToolTaskWatchdog 32 passed。 -->
<!-- 🤖 Auto Decision: GitHub 降级标记用调用级 AsyncLocal 作用域（ExecuteGhAsync/FormatGhOutput/直调 handler 入口）+ Ok/Complete 统一装饰，不改变 RawJson/Summarize 直接返回契约与正常输出；验证：Gh.Tests 898 passed（fallback 10 passed）。 -->
<!-- 🤖 Auto Decision: StrictYaml 只收敛校验不做泛化框架，保持既有错误契约与来源坐标；迁移 12 个数据类并新增 15 个单测；验证：Abs.Core.Tests StrictYamlTests 15 passed + 受影响 8 个测试工程全绿。 -->