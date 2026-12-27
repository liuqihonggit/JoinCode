# TASK374 — 门禁巡检缺陷补充与风格门禁每日化

<!-- TASK-STATUS
status: completed
evidence: 9 个全树门禁排除 .jcc 后由假红/超时转绿；StyleGate S3 归零；NullForgivingBudget 与分析器 JCC11003 口径对齐并修 59 处真违规，基线 526 -> 227 条；受影响 7 个测试工程 7688 用例编译零警告运行；Hands.ToolHandlers 并行 flaky 定位为 BackgroundEventMetrics 进程级静态计数跨类竞争，归入同一 xUnit Collection 后全量连跑 30/30 全过（修复前 10 次 2 次失败），Collection 关/开二值实测平均 3230ms / 3133ms（无延迟增加）；新增 Verify-SharedMetricsIsolation.py 静态防线并接入 PR 架构门禁（0.68s，注入缺失/冲突 Collection 均红、恢复转绿）；4 条已全绿的纯静态契约闸门接入 PR（合计 1.85s）；HonestyChecklist 18/18 done；全部相关静态门禁通过
updated: 2026-12-27
-->

- 状态：已完成（2026-12-27）
- 关联：ADR 0241（第六条【执法与基线】、第二十九条【门禁即防线】）· ADR 0209（JCC11003 抑制归零）· ADR 0187（CI 拓扑）· ADR 0023（减法思维）

## 1. 缺陷与根因

1. 运行期 `.jcc/worktrees`（4 个残留 worktree，408MB）已由 `/.jcc/` gitignore，但 9 个从仓库根全树扫描的门禁未排除该目录，残留副本进入扫描集，造成假红与超时。
2. `native_tui/src/NativeTui.Core/repl/ReplView.cs` 的 `ApplyContrastGuardrail` 使用 `canvasBg!.Value` 绕过可空检查，违反 StyleGate S3（生产代码禁止 null-forgiving）。
3. `Verify-StyleGate.py` 与 `Verify-NullForgivingBudget.py` 未接入 CI，违反 JCC-A 第二十九条；后者只用正则统计所有 `!`，与编译期分析器 `NullForgivingOperatorRule`（JCC11003）自动放行的三种合法模式口径不一致，产生大量假阳性；`--write-baseline` 又是无保护的整表覆盖，可一键放宽基线，与第六条「基线只减不增」冲突。
4. `Hands.ToolHandlers.Tests` 的 `RetryExhausted_IncrementsExhaustedMetric` 整组并行时偶发 `Expected 10 / Actual 11`：根因是 `BackgroundEventMetrics` 为进程级静态计数器，xUnit 默认按测试类并行，`BackgroundEventMetricsTests.TransientRetryCounters_RecordSeparately` 在别的测试类取 `before` 与 `after` 之间额外递增了 `TransientRetry`。这不是时序抖动，重试与延时无法消除共享状态竞争，延时反而拉宽碰撞窗口。

## 2. 补充

1. 9 个全树门禁的目录排除集合统一加入 `.jcc`：`Verify-AnalyzerGuidance.py`、`Verify-AnalyzerRuleIds.py`、`Verify-ComponentReferences.py`、`Verify-Invariants.py`、`Verify-NoLockPrimitives.py`、`Verify-NullForgivingBudget.py`、`Verify-RegistrationOrder.py`、`Verify-StyleGate.py`、`Verify-WarningSuppression.py`。`Verify-JccaRegulation.py` 的锁扫描复用 `Verify-NoLockPrimitives.SKIP_DIRS`，同步受益。
2. `ReplView.cs` 改用 `canvasBg is { } bg` 模式匹配绑定非空值，语义等价。
3. `Verify-NullForgivingBudget.py` 加入与 JCC11003 同口径的三种放行识别（`null!/default!` 实参或字段延迟初始化、前置非空断言、`out var` + 布尔断言），按行偏移索引消除全文件切片的性能退化；`--write-baseline` 增加单调收缩保护，遇到任何条目增加即拒绝写入并列出明细。
4. 按分析器建议修复 10 个测试文件中的 59 处真违规：前置 `Assert.NotNull` / `Should().NotBeNull()` 守卫，或 `Path.GetDirectoryName(...) ?? throw new InvalidOperationException(...)`；随后仅收缩基线（526 → 227 条，861 处存量，生产代码 0 处）。
5. 两个静态门禁接入 `.github/workflows/ci-daily-main-verify.yml` 的独立 `style-gate` job（每日 04:00 UTC 与 `workflow_dispatch` 触发），并闭环 `resources/honesty/checklist.yaml` 的 `jcca_gate_wiring` 项。
6. 新增 `core/BackgroundEventMetricsCollection.cs` 定义 xUnit Collection `"BackgroundEventMetrics"`，将本程序集内所有读写全局计数器的 3 个测试类（`ToolTaskHostRetryTests`、`BackgroundEventMetricsTests`、`SessionToolMapHardLimitTests`）归入同一 Collection 串行执行；其余 850+ 用例仍照常并行，零延时成本。
7. 新增 `Verify-SharedMetricsIsolation.py` 防止隔离回退：按 `.csproj` 分组识别触及进程级静态状态源的顶层测试类，若同一工程内 ≥2 个类触及同一状态源且存在 `Snapshot` 差值断言，则要求全部带同名 `[Collection("...")]`；`SHARED_SOURCES` 可登记后续新增的全局计数器。纯标准库静态扫描实测 0.68s，接入 PR 的 `ci-architecture.yml`（与 StyleGate/空值门禁放每日一轮不同，此项足够快），同步生成 `docs/reference/gates.md`。
8. 将 4 条已全绿的纯静态契约闸门接入 PR 的 `ci-architecture.yml`（`Verify-AnalyzerRuleIds.py` 133ms、`Verify-ExecutionToolRegistry.py` 171ms、`Verify-ToolExecutionPolicy.py` 156ms、`Verify-WarningSuppression.py` 1.39s，合计约 1.85s）；`Verify-ExecutionToolRegistry.py` 复用该 job 已安装的 PyYAML。门禁索引从 50 增至 51 后，剩余 6 条「本地」门禁全是真机 E2E 或需 `--scope` 参数的专用审计脚本。
9. 按「PR 快、慢的放每日」重新分层：把 PR 架构门禁中两项重型扫描（`Verify-Invariants.py --strict` 20.1s、`Verify-JccaRegulation.py` 7.1s）从 `ci-architecture.yml` 挪到 `ci-daily-main-verify.yml` 的独立 `heavy-architecture-gates` job，与 `style-gate` 并行；同步修正 `AGENTS.md` 的执法入口接线说明。PR 架构门禁串行耗时由 34.9s 降至约 7.2s（-79%），每日并行墙钟约 33s，静态防线覆盖不减。

### 2.1 PR / 每日门禁分层（第二十九条要求的说明）

门禁均接入 CI（每日 CI 同样满足第二十九条），按耗时分两层：

- **PR 快车道 `ci-architecture.yml`**：仅保留 ≤2.3s 的确定性快速闸门，串行实测约 7.2s。
- **每日 `ci-daily-main-verify.yml`**：`heavy-architecture-gates`（`Verify-Invariants.py --strict` 20.1s + `Verify-JccaRegulation.py` 7.1s）与 `style-gate`（`Verify-StyleGate.py` 12.5s + `Verify-NullForgivingBudget.py` 20.1s）并行，均为纯 Python 静态扫描；沿用 `platform-guard-macos` 的「挪到每日一轮」先例，避免每次 push 支付约 60s 串行成本。
- **仅本地运行**：5 条真机 E2E 需真实 `jcc.exe` / `jccperception.exe` 与 SSE mock，尚未验证在 CI runner 可稳定跑通，不盲目接线制造每日红灯；`Verify-DeadCode.py` 需 `--scope`/`--project` 与 `jcc-audit.exe`，属按需审计。

本地执行命令：

```bash
timeout 30 python3 non_deliverables_tools/scripts/Verify-Invariants.py --strict
timeout 30 python3 non_deliverables_tools/scripts/Verify-JccaRegulation.py
timeout 30 python3 non_deliverables_tools/scripts/Verify-StyleGate.py
timeout 30 python3 non_deliverables_tools/scripts/Verify-NullForgivingBudget.py
```

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| 9 个门禁补 `.jcc` 排除 | CI `Architecture Gate`、本地门禁 | 是 | 补充前 `ComponentReferences` EXIT=1、`NoLockPrimitives` 超时（单跑 74s 且假红）、`JccaRegulation` 29.8s；补充后分别 EXIT=0 / 6.5s、EXIT=0 / 19.5s、EXIT=0 / 6.85s；`Invariants` 22s → 17.9s；其余 6 项 EXIT=0 |
| `ReplView.cs` 消除 S3 违规 | StyleGate、native_tui 宿主 | 是 | `Verify-StyleGate.py` 补充前 S3=1 EXIT=1，补充后 `总计: 0` EXIT=0；`dotnet build native_tui/native_tui.slnx -c Debug` 0 警告 0 错误 |
| 空值门禁口径对齐 + 59 处真违规修复 + 单调收缩基线 | JCC11003 分析器、CI 每日门禁 | 是 | 口径对齐前 29 项漂移（93 处新增），对齐后收敛 10 文件 59 处真违规；修复后 `Verify-NullForgivingBudget.py` EXIT=0（生产 0 处 / 测试存量 861 处 / 227 文件），耗时 19.2s；7 个受影响测试工程编译零警告，Dream 229、Clock 311、Scheduling 287、Vault.Memdir 514、NativeTui 3509、Abs.Core 1984 全过 |
| 全局指标测试归入同一 xUnit Collection | `Hands.ToolHandlers.Tests`（3 个测试类） | 是 | 修复前全量连跑 10 次有 2 次 `RetryExhausted_IncrementsExhaustedMetric` 失败（Expected 10 / Actual 11）；修复后 `dotnet build` 0 警告 0 错误，全量 855 用例连跑 30/30 全过；其余 6 个受影响工程各连跑 3 次全过；Collection 关/开二值实测全量 10 次平均 3230ms（失败 1/10）→ 3133ms（失败 0/10），无延迟增加 |
| 共享状态隔离静态防线 | `ci-architecture.yml`（PR 快车道）、`docs/reference/gates.md` | 是 | 正常态 EXIT=0 / 0.68s（扫描 2584 个测试源文件）；注入「缺少 Collection」EXIT=1 精确列出 3 类、注入「Collection 名冲突」EXIT=1 精确标出冲突、恢复后 EXIT=0；`Sync-OrgReferenceDocs.py --check` 通过 |
| 4 条静态契约闸门接入 PR | `ci-architecture.yml`、`docs/reference/gates.md` | 是 | 4 脚本 EXIT=0，实测 133ms / 171ms / 156ms / 1389ms（合计 1.85s）；工作流 YAML 解析通过；门禁索引中未接 CI 项收敛为 6 条真机/专用脚本；其 PR 远端真跑待下一次触发验证 |
| 静态门禁每日 CI 化与诚实清单闭环 | `ci-daily-main-verify.yml`、`resources/honesty/checklist.yaml` | 是 | 工作流 YAML 解析通过；两个门禁本地 EXIT=0；`Verify-HonestyChecklist.py` 18 项 done / 0 pending；每日 job 的远端真跑待下一次定时触发验证 |
| PR / 每日门禁分层 | `ci-architecture.yml`、`ci-daily-main-verify.yml`、`AGENTS.md` | 是 | 搬迁前 PR 架构门禁 15 项串行 34871ms（Invariants 20114ms + JccaRegulation 7072ms 占 78%）；搬迁后 PR 保留 13 项串行 7275ms（约 7.3s，-79%），每日新增 `heavy-architecture-gates` 与 `style-gate` 并行；全部 21 项门禁与两份工作流 YAML 解析通过，门禁索引自动同步为 `ci-daily-main-verify.yml` |

## 4. 未处理项与后续

- `Check-TaskDocStatus.py` 5 个存量 warn（`docs/proposed/task` 中无 TASK-STATUS 块的存量文档，147/152 已有状态块；其中 TASK262/263 明写「代码完成、PR 按用户决定暂缓、留本地 w4 分支」，补 `implemented` 状态块会与正向 PR 证据校验冲突，补 `in_progress` 又与正文矛盾，棘轮「改动后强制」有意保留宽容）。
- 门禁索引剩余 6 条「—（本地）」均为真机 E2E（BackgroundPerceptionFlow / PerceptionDaemonFlow / PerceptionDecisionFlow / SituationHostSwitch / SituationReactFlow，需真实 `jcc.exe` 与 daemon）或需 `--scope`/`--project` 与 `jcc-audit.exe` 的 `Verify-DeadCode.py`，不属 PR 通用静态门禁。
- `Verify-PerceptionDaemonFlow.py` 与 `Verify-PerceptionDecisionFlow.py` 是真机 E2E 验收脚本（默认单次 120s 超时），需真实 exe 与 daemon，不属于 30s 静态门禁；应以脚本自身默认超时运行，而非套用 `timeout 30`。
