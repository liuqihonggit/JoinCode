# TASK367 预算护栏细化与校准记账落地

- 状态：已完成
- 日期：2026-12-25
- 范围：`modules/abstractions/abstractions_primitives_shared`、`modules/composition/composition`、`modules/guard/guard_sandbox`、`modules/guard/guard_security_tests`、`modules/composition/composition_tests`、`resources/config/feature_flags/params-composition.yaml`、`resources/composition/services/di.yaml`、`docs/reference`
- 设计依据：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)、[ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 目标

在 TASK366「预算软提示 + 沙箱超时兜底」基础上把预算护栏做细做全：

1. **按上次预算超时校准**：同类任务上次超预算时，下一次预算按上次实际耗时向上取整到秒抬高，并在摘要后缀注明「按上次超时 X 校准」。
2. **统一设定预算时间**：`ToolTaskBudgetConfig` 作为唯一读取点，集中读取五类预算、告警百分比与超预算校准有效期。
3. **本次实际运行落账**：`ToolTaskBudgetLedger` 持久化 JSONL（`{JccDirectory}/budget/tool-task-ledger.jsonl`），任务完成时把实际耗时、当时生效预算与是否超预算写入账本；同 `(类别, 句柄)` 幂等。
4. **时间参数防负值/越界并报错提示 AI**：`TimeParameterGuard` 拒绝负值、超过 30 天与百分比越界，回退安全默认值并经摘要注入 `⚠ 参数配置错误（已回退默认值，防护仍生效）`。
5. **补验此前未验证路径**：用假卫星进程确定性验证 TASK366 遗留的 IPC 超时关态回退分支（总开关关、子开关关），不再依赖不可复现的真卫星竞态。

## 开关与参数

| 开关 / 参数 | 环境变量 | 层级 | 默认 |
|---|---|---|---|
| `ToolTaskBudget` | `JCC_TOOL_TASK_BUDGET` | 总开关（控预算、记账与校准） | `true` |
| `ToolTaskBudgetNotice` | `JCC_TOOL_TASK_BUDGET_NOTICE` | 子开关（仅控摘要软提示显示） | `true` |
| `ToolTaskBudget.DefaultMs` / `ShellMs` / `ProcessMs` / `AgentMs` / `BuildMs` | `JCC_PARAM_TOOL_TASK_BUDGET_*_MS` | 参数 | `300000` / `600000` / `600000` / `1800000` / `600000` |
| `ToolTaskBudget.WarnPercent` | `JCC_PARAM_TOOL_TASK_BUDGET_WARN_PERCENT` | 参数（1-100） | `80` |
| `ToolTaskBudget.OverrunMemoryMs` | `JCC_PARAM_TOOL_TASK_BUDGET_OVERRUN_MEMORY_MS` | 参数（超预算校准有效期） | `86400000` |
| `SandboxTimeoutGuard.AutoStopGraceMs` | `JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS` | 参数（经校验回退 60s） | `60000` |

启动诊断：`[TOOL-TASK-BUDGET] 参数非法已回退默认值：…`、`[SANDBOX-TIMEOUT-GUARD] … graceMs=…`、`[BG-PROJECTION] … ledger=injected`、`[BUDGET-LEDGER] record …`。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 时间参数校验：`TimeParameterGuard.DurationMs` 拒绝负值与 >30 天（`MaxDurationMs=2592000000`），`Percent` 拒绝 <1 或 >100；非法时回退默认并登记全局错误表（按 key 去重） | `ToolTaskBudgetConfig.cs`、`SandboxManager.cs`（`AutoStopGrace`）、`BackgroundStatusDigestProvider.cs`（摘要注入/零句柄仍注入） | ✅ 负值、超限、越界与合法边界均回退且不抛异常 | ✅ `ToolTaskBudgetLedgerTests` 12/12（含负值/超限/越界/合法边界）；真机负值参数见下表 |
| 预算配置：新增 `ToolTaskBudgetConfig` 统一读取五类预算、`WarnPercent`、`OverrunMemory`；`params-composition.yaml` 新增 `OverrunMemoryMs` 并登记 env | `ToolTaskBudgetConfig.cs`、`BackgroundStatusDigestProvider.cs`、`params-composition.yaml` | ✅ 全部参数经 `FeatureFlagCatalog.Get*` 消费，启动诊断打印非法项 | ✅ `Verify-FeatureFlagCatalog.py`（57 开关 / 6 阈值 / 1192 参数）；真机 `[TOOL-TASK-BUDGET]` 诊断 |
| 预算账本：`ToolTaskBudgetLedger` 持久化 JSONL、启动恢复最近 500 条、坏行跳过、同 `(类别, 句柄)` 幂等、按 `OverrunMemoryMs` 过滤过期超预算记录；`RecordCompletedAsync` 覆盖 shell 终态、build 终态、tooltask 终态、agent 结果、进程消失对账 | `ToolTaskBudgetLedger.cs`、`BackgroundStatusDigestProvider.cs`、`di.yaml`（`service/ToolTaskBudgetLedger`） | ✅ 完成即落账；重复调用不重复追加；账本读取/写入失败只打诊断不阻断回合 | ✅ `ToolTaskBudgetLedgerTests` 12/12、`BackgroundStatusDigestProviderTests` 30/30；真机 `task367-on-result.txt` 账本落盘与 `[BUDGET-LEDGER] record` 见下表 |
| 按上次超时校准：`ResolveBudget` 读取同类最近有效超预算记录，将其 `ActualMs` 向上取整到秒作为本次有效预算；`BudgetSuffix` 追加「按上次超时 X 校准」；记录超预算判定使用记账时生效预算 | `BackgroundStatusDigestProvider.cs`（`ResolveBudget`、`BudgetSuffix`、`RecordCompletion`） | ✅ 上次超 3662ms/预算 1000ms → 本次预算 4s、后缀「按上次超时 3s 校准」；过期/未超预算不校准 | ✅ `ToolTaskBudgetLedgerTests`、`BackgroundStatusDigestProviderTests`；真机 `task367-on-result.txt` request[3] 见下表 |
| 补验 IPC 超时关态分支：假卫星只回 shutdown 应答、不回执行应答，使宿主侧超时确定性发生；三档验证开态强停、总开关关态/子开关关态保持 `TimedOut` 且不杀卫星 | `SandboxIpcTimeoutTests.cs`、`SandboxTimeoutAutoStopTests.cs`（串行集合） | ✅ 总开关关、子开关关均不杀卫星且 `ErrorMessage=null`；开态 `ForceStopped` + `已终止沙箱卫星进程` | ✅ `Guard.Security.Tests --filter SandboxTimeoutAutoStopTests\|SandboxIpcTimeoutTests` 6/6，耗时 11s（修复假卫星误把上一条 execute 的 RequestId 回给 shutdown 导致 Dispose 空等 60s 的测试缺陷） |

## 真机二值验收表（关 → 开）

夹具与原始输出：`.xxx/logs/accept/`；二进制 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；夹具 `task367-mock.json`（第 1 轮后台 `ping -n 3`，第 2 轮后台 `ping -n 30`，第 3 轮取摘要）、`task367-badparam-mock.json`、探针 `task367_bridge_probe.ps1`；每档用 `JCC_APP_DATA_FOLDER` 指向独立目录隔离账本；`JCC_PARAM_TOOL_TASK_BUDGET_DEFAULT_MS=1000`、`SHELL_MS=1000`。

### 预算护栏与校准（`jcc bridge_serve --vendor openai --model gpt-4o`，第 1 轮后等 4s、第 2 轮后等 3s 再提交下一轮）

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `ToolTaskBudget` 总开关：记账落盘 + 校准预算 | `JCC_TOOL_TASK_BUDGET=0`、`NOTICE=0`：`task367-off-result.txt` `[BG-PROJECTION] … budget=False budgetNotice=False … ledger=injected`；摘要行 `- ping -n 30 127.0.0.1：bygjjg60t 活跃 0s（起 22:58）` 无预算/校准字样；`ledgerPath=…/budget/tool-task-ledger.jsonl MISSING` | `=1`：`task367-on-result.txt` `budget=True budgetNotice=True`；`[BUDGET-LEDGER] record category=shell handle=b76l8ddoh actualMs=3662 budgetMs=1000 overrun=True`；摘要行 `- ping -n 30 127.0.0.1：bhfof4ahc 活跃 0s（起 22:59）（已用 191%，超出预算 4s，按上次超时 3s 校准）`；账本文件 `{"Category":"shell","Handle":"b76l8ddoh","Subject":"ping -n 3 127.0.0.1","ActualMs":3662,"BudgetMs":1000,"Overrun":true,"FinishedAtMs":…}` | 关态不落账、不校准、无预算提示；开态完成即落账，下次同类预算由 1000ms 抬高到 4s 并注明校准依据 |
| `ToolTaskBudgetNotice` 子开关（总开关开） | `JCC_TOOL_TASK_BUDGET=1`、`JCC_TOOL_TASK_BUDGET_NOTICE=0`：`task367-noticeoff-result.txt` `budget=True budgetNotice=False`；`[BUDGET-LEDGER] record … actualMs=2547 budgetMs=1000 overrun=True` 仍落账；摘要行 `- ping -n 30 127.0.0.1：bnjymgm85 活跃 0s（起 23:00）` 无预算/校准字样 | 同上行开启态（`NOTICE=1`） | 子开关只控制提示显示：关态仍记账但摘要不显示预算后缀；开态显示「超出预算 4s，按上次超时 3s 校准」 |
| 负值/越界参数回退并报错提示 AI | 无独立关态（非法参数本身就是错误输入）；同一输入 `ShellMs=-5000`、`DefaultMs=-1`、`WarnPercent=0`、`AutoStopGraceMs=-5000`：`task367-badparam-result.txt` 进程正常退出 `exit=0`；`[TOOL-TASK-BUDGET] 参数非法已回退默认值：…（四条）`；`[SANDBOX-TIMEOUT-GUARD] … graceMs=60000`；第 1 轮请求体即注入 `<background-status>` 四行 `⚠ 参数配置错误（已回退默认值，防护仍生效）：…` | 合法参数默认值（前两行开启态）无 `⚠ 参数配置错误` 行 | 负值/越界被拒绝并按项回退默认值，错误逐项进入摘要提示 AI；进程不崩、防护保持生效 |

### IPC 超时关态补验（`SandboxIpcTimeoutTests`，假卫星确定性触发宿主侧超时）

| 行为 | 关态（同一输入） | 开态（同一输入） | 差异判据 |
|---|---|---|---|
| `SandboxTimeoutGuard` 总开关（`=0` vs `=1`，子开关保持 `1`） | `IpcTimeout_GuardOff_KeepsTimedOutWithoutKillingSatellite`：`State=TimedOut`、`KillCount=0`、`ErrorMessage=null` | `IpcTimeout_GuardOn_KillsSatelliteAndReturnsForceStopped`：`State=ForceStopped`、`KillCount=1`、`ErrorMessage` 含「已终止沙箱卫星进程」 | 关态回退旧语义不杀卫星；开态超时强停 |
| `SandboxTimeoutAutoStop` 子开关（总开关开、子开关 `0`） | `IpcTimeout_AutoStopOff_KeepsTimedOutWithoutKillingSatellite`：`State=TimedOut`、`KillCount=0`、`ErrorMessage=null` | 同上开启态 | 子开关关闭不得强停卫星 |

## 验证记录

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools\scripts\Build-AllDomains.ps1 -Changed` → `[build] 通过：240 个项目，用时 02:09.63`，日志 `.xxx/logs/build/20261225-225256-full.log`。
- 单元/集成测试：`Composition.Tests --filter BackgroundStatusDigestProviderTests|ToolTaskBudgetLedgerTests` 42/42（0.9s）；`Guard.Security.Tests --filter SandboxTimeoutAutoStopTests|SandboxIpcTimeoutTests` 6/6（11s）。
- 静态门禁：`Verify-FeatureFlagCatalog.py`（57 开关 / 6 阈值 / 1192 参数 / 97 TUI 参数）、`Verify-JccaRegulation.py`（11 章 / 43 条、172 生产项目归层、0 新增违规）、`Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-PartCatalog.py`（nodes=276 / services=942）、`Sync-CatalogDocs.py --check` 均通过；`Sync-OrgReferenceDocs.py` 已刷新 `docs/reference/params.md`、`modules.md`。
- 验收发现并修复：① 假卫星 `RespondingStream` 原先对累积文本取第一条 RequestId，把 execute 的 `1` 回给 shutdown 请求 `2`，导致客户端 Dispose 等满 60s；改为按行处理并只匹配 shutdown 行的 RequestId 后 3 条测试由 2m03s 降至 3s；② 沙箱宽限期读取从静态缓存改为每次起算 `ResolveAutoStopGrace()`，修复全量测试先触发类型初始化后固定默认 60s、使自动兜底用例退化为 `ForceStopped` 的顺序依赖（`Guard.Security.Tests` 全量 1548 通过 / 2 跳过）。
- 未验证路径：真卫星自身先于宿主超时返回（两侧竞态），关态分支无法在真机上稳定复现，改由假卫星集成测试确定性覆盖；真实 LLM 端到端未执行（摘要经 MockServer 捕获请求体验证）。

<!-- 🤖 Auto Decision: 预算记账走独立 JSONL 账本并仅由 ToolTaskBudget 总开关控制，Notice 子开关只管显示；超预算校准按上次 ActualMs 向上取整到秒且限有效期，过期回到配置预算；非法时间参数统一回退默认并注入摘要而非抛异常；IPC 关态回退分支用假卫星测试补齐。替代方案：不落盘的内存账本无法跨重启校准；直接抛异常会阻断回合。验证：全仓 240 项目通过，42+6 测试通过，真机 off/on/noticeoff/badparam 四档证据与账本落盘见 .xxx/logs/accept/task367-*。 -->