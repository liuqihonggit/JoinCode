# TASK321 — 工具瞬态失败托管重试与 AI 可见面纵深防御

- 状态：in-progress（2026-12-20，源自 DSG064）
- 上游：DSG064（工具瞬态失败托管重试与 AI 可见面纵深防御）、ADR 0173、ADR 0172、ADR 0220、ADR 0221、ADR 0224、ADR 0225、ADR 0198、DSG058、ADR 0036、ADR 0180、ADR 0213
- 目标：按 DSG064 P0–P5 施工：结构化瞬态信号 → `ToolTaskHost` 内 attempt 循环（预算/退避/取消/不卡前台）→ gh 等待类三工具 `retry: transient` 接入 → 观测与七层 AI 可见面 → 同 `WaitKey` 重复发起守门与门禁 → 文档（ADR 0231 + 本表）与真机验收。
- 决策（DSG064 §11 推荐默认值，已拍板）：
  1. `MaxAttempts=3`、`BaseDelay=2000ms`、`MaxDelay=30000ms`、`TotalBudget=300000ms`（活跃时长）。
  2. `retry` 字段放 `resources/tools/tool_execution.yaml`（组级默认 + 工具级覆盖，默认 `none`）。
  3. L1 文案「最多 N 次」从参数动态渲染。
  4. 同 `WaitKey` 重复发起返回既有 Pending 句柄（不新建任务）。
  5. 只接 github 三工具（`gh_pr_wait`、`gh_run_wait`、`gh_run_watch`），其他后续按声明逐个评估。

## 1. 任务清单

- [x] TASK321 文档落盘（基线：分支 `w2`，`738379d2f`）
- [x] P0 结构化瞬态信号：`ToolErrorCode.UpstreamTransient(EF005)` / `UpstreamRateLimited(EF006)` + `ToolErrorCodes.IsTransient` + `resources/errors/catalog.yaml`；`GitHubApiFailures` 统一分类；`FailFromResponse`；`GitHubRunPoller.ClassifyApiFailure` 扩瞬态集合；`GhRunWatch` 收敛同一分类；`PrWait` 前置 / `ResolveRunId*` 失败出口改走 `FailFromResponse`；单测 + 编译 + 提交（`87434fbb0`）
- [ ] P1 托管层重试执行器：`IToolTaskRetryPolicy` + `ToolTaskRetryPolicy`；`ToolTaskHost` attempt 循环（预算/退避/取消/心跳/终态先写者胜）；快照 `LastRetryError` / `NextRetryAt`；开关 `JCC_TOOL_TRANSIENT_RETRY` + `ToolTaskRetry.*` 参数；`tools.yaml` 装配；单测 + 编译 + 提交
- [ ] P2 gh 接入：`tool_execution.yaml` 增 `retry` 字段（解析严格 + `Verify-ToolExecutionPolicy.py`）；github 三工具声明 `retry: transient`；FakeClient 接入测试 + 编译 + 提交
- [ ] P3 观测与 AI 可见面 L2–L5：`BackgroundEventMetrics` 三计数；`tool_task_list` / `tool_task_wait` Running 重试详情；`BackgroundEventTexts` `attempts` / `retried`；`BuildPendingResult` 补一句；`BackgroundStatusDigestProvider` 重试信息；`tools.yml` / `round_gate.yml`；单测 + 编译 + 提交
- [ ] P4 工程守门与 L1 / L7：`ToolExecutionClassText` 重试标注五通道（`BaseToolRegistry` / `ToolsSection` / MCP 桥 / `-h` / `/tools`）；同 `WaitKey` 重复发起守门；`BaseToolRegistryTests` 同款断言；`Verify-*` 门禁；单测 + 编译 + 提交
- [ ] P5 全量编译（`Build-AllDomains.ps1`）、受影响测试组全绿、真机验收（`jcc prompt --section tools` / `jcc gh_run_wait -h` / `/tools` / MockServer 502 或等价探针 / `JCC_DEBUGLOG=1` `[TOOL-RETRY]`）、ADR 0231、本表回写、最终提交

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolErrorCode` EF005/EF006 + `ToolErrorCodes.IsTransient` + catalog 对账 | `ToolTaskRetryPolicy` / `GitHubRunPoller` / `GitHubToolHandlers.FailFromResponse` | ✅ `87434fbb0` | ✅ `Gh.Tests` 全量 886 passed；`Verify-ErrorCatalog.py` 33 ErrorCode / 27 ToolErrorCode 通过 |
| `GitHubApiFailures` 统一瞬态分类 + `FailFromResponse` | `GitHubRunPoller.ClassifyApiFailure`、`GhPrWait` / `GhRunWait` / `GhRunWatch` / `ResolveRunId*` | ✅ `87434fbb0` | ✅ `GitHubApiFailuresTests` 分类映射（0/408/425/5xx→EF005；429/限流 403→EF006；401/403/404/422→无码）；`GitHubRunWaitTests` 502 轮询继续、PrWait 前置 502→EF005、RunWatch 非限流 403 终态 |
| `IToolTaskRetryPolicy` + `ToolTaskRetryPolicy` 零件（YAML 装配） | `ToolTaskHost`（可空构造注入，未装配/开关关闭退回现状） | ⬜ | ⬜ |
| `ToolTaskHost` attempt 循环 + 预算/退避/取消/心跳 + 快照 `LastRetryError` / `NextRetryAt` | `Start` / `TryRestart` / `tool_task_*` / `BackgroundStatusDigestProvider` | ⬜ | ⬜ |
| 开关 `JCC_TOOL_TRANSIENT_RETRY` + 参数 `ToolTaskRetry.*` | `flags.yaml` / `params-tools.yaml` / `ToolTaskRetryPolicy` / 启动诊断 | ⬜ | ⬜ |
| `tool_execution.yaml` `retry` 字段 + `ToolExecutionPolicy` 解析 + 门禁 | github 三工具 `retry: transient` | ⬜ | ⬜ |
| 观测三计数 + `tool_task_*` / 完成回灌 / 现状投影文案 | `BackgroundEventMetrics` / `ToolTaskToolHandlers` / `BackgroundEventTexts` / `BackgroundStatusDigestProvider` / `QueryEngine.ToolExecution` | ⬜ | ⬜ |
| 提示词 L2（`tools.yml` / `round_gate.yml`） | `jcc prompt --section tools` 可验证 | ⬜ | ⬜ |
| L1 五通道 `重试：` 标注 | `ToolExecutionClassText` / `BaseToolRegistry` / `CliNodeRunner` / `ToolsSection` / `ToolsCommand` / MCP 桥 | ⬜ | ⬜ |
| 同 `WaitKey` 重复发起守门 | `QueryEngine.StartHostedExecution` | ⬜ | ⬜ |

## 3. 验收记录

### 3.1 P0 结构化瞬态信号（提交 `87434fbb0`）

- 编译：`dotnet build modules\tools\gh_tests\Gh.Tests.csproj -c Debug --no-restore --nologo -v minimal` → `已成功生成。 0 个警告 0 个错误`（29.69s）
- 测试：`dotnet test modules\tools\gh_tests\Gh.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `已通过! - 失败: 0，通过: 886，已跳过: 0，总计: 886`
- 门禁：`python non_deliverables_tools/scripts/Verify-ErrorCatalog.py` → `[OK] 错误词典通过：33 个 ErrorCode / 27 个 ToolErrorCode`；`Verify-LineEndings.py` → `[OK] 索引中的文本文件全部为 LF`

<!-- 🤖 Auto Decision: GitHub 限流 403 的识别放在 GitHubApiFailures.IsRateLimited，兼容真实客户端（已归一为 429）与测试替身直接透传 403 的情形，只用 GitHub 限流文案信号，不把普通权限 403 当限流；替代方案是给 GitHubApiResponse 加 headers 字段（改动跨域契约、收益低）；验证：GitHubApiFailuresTests 403 限流/非限流两例、RunWatch 非限流 403 终态。 -->
<!-- 🤖 Auto Decision: 前置解析失败出口从字符串错误改为 ToolResult（FailFromResponse），保留 FIX011 既有的 StatusCode==0 工具内有限重试，同时让 5xx/限流等剩余瞬态带 EF005/EF006 交给托管层；替代方案是全部下沉工具内重试（20+ 工具口径漂移）；验证：RunWait_ResolveTransientFailure_RetriesAndContinues / ResolveTransientExhausted / ResolveHttpStatusError 原用例全绿 + 新增 PrWait_PreflightHttp502_ReturnsTransientCode。 -->