# TASK339-感知推荐决策闭环与AB实验落地

- 状态：completed
- 日期：2026-12-22

> 关联：[DSG078](../design/DSG078-感知推荐决策闭环与AB实验设计.md) / [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) / [ADR 0199](../adr/architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)
>
> 执行约定：每完成一项就在本文件与 TaskList 打勾；真机验收未通过不得勾「已验收」。

## 任务清单（逐项打勾）

### P0 — 合规修复 + 台账 + 首个结构化推荐

- [x] P0-0 先落文档：TASK339（上游已占用 TASK338/DSG077，本任务顺延为 TASK339/DSG078），四列验收表就位
- [x] P0-1 JCC-A 合规修复：`SituationIntentProtocolFilter` 改显式迁移表状态机并登记 `state_machines.yaml`（18 个状态机登记通过）；协议过滤受 `Perception && SituationPerception` 与 `Perception && PerceptionRecommendations` 门控；`BrainParts.ResolvePreprocessChainAsync` 计数改 LINQ 链；`PerceptionSession` 参数读取口径统一为每次读取
- [x] P0-2 契约与台账：扩展 `PerceptionEvent` 可选推荐信息、选项/推荐/决策/执行记录模型与 `IPerceptionLedger`；新增 append-only JSONL 台账（按查询独立文件）与 `PerceptionRecommendations`/`PerceptionLedger`/`PerceptionExperiments` 开关；单测通过
- [x] P0-3 首个结构化推荐：`git_worktree_overlap` 冲突卡升级为带选项推荐；`PERCEPTION_DECISION:` 解析、非法选项拒绝、工具调用回填执行、收尾记 `NoDecision`/`Ignored`；记评估/投递/决策/执行台账
- [x] P0-4 真机脚本与单测：`Verify-PerceptionDecisionFlow.py` 覆盖合法选择/忽略/非法选项/未决策/开关关闭/同会话换 host；补关键单测
- [x] P0-5 门禁与记录：JCC-A、开关目录、环境变量、编号门禁通过；原始输出已记录

### P1 — 唯一入口工厂 + YAML 感知目录

- [x] P1-1 `IPerceptionRuntimeFactory` / `IPerceptionRuntime`：`QueryEngine.CreatePerceptionSessionAsync` 改为单入口，不再手写 `new` 与分段 `sourceList.Add`
- [x] P1-2 YAML 感知目录：`resources/config/perception/providers.yaml`、`rules.yaml`、`options.yaml`、`experiments.yaml` + 强类型标记 + `Verify-PerceptionCatalog.py`
- [x] P1-3 条件评估接入：环境/情境/OS/项目/Git/意图/切换等条件评估写 `evaluation` 台账；引用规则与选项目录
- [x] P1-4 归层评估记录：对 `Infrastructure.csproj` 归 L0 的张力给出书面结论（见下「P1-4 归层结论」），本任务不顺手大迁
- [x] P1-5 真机验收：单入口链路、provider 开关组合、台账完整性原始输出

### P2 — A/B 实验与报表

- [x] P2-1 `experiments.yaml` + 确定性会话分流 + assignment/exposure/outcome 台账事件 + `PerceptionExperiments` 开关
- [x] P2-2 `jcc perception report --experiment <id>` 聚合报表（JSON/文本）
- [x] P2-3 选冲突卡选项顺序（`conflict_option_order`）做真实 A/B 真机证据，记录样本、变量、指标、原始输出
- [x] P2-4 收尾：全仓编译、关键单测、真机脚本、门禁、DSG078 状态与四列验收表回填；rebase 主干冲突修复后经 w1 提 PR

### CI 修复与防复发（PR #1141）

- [x] CI-1 复现并修复 `Abs.Tests.FeatureFlags.FeatureFlagCatalogParametersTests.Default_AllSections_LoadWithoutThrow`：根因是测试硬编码 `Flags=27`/`Thresholds=6`，新增 3 个感知开关后目录实际 30 项
- [x] CI-2 改属性测试：删除固定总数，改为逐条目结构/类型/默认值可解析属性（`[Theory]+[MemberData]`）、flags 与 `JccFeatureFlag` 枚举动态一一对应、三段 env 全局唯一；登记 `CFG-FLAG-001~003`
- [x] CI-3 静态门禁：`Verify-FeatureFlagCatalog.py` 新增「引用 FeatureFlagCatalog 的测试不得硬编码 Flags/Thresholds/Parameters 总数」检查，随 `ci-unit-tests.yml` 既有步骤执行
- [x] CI-4 本地验证与证据：失败日志、修复后 `Abs.Core.Tests` 全量、门禁正反例与不变量门禁均留档（见下）
- [ ] CI-5 推送 `w1` 并守候 PR #1141 CI 全绿

## 实现要点

- 契约：`PerceptionRecommendationModels.cs` 定义 `PerceptionOptionRisk`、`PerceptionOption`、`PerceptionRecommendation`、`PerceptionDecisionKind`、`PerceptionLedgerEventType`、`PerceptionLedgerEntry`、`IPerceptionLedger`；`PerceptionModels.cs` 增加 `PerceptionConditionStatus`/`PerceptionEvaluation`；`PerceptionCatalogIds.cs` 统一 provider/rule/option/experiment/variant 常量，业务代码不再散写字符串。
- 台账：`PerceptionLedger.cs` 按查询写 `{JccDirectory}/perception/ledger/<sanitized-session>/<sanitized-query>.jsonl`；写入失败只记诊断不阻断；`ReadAll` 供报表与验证据读取。
- 决策协议：`PerceptionDecisionParser.cs` 只接受独立成行的 `PERCEPTION_DECISION: rec=...; choice=<optionId|ignore|decline>; note=...`（兼容中文冒号/分号）；协议行在用户可见输出前由 `SituationIntentProtocolFilter` 剥离。
- 会话闭环：`PerceptionSession` 实现 `IPerceptionRuntime`，依次记 `evaluation`（评估）→ `delivered`（投递）→ `exposure`（实验曝光）→ `decision`（选择/忽略/拒绝/未决策/非法）→ `execution`（succeeded/failed/not-observed/not-executed）；`FlushForEnd()+CollectAsync()` 收尾缺失决策并补 `no-decision` 与 `not-executed`。
- 唯一入口：`PerceptionRuntimeFactory.cs` 读取 `PerceptionCatalog`（内嵌 `providers/options/rules/experiments.yaml`），按 `order` + `featureFlag` 过滤并 LINQ 并行构建 provider，展平 source 后构造会话；`QueryEngine.CreatePerceptionSessionAsync` 只调用 `s_perceptionRuntimeFactory`。`EnvironmentPerceptionProvider`/`SituationPerceptionProvider`/`WatchdogPerceptionProvider` 搬运原 QueryEngine 装配逻辑。
- 结构化推荐：`EnvironmentPerceptionSource` 在 `git_worktree_overlap` 命中时用目录生成 `rec-conflict-<hash>` 推荐与选项；`SituationPerceptionSource` 输出 `situation.intent/os/project/git/environment_switched` 条件评估；源评估与自动评估按 `(ruleId, subjectKey)` 去重。
- A/B 实验：`PerceptionExperimentAssigner.cs` 用 `sha256(experimentId:version:sessionId:salt) % totalWeight` 做会话级稳定分流；`experiments.yaml` 以 `optionOrder` 改变选项顺序（不改安全保护）；`PerceptionSession.ApplyExperiments` 打实验标记并写 `assignment`、投递时写 `exposure`，后续决策/执行沿用同一 `experimentId/variant`。
- 报表：`PerceptionExperimentReport.cs` + CLI `jcc perception report --experiment <id> [--ledger-dir <dir>] [--format text|json]` 聚合按会话去重的各变体会话数、分组/曝光/抑制、决策、执行与选项选择计数。
- 门禁：新增 `Verify-PerceptionCatalog.py` 校验四份 YAML schema、强类型常量双向一致、`Brain.Query.csproj` 内嵌资源 LogicalName、`JccFeatureFlag` 枚举引用与工厂 provider 构建器映射；修正了 `providers.yaml` 初稿误写 `EnvironmentInboxEnabled` 等非枚举名导致 provider 被静默关闭的问题。
- 开关：`PerceptionRecommendations`（默认 false，试点关闭）、`PerceptionLedger`（默认 true）、`PerceptionExperiments`（默认 false）；`flags.yaml`、`JccFeatureFlag`、`JccFeatureFlags` 三处同步。

## P1-4 归层结论

- 现状：`modules/abstractions/infrastructure/Infrastructure.csproj` 按 `resources/jcca/layers.yaml` 的 `domain_in: [abstractions]` 规则命中 **L0 契约层**；新落地的 `Situation*` 状态机/环境探针位于该项目的 `diagnostics/environment` 与探针相关目录中，按职责语义更接近 L1/L3。
- 结论：**这是语义张力，不是依赖方向违规**。实际依赖仍是 `Brain.Query(L2) → Infrastructure(L0)` 与 `Abstractions(L0) → L0`，洋葱门禁 0 违规；本任务不为此做大搬迁，也不新增 `overrides`（避免把既有项目归属改写为特例）。
- 后续迁移计划（独立任务）：把纯契约留在 L0；把 `SituationMachines`/`EnvironmentBootstrapProbe`/环境投递规则迁到新的 L1 认知核心项目（建议 `modules/cognition/brain_perception_core`，命名空间独立），由 L0 接口反转；迁移验收以「`Verify-JccaRegulation.py --check-onion-dependencies` 0 违规 + 全仓编译 + 现有情境/环境测试全绿」为准。当前任务只在文档固化边界，不在本次提交顺手迁目录。

## 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 推荐/决策/执行契约 + append-only JSONL 台账 + 决策协议解析 | `PerceptionSession`、`QueryEngine`、`SituationIntentProtocolFilter`、`EnvironmentPerceptionSource` | 是 | 是：`Brain.Other.Tests` 801/801 通过；真机 `Verify-PerceptionDecisionFlow.py` 全场景通过（chosen/ignored/invalid/silent/off） |
| 唯一入口 `PerceptionRuntimeFactory` + 四份 YAML 感知目录 + 强类型 key 常量 | `QueryEngine.CreatePerceptionSessionAsync`、`PerceptionCatalog`、各 provider | 是 | 是：`Verify-PerceptionCatalog.py` 通过；真机日志 `providers=[environment,situation,long-task-pump,tool-task-watchdog,di-sources]` |
| 条件评估写台账（规则/选项目录引用） | `EnvironmentPerceptionSource`、`SituationPerceptionSource`、`PerceptionSession.RecordEvaluations` | 是 | 是：真机台账 `evaluation` 记录 `environment_round_zero`、`git_worktree_overlap`、`situation.*`；门禁通过 |
| `Infrastructure.csproj` 归层结论 | TASK 文档 P1-4 结论与后续迁移计划 | 是 | 是：`Verify-JccaRegulation.py` 通过（状态机登记 18 个、洋葱违规 0、生产零显式锁） |
| A/B 会话级分流 + assignment/exposure 事件 + `PerceptionExperiments` 开关 | `PerceptionSession.ApplyExperiments`、`MarkRecommendationDelivered`、各决策/执行台账字段 | 是 | 是：真机 `ab-*` 场景同时命中 A/B 变体，台账含 assignment/exposure/chosen/execution；同会话 host 切换保持同一变体 |
| `jcc perception report --experiment <id>`（JSON/文本） | CLI `PerceptionCommand` / `PerceptionCliCommandNode` / `profiles/base/commands.yaml` | 是 | 是：真机 `jcc perception report` 输出 A/B 两变体报表；`--format json` 指标可机读 |
| 感知目录/门禁/真机脚本文档同步 | `Verify-PerceptionCatalog.py`、`Verify-PerceptionDecisionFlow.py`、`docs/reference/*` | 是 | 是：12 项架构/目录/编号门禁通过；`Sync-OrgReferenceDocs.py --check` 通过 |
| CI 修复与防复发：开关目录属性测试 + 静态门禁 + 不变量登记 | `FeatureFlagCatalogParametersTests`、`Verify-FeatureFlagCatalog.py`、`resources/invariants.yaml` | 是 | 是：本地 `Abs.Core.Tests` 1763/1763 通过；门禁旧代码命中 2 处、新代码 0 处；`Verify-Invariants.py --strict` 11/11；详见「CI 修复记录」 |

## 验收记录（原样输出）

### 关键单测（Brain.Other.Tests 全量）

```text
已通过! - 失败:     0，通过:   801，已跳过:     0，总计:   801，持续时间: 9 s - JoinCode.Brain.Other.Tests.dll (net10.0)
```

### 全仓编译（跨域契约变更后）

```text
[build] 模式=Full 项目=239 配置=Debug
[build] 临时解决方案: D:\project\w1\.xxx\build\full.slnx
[build] 通过：239 个项目，用时 01:47.64
```

### 真机验收脚本（`Verify-PerceptionDecisionFlow.py`，隔离 AppData + 本地 SSE mock + 真实 jcc.exe）

命令：

```text
python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py --workdir D:\project\w1\.xxx\e2e\perception-flow-run4 --ab-sessions 12
```

原始输出（末段）：

```text
[OK] chosen: 模型请求含结构化推荐卡与完整选项
[OK] chosen: 用户可见输出不含 PERCEPTION_DECISION 协议行
[OK] chosen: 台账记录合法的 chosen 决策
[OK] chosen: 台账观察到工具执行 succeeded
[OK] chosen: 台账记录评估与投递
[INFO] ignored: exit=0 requests=2 ledger_entries=10
[OK] ignored: 台账记录 ignored 且不执行
[INFO] invalid: exit=0 requests=2 ledger_entries=11
[OK] invalid: 非法选项记为 invalid/invalid-option
[OK] invalid: 不产生 chosen 决策
[INFO] silent: exit=0 requests=1 ledger_entries=10
[OK] silent: 收尾记录 no-decision
[OK] silent: 未决策对应 not-executed/no-decision
[INFO] off: exit=0 requests=1 ledger_entries=7
[OK] off: 推荐开关关闭不注入推荐卡
[OK] off: 不产生决策/投递推荐台账
[OK] ab: 真实 jcc 多次会话同时覆盖 A/B 两个变体
[OK] ab: jcc perception report 成功输出 A/B 报表
[OK] ab: jcc perception report --format json 输出实验指标
[OK] host: 恢复同一会话命中 env=Switched
[OK] host: 跨查询沿用同一会话台账目录
[OK] host: 同会话保持同一实验变体
[OK] 感知推荐/决策/执行/实验真机验收通过
```

A/B 报表原始输出（`.xxx/e2e/perception-flow-run4/perception-report.txt`）：

```text
实验 conflict_option_order：会话 2，台账 20
变体 A：会话 1，分组 1，曝光 1，抑制 0；决策(选择=1, 忽略=0, 拒绝=0, 未决策=0, 非法=0)；执行(成功=1, 失败=0, 未观察=0, 未执行=0)
变体 B：会话 1，分组 1，曝光 1，抑制 0；决策(选择=1, 忽略=0, 拒绝=0, 未决策=0, 非法=0)；执行(成功=1, 失败=0, 未观察=0, 未执行=0)
```

### 门禁输出

```text
[OK] JCC-A 条文登记: 10 章 / 41 条，条文与登记双向一致，执法者全部存在
[OK] JCC-A 层模型: 171 个生产项目全部归层（L0=50 / L1=4 / L2=106 / L3=4 / L4=7），无散落 .cs
[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）
[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 27 个文件 63 处
[OK] JCC-A 状态机登记: 18 个关键流程状态机登记核对通过
JCC-A 条例门禁通过
[OK] 文书登记结构: 4 份文书登记合法，三要素标记与扫描范围齐备
[OK] 文书三要素: 4 份登记文书均含根因/触发条件/有效期，日期一致
[OK] 新文书登记覆盖: scope 内 227 份文书：登记 4，存量基线 223，无新增漏登
文书三要素门禁通过
[OK] 开关目录通过：30 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
[OK] 环境变量词典通过：153 项（用户 109 / 诊断 22 / 内部 16 / 测试 6）
[OK] 数值常量分类台账通过：332 项在册
[OK] ADR 编号门禁通过：237 个 ADR，历史重号 12 组（冻结基线 12 组）
[OK] 任务编号门禁通过：332 份任务文档，TASK152+ 编号唯一且标题一致
[OK] 感知目录门禁全部通过
[OK] 零件目录一致: nodes=275 services=938 consumers=124
[OK] 节点一致性通过: 275 节点 / 124 消费点
[OK] 每个声明节点都有工厂来源，且手写清单为空（全部来自 YAML 绑定 + catalog）
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md
```

### 复跑（Full 编译后）

```text
python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py --workdir D:\project\w1\.xxx\e2e\perception-flow-rebased --ab-sessions 12
[OK] ab: 真实 jcc 多次会话同时覆盖 A/B 两个变体
[OK] ab: jcc perception report 成功输出 A/B 报表
[OK] ab: jcc perception report --format json 输出实验指标
[OK] host: 恢复同一会话命中 env=Switched
[OK] host: 跨查询沿用同一会话台账目录
[OK] host: 同会话保持同一实验变体
[OK] 感知推荐/决策/执行/实验真机验收通过
```

### CI 修复记录（PR #1141 `Unit - abstractions-core`）

失败根因（原样日志片段）：

```text
  Failed Abs.Tests.FeatureFlags.FeatureFlagCatalogParametersTests.Default_AllSections_LoadWithoutThrow [189 ms]
  Error Message:
        DefaultValue = "false",
        Description = "感知 A/B 实验分流与曝光（关闭时不做随机化、不改推荐策略，DSG078 P2）",
        Env = "JCC_PERCEPTION_EXPERIMENTS",
        ...
   at Abs.Tests.FeatureFlags.FeatureFlagCatalogParametersTests.Default_AllSections_LoadWithoutThrow() in ...\FeatureFlagCatalogParametersTests.cs:line 16
失败!  - 失败:     1，通过:     7，已跳过:     0，总计:     8
```

原断言 `data.Flags.Should().HaveCount(27)` 未同步新增的 `PerceptionRecommendations` / `PerceptionLedger` / `PerceptionExperiments`（实际 30 个）。修复：

- 测试删除固定总数，`Default_AllSections_LoadWithoutThrow` 只验三段加载非空；新增 `[Theory]+[MemberData]` 逐条目属性测试（key/索引一致、env 格式、类型合法、default 可按类型解析）、`Default_Flags_MatchJccFeatureFlagEnumExactly`、`Default_EnvNames_AreGloballyUnique`；
- 静态门禁新增 `verify_no_hardcoded_catalog_counts()`，扫描引用 `FeatureFlagCatalog` 的测试文件，禁止 `.Flags/.Thresholds/.Parameters` 的 `HaveCount/Be(数字)` 精确总数断言；
- 按 ADR 0235 D6 在 `resources/invariants.yaml` 登记 `CFG-FLAG-001~003`。

门禁正反例（旧版本测试 vs 修复后）：

```text
old_hits= ['.Flags.Should().HaveCount(27)', '.Thresholds.Should().HaveCount(6)']
new_hits= []
```

修复后测试与门禁原样输出：

```text
已通过! - 失败:     0，通过:  1763，已跳过:     0，总计:  1763，持续时间: 553 ms - JoinCode.Abs.Core.Tests.dll (net10.0)
[OK] 开关目录通过：30 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
TOTAL_INVARIANTS 11
ACTIVE 11
PROBLEMS 0
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md
```

### 未验证路径与说明

- 真实大模型未在本地验收（使用 OpenAI 兼容本地 SSE mock 驱动真实 `jcc.exe` 依赖与解析/渲染链路）；真实模型行为分布留待 A/B 线上数据。
- `Verify-PerceptionDecisionFlow.py` 为本地真机证据脚本，未接入 `ci-architecture.yml`（需要真实 exe + git fixture + 本地 mock，耗时与稳定性不适合高频 CI）；`Verify-PerceptionCatalog.py` 已接入并可单独执行。
- 归层迁移按 P1-4 结论拆为独立后续任务，本次提交不迁移目录。