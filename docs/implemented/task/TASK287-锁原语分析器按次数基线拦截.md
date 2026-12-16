# TASK287 锁原语分析器按次数基线拦截（JCC4008 根治）

- 状态：已完成（2026-12-16）
- 起点：`w3 = a238e688f`（PR #1060，CI 曾因 `GoalEngineTests.cs` 基线 5 -> 6 失败，已临时改 TCS 恢复）
- 用户输入：「原因是什么呀？为什么语法分析器没有检测出来你上锁了？」→「那你改啊，根治啊」

## 1. 根因

| # | 问题 | 后果 |
|---|------|------|
| 1 | `ForbiddenLockPrimitiveRule.LoadBaseline` 只保存基线里的**文件路径**，丢弃 `|次数`；`Report` 命中路径即整文件 `return` | 存量基线文件里新增锁原语时，`dotnet build` 零诊断，分析器形同虚设 |
| 2 | 唯一能抓到「存量文件 +1」的是 CI 的 `Verify-NoLockPrimitives.py` 文本计数，不属于本地编译/单测链路 | 开发者本地全绿，CI 才红 |
| 3 | 基线 `|0` 条目 `GoalStateUpdater.cs` 是历史「分析器专用整文件豁免」；该文件当前已无锁类型引用 | 一条无期限的整文件豁免，脚本 `--write-baseline` 还会永久保留 |

## 2. 修复

- `modules/generators/aot_safety_generator/rules/concurrency/ForbiddenLockPrimitiveRule.cs`
  - 基线解析为 `(路径, 允许次数)`：缺失或非法次数按 0 处理（fail-closed）。
  - 节点分析阶段只记录出现位置（路径、Location、构造、替换建议、SpanStart），不再按文件提前放行。
  - `RegisterCompilationEndAction` 按文件分组、按源码位置排序，扣除基线次数后**只对超出部分**在原始位置报 `JCC4008`（同一文件额度内仍不报，超额新增必报）。
  - `|0` 不再整文件豁免：任何出现都会被报出。
- `modules/generators/aot_safety_tests/ForbiddenLockPrimitiveRuleTests.cs`
  - `BaselinedFile_WithinAllowedCount_NoDiagnostic`（2 处、额度 2，不报）
  - `BaselinedFile_ExceedingAllowedCount_ReportsNewOccurrence`（2 处、额度 1，报第 2 处）
  - `BaselinedFile_ZeroAllowance_DoesNotExemptWholeFile`（1 处、额度 0，必须报）
- `non_deliverables_tools/scripts/Verify-NoLockPrimitives.py`
  - 基线格式注释改为「分析器与脚本均按次数限量校验，超出即失败」；`write_baseline` 不再保留 `|0` 豁免条目；对账循环对 0 次条目按普通条目校验（已归零即报僵尸）。
- `non_deliverables_tools/lock_gate/lock-primitive-baseline.txt`
  - 删除陈旧的 `modules/storage/clock/goal/core/goal_engine/GoalStateUpdater.cs|0`；其余 28 个文件 64 处存量不变。

## 3. 验收（真实编译/测试，非仅单测）

| 项 | 结果 | 证据 |
|---|---|---|
| 分析器全量测试 | `AotSafety.Tests` **336/336** 通过（含新增 3 条基线计数用例） | `dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj` |
| 全量编译（新分析器生效） | `build/sln/JoinCode.slnx` **0 警告 0 错误**（3m49s），存量基线 64 处全部在额度内不被误伤 | `.xxx/task285/full_build_lockfix.log` |
| 负向真实编译验证 | 临时在 `GoalEngineTests.cs`（基线 5）新增 `System.Threading.SemaphoreSlim` 字段，`dotnet build Clock.Tests.csproj` 失败并报 `GoalEngineTests.cs(342,19): error JCC4008: 检测到 SemaphoreSlim…`；还原后 `Clock.Tests` 再次 **0 警告 0 错误** | `.xxx/task285/negative_build.log` |
| 文本门禁 | `Verify-NoLockPrimitives.py` 通过：`28 个文件, 64 处存量` | 终端输出 |
| 静态门禁 | `Verify-TaskNumbering.py`、`Check-TaskDocStatus.py --scope all` 通过 | 终端输出 |

## 4. 边界与后续

- 分析器改用编译结束汇总后报诊断：批构建/CI 判定不变；IDE 刷新时机由「单节点」变为「整项目分析结束」，略有延迟但不再漏报存量文件新增。
- 历史 `|0` 豁免机制一并移除；若未来确需仅分析器可见的间接消费豁免，必须改为显式按次数基线，而不是整文件跳过。
- B6 归档锁生态时仍按 ADR 0158 将基线与分析器一并清零。
