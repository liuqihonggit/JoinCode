# TASK340-万物皆后台纳入感知工厂（主动与被动感知）

- 状态：进行中
- 日期：2026-12-22

> 关联：[DSG078](../design/DSG078-感知推荐决策闭环与AB实验设计.md) §9 / [ADR 0217](../implemented/adr/architecture/0217-react-loop-perception-state.md) / [ADR 0198](../implemented/adr/architecture/0198-background-status-digest-and-await-gate-validation.md) / [ADR 0241](../implemented/adr/architecture/0241-jcca-project-style-regulation.md)
>
> 执行约定：每完成一项就在本文件与 TaskList 打勾；真机验收未通过不得勾「已验收」。

## 任务清单（逐项打勾）

- [x] P1 先落文档：TASK340 + DSG078 §9（主动/被动语义、provider/规则/选项/开关、验收表）
- [x] P2 工厂目录与强类型 key：新增 `background` provider、`background.tasks_active`/`background.task_lost` 规则、`background_inspect/background_wait/background_continue/background_restart` 选项；同步 `PerceptionCatalogIds`、`providers/rules/options.yaml`
- [x] P3 开关：新增 `BackgroundPerception`（默认启用）同步 `JccFeatureFlag`、`JccFeatureFlags`、`flags.yaml`
- [x] P4 工厂装配：`BackgroundPerceptionProvider` 纳入 `PerceptionRuntimeFactory.Builders`；保留 `services/query.yaml` 的 `BackgroundPerceptionSource` 声明以满足服务装配声明只增不减门禁，`di-sources` 按 `Kind.Background` 过滤，避免重复装配
- [x] P5 主动/被动感知落地：`BackgroundPerceptionSource` 产出运行中句柄（带 `InspectHint` 主动查看入口）、条件评估、`background.tasks_active` 推荐卡；失联事件升级 `background.task_lost` 推荐卡；评估/投递/决策/执行全走 DSG078 台账
- [x] P6 后台投影透出查看入口：`RunningHandle.InspectHint`/`PerceptionHandle.InspectHint` 由 `BackgroundStatusDigestProvider` 五类来源填充（shell/工具任务/编译/子代理；进程无稳定入口留空）
- [x] P7 测试：`BackgroundPerceptionSource` 单测（运行句柄+主动推荐+失联必达+评估+推荐关闭降级+去重稳定 ID）；目录门禁 `Verify-PerceptionCatalog.py` 通过
- [x] P8 真机验收：真实 jcc + 本地 SSE mock 验证 provider 日志 `providers=[...,background,...]`、被动失联/运行中句柄注入、主动查看入口（工具/选项）、台账记录与开关关闭；保留原始输出
- [x] P9 全仓编译 + 单测 + 文档门禁 + 真机证据回填，提交并 PR

## 设计要点

- 唯一入口仍是 `IPerceptionRuntimeFactory`：`background` provider 显式登记在 `resources/config/perception/providers.yaml`；DI 集合里的后台源由 `di-sources` 按 `Kind.Background` 过滤，不再借 `di-sources` 隐身装配。
- **主动感知（AI 主动拉取）**：AI 按需调用既有后台工具（`shell_background_list`/`shell_background_output`、`tool_task_list`/`tool_task_output`、`build_queue_status`/`build_output`、`agent_list`/`agent_status`）；感知句柄携带 `InspectHint`，运行中推荐卡提供 `background_inspect` 选项。
- **被动感知（宿主主动推送）**：每轮由工厂 provider 自动采集五类后台运行句柄并注入（已有 `<background-status>` 摘要时按既有去重规则抑制句柄重复渲染）；失联事件保持 `MustDeliver`；推荐卡等待 `PERCEPTION_DECISION` 回填。
- **条件可记录**：`background.tasks_active` 与 `background.task_lost` 每次状态变化写 `evaluation`（Met/NotMet、Eligible、SuppressedReason），后续投递/决策/执行沿用 DSG078 台账。
- **不重复注入**：终态结果通知仍走既有 `<task-notification>`/通知队列；感知工厂只负责“此刻在跑什么、查看入口、失联必达与决策”。

## 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `background` provider 登记 YAML + 工厂 Builders + 开关 | `PerceptionRuntimeFactory`、`PerceptionCatalog`、`QueryEngine` | 是 | 是：真机日志 `providers=[environment,situation,long-task-pump,tool-task-watchdog,background,di-sources]` / `background wired digest=True`；开关关闭 provider 列表不含 background |
| 主动查看入口（`InspectHint` + 推荐选项）与被动投影/失联必达 | `BackgroundStatusDigestProvider`、`BackgroundPerceptionSource`、`PerceptionSession` | 是 | 是：真机 `<perception>` 注入 `[观察] 后台任务运行中`、`[后台] web_to_markdown…（查看：tool_task_list / tool_task_output）` 与 `background_inspect/wait/continue` 选项；失联必达/重启用例见单测 |
| 条件评估/推荐/决策/执行台账 | `PerceptionSession`、`PerceptionLedger` | 是 | 是：真机台账记录 `background.tasks_active` evaluation not-met→met、delivered、decision chosen `background_inspect`、execution succeeded `calls=1;failures=0;tools=tool_task_list` |
| 真机验收与门禁 | `Verify-PerceptionCatalog.py`、`Verify-BackgroundPerceptionFlow.py`、单测 | 是 | 是：见下方原样输出 |

## 验收记录（原样输出）

### 1. 目录与门禁

```text
[OK] yaml-schema: providers=6, options=8, rules=9, experiments=1
[OK] constants: provider/rule/option/experiment/variant 常量与 YAML 双向一致
[OK] embedded: Brain.Query.csproj 内嵌 4 个感知 YAML 且 LogicalName 一致
[OK] factory: 6 个 provider 均在 PerceptionRuntimeFactory 中有构建器映射
[OK] 感知目录门禁全部通过
[OK] 开关目录通过：31 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
[OK] JCC-A 条例门禁通过
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md
```

### 2. 全仓编译与单测

```text
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 01:49.37
已通过! - 失败: 0，通过: 100，已跳过: 0，总计: 100，持续时间: 526 ms - JoinCode.Brain.Other.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 23，已跳过: 0，总计: 23，持续时间: 365 ms - JoinCode.Composition.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 1239，已跳过: 0，总计: 1239，持续时间: 379 ms - JoinCode.Abs.Core.Tests.dll (net10.0)
```

### 3. 后台感知真机验收（`python non_deliverables_tools/scripts/Verify-BackgroundPerceptionFlow.py --workdir .xxx/e2e/background-flow-run4`）

```text
[INFO] on: exit=0 requests=3 ledger_entries=13
[OK] on: 感知工厂日志含 background provider
[OK] on: 工厂显式装配 background 且 digest=True
[OK] on: 模型收到 background.tasks_active 推荐卡与选项
[OK] on: 推荐卡带主动查看入口
[OK] on: 用户可见输出不含 PERCEPTION_DECISION 协议行
[OK] on: 台账记录 background.tasks_active 评估 met
[OK] on: 台账记录推荐投递/选择 background_inspect/执行 succeeded
[INFO] off: exit=0 requests=2 ledger_entries=7
[OK] off: 工厂 provider 列表不含 background
[OK] off: 不注入 background.tasks_active 推荐卡
[OK] off: 不写 background 规则台账
[OK] 后台任务感知（主动查看 + 被动投影）真机验收通过
```

真机请求中模型实际收到的感知片段（原样摘录）：

```text
<perception>
[观察] 后台任务运行中｜后台有 1 项在跑：web_to_markdown（tooltask-90d43007cb52）。可主动查看、等候或继续当前工作；主动查看入口：tool_task_list / tool_task_output。 <!-- jcc-alarm:background-active:42137922e3c0892c -->
  推荐ID: rec-bg-active-42137922e3c0892c；规则: background.tasks_active@1
  可选项: background_inspect=主动查看后台任务状态与输出（只读）；background_wait=等候后台任务完成（只读）；background_continue=不等待，继续当前工作（只读）
  也可选择 ignore=忽略或 decline=拒绝
  如采纳，请在回复末尾单独一行: PERCEPTION_DECISION: rec=rec-bg-active-42137922e3c0892c; choice=<选项ID|ignore|decline>; note=<可选>
- [后台] web_to_markdown：tooltask-90d43007cb52（0s，查看：tool_task_list / tool_task_output）
</perception>
```

真机日志与台账关键行（原样摘录）：

```text
[PERCEPTION] background wired digest=True
[PERCEPTION] session sources=8 providers=[environment,situation,long-task-pump,tool-task-watchdog,background,di-sources] backgroundAlreadyInjected=False
[Tool] tool_task_list({})
[PERCEPTION-DECISION] rec=rec-bg-active-42137922e3c0892c kind=chosen option=background_inspect rule=background.tasks_active
[OK] tool_task_list
```

### 4. 既有感知推荐决策链路回归

```text
python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py --workdir .xxx/e2e/perception-flow-background-regression
...
[OK] ab: 真实 jcc 多次会话同时覆盖 A/B 两个变体
[OK] host: 同会话保持同一实验变体
[OK] 感知推荐/决策/执行/实验真机验收通过
```

### 5. 未验证路径与边界

- 失联句柄真机进程被杀场景未单独跑 E2E（需要构造登记仍在但进程死亡的注册表状态）；由 `BackgroundPerceptionSourceTests.LostHandle_EmitsMustDeliverRecommendation_AndRecordsDecisionExecutionLedger` 单测覆盖评估/MustDeliver/推荐选项/决策/执行全链路，复用既有 `BackgroundStatusDigestProvider` 的失联对账逻辑。
- 子代理/编译队列的真机运行态仅由 `BackgroundStatusDigestProviderTests.CollectPerceptionAsync_CarriesInspectHintForEachBackgroundSource` 覆盖 `InspectHint` 映射；五类来源汇总本身沿用既有 `BackgroundStatusDigestProvider` 测试。

### 6. CI 红修复记录（PR #1144）

- 根因：首版从 `resources/composition/services/query.yaml` 删除 `BackgroundPerceptionSource` 的 DI 声明，触发 `Verify-ServiceClassification.py` 的「服务装配声明只增不减」门禁：`[FAIL] 服务装配声明回退: typed=1088 baseline=1089（少了 1 条）`；连带 `Module order (CLI + GUI)` 因 CLI 段失败而红。
- 修复：恢复 `services/query.yaml` 的 `BackgroundPerceptionSource` 声明；`DiPerceptionProvider` 按 `Kind == PerceptionSourceKind.Background` 过滤，保证后台源仍只由工厂 `background` provider 独占装配；新增单测 `DiSources_FiltersBackgroundSourceOwnedByExplicitProvider`。
- 本地复核原样输出：

```text
[OK] typed=1089 serviceIds=648 baseline=1089 hostOnly=90
[OK] 零件目录一致: nodes=275 services=938 consumers=124 byKind={'Middleware': 84, 'Role': 4, 'Guard': 16, 'Capability': 8, 'CommandGroup': 4, 'Provider': 8} factorySources={'handwritten': 0, 'catalog': 275, 'both': 0}
[OK] 感知目录门禁全部通过
[OK] 开关目录通过：31 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
[OK] JCC-A 条例门禁通过
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md

[OK] on: 后台源仅由 background provider 独占（di-sources 过滤）
[OK] 后台任务感知（主动查看 + 被动投影）真机验收通过
```