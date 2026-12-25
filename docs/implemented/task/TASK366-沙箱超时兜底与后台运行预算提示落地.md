# TASK366 沙箱超时兜底与后台运行预算提示落地

- 状态：已完成
- 日期：2026-12-25
- 范围：`modules/abstractions`、`modules/guard/guard_sandbox`、`modules/services/sandbox_satellite`、`modules/composition/composition`、`resources/config/feature_flags`、`modules/guard/guard_security_tests`、`modules/composition/composition_tests`
- 设计依据：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)、[ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 目标

补齐两处此前评估出的缺口，让后台任务"有运行时长预算可看、超时有人兜底"：

- **P0 沙箱超时自动兜底**：`sandbox_exec` 超时后原流程只提示 AI 决策，无人决策时命令永久挂起；现在宽限期（默认 60s）到期且 AI 未做任何决策时自动强停并移出活动表。
- **P1 IPC 路径一致性**：IPC 执行请求原 `TimeoutMs=0`；宿主等待到期时只杀卫星进程、不清理命令进程树；`sandbox_exec_continue` 对 IPC 执行 ID 一律报不存在。
- **P2 运行预算目录与软提示**：`<background-status>` 摘要行内按任务类别附运行时长预算，达到预算 `WarnPercent`（默认 80%）后才出现软提示，不强迫、不改现有停止/续跑流程。

## 开关与参数

| 开关 / 参数 | 环境变量 | 层级 | 默认 |
|---|---|---|---|
| `SandboxTimeoutGuard` | `JCC_SANDBOX_TIMEOUT_GUARD` | 总开关 | `true` |
| `SandboxTimeoutAutoStop` | `JCC_SANDBOX_TIMEOUT_AUTO_STOP` | 子开关（父：`SandboxTimeoutGuard`） | `true` |
| `ToolTaskBudget` | `JCC_TOOL_TASK_BUDGET` | 总开关 | `true` |
| `ToolTaskBudgetNotice` | `JCC_TOOL_TASK_BUDGET_NOTICE` | 子开关（父：`ToolTaskBudget`） | `true` |
| `SandboxTimeoutGuard.AutoStopGraceMs` | `JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS` | 参数 | `60000` |
| `ToolTaskBudget.DefaultMs` / `ShellMs` / `ProcessMs` / `AgentMs` / `BuildMs` | `JCC_PARAM_TOOL_TASK_BUDGET_*_MS` | 参数 | `300000` / `600000` / `600000` / `1800000` / `600000` |
| `ToolTaskBudget.WarnPercent` | `JCC_PARAM_TOOL_TASK_BUDGET_WARN_PERCENT` | 参数 | `80` |

启动诊断：`[SANDBOX-TIMEOUT-GUARD] master=… autoStop=… graceMs=…`；`[BG-PROJECTION] … budget=… budgetNotice=… warnPercent=…`。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| P0 直跑路径超时兜底：`ArmAutoStop(executionId)` 在宽限期后检查执行代次并 `ForceStopExecution`；`SandboxActiveExecution.MarkDecision()` 令旧定时器作废；`ContinueExecutionAsync` 找不到执行 ID 的文案说明可能已被自动终止 | `SandboxManager.Execute.cs`（`ExecuteDirectlyAsync`、`ContinueExecutionAsync`）/ `SandboxManager.cs`（`ArmAutoStop`、决策代次）/ `SandboxTimeoutAutoStopTests` | ✅ 宽限期内无决策 → 强停并从 `_activeExecutions` 移除；宽限期内 `wait`/`stop` → 定时器按代次作废不误杀；总开关关闭 → 旧语义 | ✅ `SandboxTimeoutAutoStopTests` 3/3；真机（直跑）三档开关见下表 |
| P1 IPC 一致性：`BuildIpcRequest` 透传 `TimeoutMs=configuredTimeout`；卫星超时强杀命令并回 `TimedOut=true` → 宿主返回 `ForceStopped`；宿主等待窗口到期 `HandleIpcTimeout` 在开关开启时终止卫星进程树并返回 `ForceStopped`，关闭时保持旧 `TimedOut`；`KillSatelliteProcess` 用 `Process.Kill(entireProcessTree: true)` 连子进程一起终止 | `SandboxManager.Execute.cs`（`BuildIpcRequest`、`ExecuteViaIpcAsync`、`HandleIpcTimeout`）/ `SandboxIpcClient.cs`（`KillSatelliteProcess`）/ `SandboxIpcTypes.cs`（`SandboxExecuteResponse.TimedOut`）/ `SandboxSatelliteHost.cs`（超时 `Kill(entireProcessTree)` + `WaitForExit` + `TimedOut`） | ✅ 编译通过；真机 IPC-ON（卫星 `jcc-sandbox.exe` 复制到主程序输出目录）：`sandbox_exec custom 1s` 返回 `force_stopped`，`sandbox_exec_continue stop` 返回 `failed`（不存在或已完成），`jcc-sandbox` 与 `ping` 子进程均 0 残留；诊断 `[SANDBOX-AUTOSTOP] ipc executionId=… satelliteKill=true` | ✅ 开态真机见右；关态回退分支（`HandleIpcTimeout` 返回 `TimedOut`）由 TASK367 `SandboxIpcTimeoutTests` 假卫星确定性补齐（总开关关/子开关关均 `TimedOut` 且不杀卫星，3/3，见 TASK367） |
| P2 预算目录：`DigestEntry.Budget` 五类来源分别取 `ShellMs` / `ProcessMs` / `BuildMs` / `DefaultMs` / `AgentMs`；`BudgetSuffix` 达到 `WarnPercent` 才输出（≥100% 为「已用 N%，超出预算 X」，80~99% 为「已用预算 N%，预算 X」）；活跃时钟为零（未接入活跃时钟，如 `bash` 卸载出的后台 shell 任务）时预算占比退回创建时刻墙钟，避免恒为 0% | `BackgroundStatusDigestProvider.cs`（`BudgetSuffix`、`FormatGroup`、`BuildLegacyDigest`、`Collect*Entries*`）/ `BackgroundStatusDigestProviderTests` | ✅ 开关关闭或未到阈值零输出；达阈值行内出现软提示；显示时长 `Elapsed` 口径不变（仍为活跃时长，遵守 ADR 0177） | ✅ `BackgroundStatusDigestProviderTests` 27/27（新增 4 条：80% 提示、超预算文案、未达阈值不提示、零活跃时钟回退）；真机 `bridge_serve` 三档开关见下表 |
| 开关与参数登记 + 门禁 | `JccFeatureFlag` / `JccFeatureFlags` / `flags.yaml` / `params-guard.yaml` / `params-composition.yaml` | ✅ 4 开关全部父子分层、7 参数全部有 `FeatureFlagCatalog.Get*` 消费点、启动诊断 | ✅ `Verify-FeatureFlagCatalog.py` 通过（57 开关 / 6 阈值 / 1191 参数 / 97 TUI 参数，分域 16 文件） |

## 真机二值验收表（关 → 开）

夹具与原始输出：`.xxx/logs/accept/`；二进制 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；IPC 组额外把 `artifacts/bin/SandboxSatellite/Debug/net10.0/jcc-sandbox.{exe,dll,deps.json,runtimeconfig.json}` 复制到主程序输出目录（仅构建产物，不入库）。

### P0 沙箱超时兜底（`jcc mcp_serve --transport http --port 19903`，`sandbox_enter soft`，`sandbox_exec` 命令 `ping -n 25 127.0.0.1 > nul & echo alive> marker.txt`，`timeout=custom`、`customTimeoutSeconds=1`；超时后等 3500ms 不做决策，再 `sandbox_exec_continue action=stop`）

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `SandboxTimeoutGuard` 总开关 — 启动诊断 | `JCC_SANDBOX_TIMEOUT_GUARD=0`：`serve-off.err.log` `[SANDBOX-TIMEOUT-GUARD] master=False autoStop=False graceMs=1500` | `=1`：`serve-on.err.log` `[SANDBOX-TIMEOUT-GUARD] master=True autoStop=True graceMs=1500` | 开关状态可见 |
| 超时后等待 3.5s（宽限 1500ms）未决策 → `sandbox_exec_continue stop`（`probe-off.txt` vs `probe-on.txt`） | `pingProcessCountAfterWait=1`；continue 返回 `State: force_stopped`、`Elapsed: 4.9s`、`进程已被强行终止。`；服务端无 `[SANDBOX-AUTOSTOP]` | `pingProcessCountAfterWait=0`；continue 返回 `State: failed`、`Error: 执行 ID '76a5628104fa476e' 不存在或已完成（可能已自然结束、已被终止，或超时后无人决策被自动终止）`；服务端 `[SANDBOX-AUTOSTOP] executionId=76a5628104fa476e graceMs=1500` | 宽限期后命令进程已不在 → 执行已自动强停并移出活动表 |
| `SandboxTimeoutAutoStop` 子开关（总开关开、子开关关） | `JCC_SANDBOX_TIMEOUT_GUARD=1` + `JCC_SANDBOX_TIMEOUT_AUTO_STOP=0`：`serve-m1a0.err.log` `master=True autoStop=False`；`probe-m1a0.txt` `pingProcessCountAfterWait=1`、continue `State: force_stopped`、`进程已被强行终止。` | 同上行开启态 | 子开关关 → 回退旧语义；开 → 自动兜底 |
| 宽限期内有决策不误杀（`SandboxTimeoutAutoStopTests.TimedOut_DecisionMadeInGrace_SurvivesAndCompletes`） | —（单测三态：`TimedOut_DecisionMadeInGrace_SurvivesAndCompletes`、`TimedOut_NoDecisionWithinGrace_AutoStopsExecution`、`TimedOut_GuardOff_KeepsOldBehaviorWithoutAutoStop` 全过） | — | 决策代次作废旧定时器 |

### P1 IPC 路径（开态，`serve-ipc-on.err.log` / `probe-ipc-on.txt`）

| 行为 | 观测（同一输入，开态） | 差异判据 |
|---|---|---|
| 卫星执行超时（`sandbox_exec custom 1s`，`ping -n 25 … > nul & echo alive> marker.txt`） | `State: force_stopped`、`Elapsed: 1.0s`、`wallMs=1162`；服务端 `[SANDBOX-AUTOSTOP] ipc executionId=e64f74704c614d05 satelliteKill=true`；等 3500ms 后 `pingProcessCountAfterWait=0`；continue 返回 `State: failed` 不存在或已完成；结束后 `jcc-sandbox=0`、`ping=0` | 超时不挂起、卫星与命令进程树均被终止、执行不可续跑（旧版仅杀卫星会留下孤儿 `ping`，本次验收发现并由 `Kill(entireProcessTree: true)` 修复） |

### P2 运行预算软提示（`jcc bridge_serve --vendor openai --model gpt-4o` + MockServer 脚本两轮：第 1 轮 `bash` 后台 `ping -n 30 127.0.0.1`，第 2 轮提交 `go on`；`JCC_DTOT=0`、`JCC_PARAM_TOOL_TASK_BUDGET_DEFAULT_MS=1000`、`JCC_PARAM_TOOL_TASK_BUDGET_SHELL_MS=1000`；第 2 轮轮首注入 `<background-status>`）

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `ToolTaskBudget` 总开关 + `ToolTaskBudgetNotice` 子开关 | 两者均 `0`：`budget-OFF-jcc.err.txt` `[BG-PROJECTION] … budget=False budgetNotice=False warnPercent=80`；第 2 轮请求体摘要行 `- ping -n 30 127.0.0.1：bf52qsmkv 活跃 0s（起 22:17）`，`[BACKGROUND-DIGEST] 主代理步首注入后台摘要 长度=201`，无预算字样 | 两者均 `1`：`budget-ON-jcc.err.txt` `budget=True budgetNotice=True warnPercent=80`；摘要行 `- ping -n 30 127.0.0.1：bobngocz5 活跃 0s（起 22:16）（已用 607%，超出预算 1s）`，`长度=218` | 摘要行尾出现预算软提示 |
| `ToolTaskBudgetNotice` 子开关（总开关开、子开关关） | `budget-M1_N0-jcc.err.txt` `budget=True budgetNotice=False`；摘要行无预算字样，`长度=201` | 同上行开启态 | 子开关独立门控提示输出 |

## 验证记录

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools\scripts\Build-AllDomains.ps1 -Changed` → `[build] 通过：240 个项目，用时 00:44.85`（末次，日志 `.xxx/logs/build/20261225-221922-full.log`）。
- 单元测试：`Composition.Tests` 全量 1763/1763；`Guard.Security.Tests --filter Sandbox` 42/42（含 `SandboxTimeoutAutoStopTests` 3/3）；`BackgroundStatusDigestProviderTests` 27/27。
- 静态门禁：`Verify-FeatureFlagCatalog.py`（57 开关 / 6 阈值 / 1191 参数 / 97 TUI 参数）、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-TaskNumbering.py` 见提交前记录。
- 验收发现并修复的两处问题（均已含在上表复验）：① `bash` 卸载出的后台 shell 任务活跃时长为零，预算占比恒 0% 永不提示 → `BudgetSuffix` 在 `Elapsed<=0` 时退回 `StartedAt` 墙钟；② IPC 宿主超时只杀卫星进程会把卫星启动的命令进程留成孤儿 → `KillSatelliteProcess` 改为 `Kill(entireProcessTree: true)`。
- 未验证路径：真卫星自身按 `TimeoutMs` 先于宿主返回导致宿主侧关态回退分支无法在真机稳定复现，由 TASK367 `SandboxIpcTimeoutTests` 假卫星集成测试补齐；真实 LLM 端到端会话未执行（`<background-status>` 注入用真实 `jcc bridge_serve` + MockServer 验证，模型侧请求体取自 MockServer 捕获记录）。

<!-- 🤖 Auto Decision: 预算提示仅在达到 WarnPercent 后输出、不改停止/续跑流程；P0 以「宽限期 + AI 决策代次」替代固定超时即杀，保留 AI 的 wait/stop 选择权；P1 宿主超时默认终止卫星进程树并返回不可续跑，关闭开关回退旧 TimedOut；P2 活跃时钟为零时预算占比退回起跑墙钟（显示时长口径不变）。验证：全仓编译 240 项目通过；Composition.Tests 1763/1763、Guard 沙箱 42/42；真机三档开关与 IPC 开态证据在 .xxx/logs/accept/。 -->