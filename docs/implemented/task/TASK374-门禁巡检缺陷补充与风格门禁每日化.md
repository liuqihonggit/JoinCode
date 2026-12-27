# TASK374 — 门禁巡检缺陷补充与风格门禁每日化

<!-- TASK-STATUS
status: completed
evidence: 9 个全树门禁排除 .jcc 后由假红/超时转绿；StyleGate S3 归零；native_tui.slnx 编译 0 警告 0 错误；DocMetadata / TaskNumbering / TaskDocStatus / StyleGate 门禁通过
updated: 2026-12-27
-->

- 状态：已完成（2026-12-27）
- 关联：ADR 0241（第六条【执法与基线】、第二十九条【门禁即防线】）· ADR 0187（CI 拓扑）· ADR 0023（减法思维）

## 1. 缺陷与根因

1. 运行期 `.jcc/worktrees`（4 个残留 worktree，408MB）已由 `/.jcc/` gitignore，但 9 个从仓库根全树扫描的门禁未排除该目录，残留副本进入扫描集，造成假红与超时。
2. `native_tui/src/NativeTui.Core/repl/ReplView.cs` 的 `ApplyContrastGuardrail` 使用 `canvasBg!.Value` 绕过可空检查，违反 StyleGate S3（生产代码禁止 null-forgiving）。
3. `Verify-StyleGate.py` 未接入任何 CI 工作流，违反 JCC-A 第二十九条。

## 2. 补充

1. 9 个全树门禁的目录排除集合统一加入 `.jcc`：`Verify-AnalyzerGuidance.py`、`Verify-AnalyzerRuleIds.py`、`Verify-ComponentReferences.py`、`Verify-Invariants.py`、`Verify-NoLockPrimitives.py`、`Verify-NullForgivingBudget.py`、`Verify-RegistrationOrder.py`、`Verify-StyleGate.py`、`Verify-WarningSuppression.py`。`Verify-JccaRegulation.py` 的锁扫描复用 `Verify-NoLockPrimitives.SKIP_DIRS`，同步受益。
2. `ReplView.cs` 改用 `canvasBg is { } bg` 模式匹配绑定非空值，语义等价。
3. `Verify-StyleGate.py` 接入 `.github/workflows/ci-daily-main-verify.yml` 的独立 `style-gate` job（每日 04:00 UTC 与 `workflow_dispatch` 触发），PR 快车道零额外耗时。

### 2.1 为何不接入 PR CI（第二十九条要求的说明）

StyleGate 为纯 Python 标准库静态扫描，本地 Windows 连续三次实测 10802ms / 10842ms / 11861ms；PR 的 `ci-architecture.yml` 现有门禁串行实测 28285ms，接入将使其增加约 39%。按项目 `platform-guard-macos` 已有的「挪到每日一轮」先例，放在每日主干验证，兼顾防线自动化与 push 速度。

本地执行命令：

```bash
timeout 30 python3 non_deliverables_tools/scripts/Verify-StyleGate.py
```

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| 9 个门禁补 `.jcc` 排除 | CI `Architecture Gate`、本地门禁 | 是 | 补充前 `ComponentReferences` EXIT=1、`NoLockPrimitives` 超时（单跑 74s 且假红）、`JccaRegulation` 29.8s；补充后分别 EXIT=0 / 6.5s、EXIT=0 / 19.5s、EXIT=0 / 6.85s；`Invariants` 22s → 17.9s；其余 6 项 EXIT=0 |
| `ReplView.cs` 消除 S3 违规 | StyleGate、native_tui 宿主 | 是 | `Verify-StyleGate.py` 补充前 S3=1 EXIT=1，补充后 `总计: 0` EXIT=0；`dotnet build native_tui/native_tui.slnx -c Debug` 0 警告 0 错误 |
| StyleGate 每日 CI 化 | `ci-daily-main-verify.yml` | 是 | 工作流 YAML 结构核对通过；`Verify-StyleGate.py` 本地 EXIT=0；每日 job 的远端真跑待下一次定时触发验证 |

## 4. 未处理项与后续

- `Verify-NullForgivingBudget.py` 存在 29 项测试代码 null-forgiving 基线漂移（新增未登记、减少未同步、归零僵尸条目）。按 JCC-A 第六条「基线只减不增」，不得以 `--write-baseline` 放宽；需在后续任务中逐文件消除新增的 `!` 并同步收缩减少项。该门禁同样未接入 PR CI。
- `Verify-HonestyChecklist.py` 1 项 pending；`Check-TaskDocStatus.py` 5 个存量 warn（存量宽容）。
- `Verify-PerceptionDaemonFlow.py` 与 `Verify-PerceptionDecisionFlow.py` 本地 30s 超时（扫描 AppData 下 perception ledger，未列入 CI 调用清单）。
