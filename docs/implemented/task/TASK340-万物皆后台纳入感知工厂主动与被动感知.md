# TASK340-万物皆后台纳入感知工厂（主动与被动感知）

- 状态：completed
- 日期：2026-12-22

> 关联：[DSG078](../design/DSG078-感知推荐决策闭环与AB实验设计.md) §9 / [ADR 0217](../adr/architecture/0217-react-loop-perception-state.md) / [ADR 0198](../adr/architecture/0198-background-status-digest-and-await-gate-validation.md) / [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) / [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)
>
> 执行约定：每完成一项就在本文件与 TaskList 打勾；真机验收未通过不得勾「已验收」。带开关的行为变更按 ADR 0241 第十三条/第二十五条做「关闭 → 开启」二值对比，逐项打勾。

## 任务清单（逐项打勾）

- [x] P1 先落文档：TASK340 + DSG078 §9（主动/被动语义、provider/规则/选项/开关、验收表）
- [x] P2 工厂目录与强类型 key：新增 `background` provider、`background.tasks_active`/`background.task_lost` 规则、`background_inspect/background_wait/background_continue/background_restart` 选项；同步 `PerceptionCatalogIds`、`providers/rules/options.yaml`
- [x] P3 开关：新增 `BackgroundPerception`（默认启用，`parent: Perception`）同步 `JccFeatureFlag`、`JccFeatureFlags`、`flags.yaml`
- [x] P4 工厂装配：`BackgroundPerceptionProvider` 纳入 `PerceptionRuntimeFactory.Builders`；保留 `services/query.yaml` 的 `BackgroundPerceptionSource` 声明以满足服务装配声明只增不减门禁，`di-sources` 按 `Kind.Background` 过滤，避免重复装配
- [x] P5 主动/被动感知落地：`BackgroundPerceptionSource` 产出运行中句柄（带 `InspectHint` 主动查看入口）、条件评估、`background.tasks_active` 推荐卡；失联事件升级 `background.task_lost` 推荐卡；评估/投递/决策/执行全走 DSG078 台账
- [x] P6 后台投影透出查看入口：`RunningHandle.InspectHint`/`PerceptionHandle.InspectHint` 由 `BackgroundStatusDigestProvider` 五类来源填充（shell/工具任务/编译/子代理；进程无稳定入口留空）
- [x] P7 测试：`BackgroundPerceptionSource` 单测（运行句柄+主动推荐+失联必达+评估+推荐关闭降级+去重稳定 ID）；目录门禁 `Verify-PerceptionCatalog.py` 通过
- [x] P8 真机验收：真实 jcc + 本地 SSE mock 验证 provider 日志 `providers=[...,background,...]`、被动失联/运行中句柄注入、主动查看入口（工具/选项）、台账记录与开关关闭；保留原始输出
- [x] P9 全仓编译 + 单测 + 文档门禁 + 真机证据回填，提交并 PR
- [x] P10 JCC-A 第十三条/第二十五条复审与开关层级收口：`SituationPerception`、`PerceptionRecommendations` 补 `parent: Perception`；`SituationPerception` 移出存量单级基线（`baseline_limit` 22 → 21）；感知域开关树为 `Perception → {SituationPerception, BackgroundPerception, PerceptionLedger, PerceptionRecommendations → PerceptionExperiments}`
- [x] P11 唯一标记收口：`token_budget` 生产代码中的 provider/rule/option/experiment 目录 key 全部改引 `PerceptionProviderIds`/`PerceptionRuleIds` 等强类型常量（旧代码扫描命中 8 处裸字面量，重构后 0 处）；`Verify-PerceptionCatalog.py` 新增 `literals` 门禁并收紧 `factory` 只认常量映射
- [x] P12 真机二值脚本：`Verify-BackgroundPerceptionFlow.py` 同一输入按「关闭子开关 → 开启 → 父开关关闭（子开关保持 1）」三场景执行，逐项断言并留存证据；新增 `PerceptionChildren_ParentDisabled_AllForcedDisabled` / `PerceptionChildren_ParentEnabled_RespectOwnHierarchy` 单测
- [x] P13 文档回填：TASK340 逐项二值验收表与原始输出、DSG078 §9.5、`docs/reference/gates.md` 同步

## 二值开关逐项验收（关闭 → 开启，JCC-A 第十三条 / 第二十五条）

- [x] `BackgroundPerception` 关闭态（`JCC_BACKGROUND_PERCEPTION=0`，同一输入）：工厂仍创建 Session，但 `providers=[environment,situation,long-task-pump,tool-task-watchdog,di-sources]`（无 `background`）；无 `[PERCEPTION] background wired`；模型请求无 `background.tasks_active` / `rec-bg-active-`；台账无 `background.*` 规则记录
- [x] `BackgroundPerception` 开启态（同一输入，先关后开）：`providers=[environment,situation,long-task-pump,tool-task-watchdog,background,di-sources]`；`[PERCEPTION] background wired digest=True`；`di-sources skipped=1` 证明后台源由 `background` provider 独占；模型请求收到 `background.tasks_active` 推荐卡、三选项与主动查看入口；台账记录 `evaluation(met)` → `delivered` → `decision(chosen/background_inspect)` → `execution(succeeded)`
- [x] `BackgroundPerception` 二值差异：关闭态无 provider/推荐/台账；开启态上述链路全部生效，且用户可见输出不泄漏 `PERCEPTION_DECISION` 协议行
- [x] 父开关 `Perception` 关闭态（`JCC_PERCEPTION=0`，同时显式设置 `JCC_BACKGROUND_PERCEPTION=1` 保持子开关为开）：启动诊断 `[PERCEPTION] recommendations=False ledger=False experiments=False`；`[PERCEPTION] disabled by JCC_PERCEPTION`；无 Session provider 日志、无 `background wired`、非系统消息无 `<perception>`/后台推荐、`ledger_entries=0`
- [x] 父开关 `Perception` 开启态（上文 `BackgroundPerception` 开启场景）：子开关按自身值生效，`recommendations=True ledger=True experiments=True`
- [x] 父级级联差异：父开子开时后台感知完整生效；父关子开时全部子开关级联为 False 且不创建感知 Session
- [x] 开关分级静态门禁：`Verify-FeatureFlagCatalog.py` → `31 开关（多级 10 / 单级存量基线 21）/ 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）`
- [x] 唯一标记静态门禁：`Verify-PerceptionCatalog.py` → `[OK] literals: token_budget 生产代码未裸写 provider/rule/option/experiment 目录字面量`；对重构前源码做负向探针命中 8 处裸字面量
- [x] 层级级联单测：`JccFeatureFlagsTests` 24/24 通过（含新增感知父级关闭/父级开启两条）；全量 `Abs.Core.Tests` 1769/1769、`Brain.Other.Tests` 807/807 通过

## 设计要点

- 唯一入口仍是 `IPerceptionRuntimeFactory`：`background` provider 显式登记在 `resources/config/perception/providers.yaml`；DI 集合里的后台源由 `di-sources` 按 `Kind.Background` 过滤，不再借 `di-sources` 隐身装配。
- **主动感知（AI 主动拉取）**：AI 按需调用既有后台工具（`shell_background_list`/`shell_background_output`、`tool_task_list`/`tool_task_output`、`build_queue_status`/`build_output`、`agent_list`/`agent_status`）；感知句柄携带 `InspectHint`，运行中推荐卡提供 `background_inspect` 选项。
- **被动感知（宿主主动推送）**：每轮由工厂 provider 自动采集五类后台运行句柄并注入（已有 `<background-status>` 摘要时按既有去重规则抑制句柄重复渲染）；失联事件保持 `MustDeliver`；推荐卡等待 `PERCEPTION_DECISION` 回填。
- **条件可记录**：`background.tasks_active` 与 `background.task_lost` 每次状态变化写 `evaluation`（Met/NotMet、Eligible、SuppressedReason），后续投递/决策/执行沿用 DSG078 台账。
- **不重复注入**：终态结果通知仍走既有 `<task-notification>`/通知队列；感知工厂只负责“此刻在跑什么、查看入口、失联必达与决策”。
- **开关层级**：感知域所有行为开关挂在 `Perception` 总开关下；父级关闭时 `FeatureFlagCatalog.GetBoolCore` 递归返回 false。`EnvironmentInbox` / `LongTaskPump` / `ToolWatchdog` 同时控制感知工厂外功能，本轮不强行改挂，仍按存量基线保留。

## 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `background` provider 登记 YAML + 工厂 Builders + `BackgroundPerception`（parent=Perception） | `PerceptionRuntimeFactory`、`PerceptionCatalog`、`QueryEngine` | 是 | 是：真机 run6 关闭态 `providers=[environment,situation,long-task-pump,tool-task-watchdog,di-sources]` / 开启态 `providers=[...,background,di-sources]` 且 `background wired digest=True`；父开子开、父关子开级联证据见下 |
| 主动查看入口（`InspectHint` + 推荐选项）与被动投影/失联必达 | `BackgroundStatusDigestProvider`、`BackgroundPerceptionSource`、`PerceptionSession` | 是 | 是：真机 `<perception>` 注入后台推荐卡与 `background_inspect/wait/continue` 选项、主动查看入口；失联必达/重启用例见单测 |
| 条件评估/推荐/决策/执行台账 | `PerceptionSession`、`PerceptionLedger` | 是 | 是：真机台账记录 `background.tasks_active` evaluation not-met→met、delivered、decision chosen `background_inspect`、execution succeeded `calls=1;failures=0;tools=tool_task_list` |
| 感知域开关层级与唯一标记收口 | `flags.yaml`、`flag-hierarchy-baseline.txt`、`EnvironmentPerceptionProvider/Source`、`BackgroundPerceptionSource`、目录门禁 | 是 | 是：`Verify-FeatureFlagCatalog.py` 多级 10 / 单级基线 21；`Verify-PerceptionCatalog.py` literals 通过；`JccFeatureFlagsTests` 24/24 |
| 真机二值验收与门禁 | `Verify-BackgroundPerceptionFlow.py`、`Verify-PerceptionCatalog.py`、单测 | 是 | 是：run6 三场景 21 项 `[OK]`，见下方原样输出 |

## 验收记录（原样输出）

### 1. 目录与门禁

```text
[OK] yaml-schema: providers=6, options=8, rules=9, experiments=1
[OK] constants: provider/rule/option/experiment/variant 常量与 YAML 双向一致
[OK] embedded: Brain.Query.csproj 内嵌 4 个感知 YAML 且 LogicalName 一致
[OK] factory: 6 个 provider 均在 PerceptionRuntimeFactory 中有常量构建器映射
[OK] literals: token_budget 生产代码未裸写 provider/rule/option/experiment 目录字面量
[OK] 感知目录门禁全部通过
[OK] 开关目录通过：31 开关（多级 10 / 单级存量基线 21）/ 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
```

旧代码负向探针（`git show HEAD` 的三个生产文件 → 新 `literals` 规则）：

```text
old_literal_offenders=8
  EnvironmentPerceptionSource.cs:62 "environment"
  EnvironmentPerceptionSource.cs:240 "environment_round_zero"
  EnvironmentPerceptionSource.cs:250 "environment_round_zero"
  EnvironmentPerceptionSource.cs:258 "git_worktree_overlap"
  EnvironmentPerceptionSource.cs:268 "git_worktree_overlap"
  EnvironmentPerceptionProvider.cs:12 "environment_round_zero"
  BackgroundPerceptionSource.cs:26 "background"
  BackgroundPerceptionSource.cs:54 "background"
```

### 2. 编译与单测

```text
> dotnet build modules\apps\cli\JoinCode.csproj -c Debug --nologo -m
已成功生成。
    0 个警告
    0 个错误

> pwsh -NoProfile -File non_deliverables_tools\scripts\Build-AllDomains.ps1
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 02:16.79

> dotnet test test\unit\abs.core.tests\Abs.Core.Tests.csproj -c Debug --nologo --no-build
已通过! - 失败:     0，通过:  1769，已跳过:     0，总计:  1769，持续时间: 534 ms - JoinCode.Abs.Core.Tests.dll (net10.0)

> dotnet test modules\cognition\brain_other_tests\Brain.Other.Tests.csproj -c Debug --nologo --no-build
已通过! - 失败:     0，通过:   807，已跳过:     0，总计:   807，持续时间: 9 s - JoinCode.Brain.Other.Tests.dll (net10.0)
```

### 3. 后台感知真机二值验收（run6）

命令：`python non_deliverables_tools/scripts/Verify-BackgroundPerceptionFlow.py --workdir .xxx/e2e/background-flow-run6`

```text
[INFO] workdir=D:\project\w1\.xxx\e2e\background-flow-run6
[INFO] off: exit=0 requests=2 ledger_entries=7
[OK] off: 进程正常结束
[OK] off: 感知工厂仍创建 Session 但 provider 列表不含 background
[OK] off: 未装配 background 源
[OK] off: 不注入 background.tasks_active 推荐卡
[OK] off: 不写 background 规则台账
[INFO] on: exit=0 requests=3 ledger_entries=13
[OK] on: 进程正常结束
[OK] on: 感知工厂日志含 background provider
[OK] on: 工厂显式装配 background 且 digest=True
[OK] on: 后台源仅由 background provider 独占（di-sources 过滤）
[OK] on: 模型收到 background.tasks_active 推荐卡与选项
[OK] on: 推荐卡带主动查看入口
[OK] on: 非系统消息收到 <perception> 片段
[OK] on: 用户可见输出不含 PERCEPTION_DECISION 协议行
[OK] on: 台账记录 background.tasks_active 评估 met
[OK] on: 台账记录推荐投递/选择 background_inspect/执行 succeeded
[INFO] parent-off: exit=0 requests=2 ledger_entries=0
[OK] parent-off: 进程正常结束
[OK] parent-off: 总开关关闭日志存在
[OK] parent-off: 子开关保持 1 时启动诊断全部级联为 False
[OK] parent-off: 未创建感知 Session（无 provider 会话日志与 background wired）
[OK] parent-off: 非系统消息不含感知片段与后台推荐
[OK] parent-off: 不写任何感知台账
[OK] 后台任务感知（主动查看 + 被动投影 + 子/父开关二值）真机验收通过
```

真机日志关键行（原样摘录，`background-off.log` / `background-on.log` / `background-parent-off.log`）：

```text
=== background-off.log ===
[PERCEPTION] di-sources skipped=1 background source(s) owned by background provider
[PERCEPTION] session sources=7 providers=[environment,situation,long-task-pump,tool-task-watchdog,di-sources] backgroundAlreadyInjected=False

=== background-on.log ===
[PERCEPTION] background wired digest=True
[PERCEPTION] di-sources skipped=1 background source(s) owned by background provider
[PERCEPTION] session sources=8 providers=[environment,situation,long-task-pump,tool-task-watchdog,background,di-sources] backgroundAlreadyInjected=False
[PERCEPTION-DECISION] rec=rec-bg-active-35651fabc7455729 kind=chosen option=background_inspect rule=background.tasks_active

=== background-parent-off.log ===
[PERCEPTION] recommendations=False ledger=False experiments=False
[PERCEPTION] disabled by JCC_PERCEPTION
```

真机请求中模型实际收到的感知片段（原样摘录）：

```text
<perception>
[观察] 后台任务运行中｜后台有 1 项在跑：web_to_markdown（tooltask-2ab578ec34f8）。可主动查看、等候或继续当前工作；主动查看入口：tool_task_list / tool_task_output。 <!-- jcc-alarm:background-active:35651fabc7455729 -->
  推荐ID: rec-bg-active-35651fabc7455729；规则: background.tasks_active@1
  可选项: background_inspect=主动查看后台任务状态与输出（只读）；background_wait=等候后台任务完成（只读）；background_continue=不等待，继续当前工作（只读）
  也可选择 ignore=忽略或 decline=拒绝
  如采纳，请在回复末尾单独一行: PERCEPTION_DECISION: rec=rec-bg-active-35651fabc7455729; choice=<选项ID|ignore|decline>; note=<可选>
- [后台] web_to_markdown：tooltask-2ab578ec34f8（0s，查看：tool_task_list / tool_task_output）
</perception>
```

### 4. 既有感知推荐决策链路回归

命令：`python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py --workdir .xxx/e2e/perception-flow-task340-regression`

```text
[INFO] workdir=D:\project\w1\.xxx\e2e\perception-flow-task340-regression
[OK] chosen: 台账记录合法的 chosen 决策
[OK] chosen: 台账观察到工具执行 succeeded
[OK] ignored: 台账记录 ignored 且不执行
[OK] invalid: 非法选项记为 invalid/invalid-option
[OK] silent: 收尾记录 no-decision
[OK] off: 推荐开关关闭不注入推荐卡
[OK] off: 冲突事件仍以普通文本投递
[OK] ab: 真实 jcc 多次会话同时覆盖 A/B 两个变体
[OK] ab: jcc perception report 成功输出 A/B 报表
[OK] ab: jcc perception report --format json 输出实验指标
[OK] host: 恢复同一会话命中 env=Switched
[OK] host: 同会话保持同一实验变体
[OK] 感知推荐/决策/执行/实验真机验收通过
```

### 5. 未验证路径与边界

- 失联句柄真机进程被杀场景未单独跑 E2E（需要构造登记仍在但进程死亡的注册表状态）；由 `BackgroundPerceptionSourceTests.LostHandle_EmitsMustDeliverRecommendation_AndRecordsDecisionExecutionLedger` 单测覆盖评估/MustDeliver/推荐选项/决策/执行全链路，复用既有 `BackgroundStatusDigestProvider` 的失联对账逻辑。
- 子代理/编译队列的真机运行态仅由 `BackgroundStatusDigestProviderTests.CollectPerceptionAsync_CarriesInspectHintForEachBackgroundSource` 覆盖 `InspectHint` 映射；五类来源汇总本身沿用既有 `BackgroundStatusDigestProvider` 测试。
- 其他感知 provider 开关（`EnvironmentInbox` / `LongTaskPump` / `ToolWatchdog` / `SituationPerception`）的层级合法性与父级级联由静态门禁 + `JccFeatureFlagsTests` 覆盖；各自独立真机二值矩阵仍由对应任务文档记录，本任务不重复代签。

### 6. CI 红修复记录（PR #1144）

- 根因：首版从 `resources/composition/services/query.yaml` 删除 `BackgroundPerceptionSource` 的 DI 声明，触发 `Verify-ServiceClassification.py` 的「服务装配声明只增不减」门禁：`[FAIL] 服务装配声明回退: typed=1088 baseline=1089（少了 1 条）`；连带 `Module order (CLI + GUI)` 因 CLI 段失败而红。
- 修复：恢复 `services/query.yaml` 的 `BackgroundPerceptionSource` 声明；`DiPerceptionProvider` 按 `Kind == PerceptionSourceKind.Background` 过滤，保证后台源仍只由工厂 `background` provider 独占装配；新增单测 `DiSources_FiltersBackgroundSourceOwnedByExplicitProvider`。
- 本地复核原样输出：

```text
[OK] typed=1089 serviceIds=648 baseline=1089 hostOnly=90
[OK] 零件目录一致: nodes=275 services=938 consumers=124 byKind={'Middleware': 84, 'Role': 4, 'Guard': 16, 'Capability': 8, 'CommandGroup': 4, 'Provider': 8} factorySources={'handwritten': 0, 'catalog': 275, 'both': 0}
[OK] 感知目录门禁全部通过
[OK] 开关目录通过：31 开关（多级 10 / 单级存量基线 21）/ 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
[OK] JCC-A 条例门禁通过
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md

[OK] on: 后台源仅由 background provider 独占（di-sources 过滤）
[OK] 后台任务感知（主动查看 + 被动投影）真机验收通过
```

<!-- 🤖 Auto Decision: 感知域开关统一收口到 Perception 根节点并把 SituationPerception 移出存量单级基线；目录 key 强制走 Perception*Ids 常量并加 literals 门禁 / 原因: ADR 0241 第十三条要求父子层级且存量只减不增，唯一标记要求禁止散写字符串 / 替代方案: 维持单级开关并只靠 QueryEngine 入口门控、目录 key 仅靠评审，但外部直接读取开关或新增源时仍可能绕过父关闭与常量校验 / 验证: Verify-FeatureFlagCatalog 多级 10 单级基线 21；Verify-PerceptionCatalog literals 通过且旧代码负向探针命中 8 处；Abs.Core.Tests 1769/1769、Brain.Other.Tests 807/807；真机 run6 三场景 21 项 OK（父关子开级联关闭） -->