# TASK337 JCC-A 条例制定与落地

> 🔗 决策：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（《JCC-A 条例》九章三十六条）

- 状态：completed
- 日期：2026-12-22
- 编号：并行分支先占用 ADR 0240 与 TASK336，本条统一后移一号为 ADR 0241 / TASK337（引用已全部同步）

## 1. 目标

用户要求：把项目风格写成一部中国法律文书体例的《JCC-A 条例》——分层设计与洋葱模型、文件摆放分层、YAML 提取可配置项为 key 与开关、装配用 LINQ 链式编程、状态机描述整个流程、纵深防御层次化、Actor 邮箱模型代替锁（废锁设计）、真机验收不以单元测试挡箭牌、对话直白——并落实到项目与项目代码中。

## 2. 交付物与接线

```
docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md  # 条例正文（九章三十六条 + 执法对照表）
docs/implemented/task/TASK337-JCC-A条例制定与落地.md                     # 本台账
resources/jcca/regulation.yaml        # 条文 ↔ 执法者登记（唯一真相，供门禁对账）
resources/jcca/layers.yaml            # 五层定义 + 归层规则 + 范围（唯一真相）
resources/jcca/state_machines.yaml    # 17 个关键流程状态机登记
non_deliverables_tools/jcca/onion-baseline.txt  # 洋葱依赖存量基线（建账 20 条 → 清存量后 0 条，只减不增）
non_deliverables_tools/scripts/Verify-JccaRegulation.py  # 条例执法门禁（5 项检查）
.github/workflows/ci-architecture.yml # gate job 新增 Verify JCC-A regulation 步骤（timeout 30）
AGENTS.md §0                          # 开工先读 JCC-A 条例（上位法）
docs/README.md                        # 目录地图与场景索引加入 0241
docs/reference/gates.md               # 由 Sync-OrgReferenceDocs.py 重新生成（41 → 42 个门禁）
modules/abstractions/async_lock/mailbox/PriorityMailbox.cs  # SemaphoreSlim 唤醒改有界 Channel 唤醒令牌
non_deliverables_tools/lock_gate/lock-primitive-baseline.txt # 收紧：28 文件 64 处 → 27 文件 63 处
```

## 3. 七项原则 → 落地机制

| 条例要点 | 条文 | 落地机制 | 现状 |
|----------|------|----------|------|
| 分层设计、洋葱模型、文件摆放分层 | 第八~十条 | `layers.yaml` 归层 + `Verify-JccaRegulation.py --check-layer-model / --check-onion-dependencies` + 洋葱基线 | 171 个生产项目全部归层（L0=50/L1=4/L2=106/L3=4/L4=7）；存量洋葱违规已清 20 条（20 → 0），洋葱基线清零 |
| YAML 可配置项 key 与开关 | 第十二、十三条 | `resources/config/feature_flags/*.yaml`（27 开关 / 6 阈值 / 1172 参数）、`Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py` | 既有门禁保留，条例引用为执法者 |
| 组装用 LINQ 链式 | 第十四、十五条 | ADR 0180 YAML 唯一装配；代码评审（人工） | `Verify-PartCatalog` 等既有门禁守护装配事实 |
| 状态机描述流程 | 第十六~十八条 | `resources/jcca/state_machines.yaml` 登记 + `--check-state-machines` 核对类型/文件/机制标记 | 17 个关键流程登记核对通过（12 个 `[FsmStateMachine]` + 5 个 `StateMachine<TState>`） |
| 纵深防御层次化 | 第十九~二十一条 | ADR 0185 逐层验收、ADR 0196 fail-closed；安全/验收评审 | 既有机制 |
| Actor 邮箱代替锁、废锁 | 第二十二~二十四条 | JCC4008 分析器 + `Verify-NoLockPrimitives.py` 基线 + `--check-locks` 生产零锁 | 生产代码 `modules/**` 非测试项目 0 处锁；测试/Mock 存量 27 文件 63 处 |
| 真机验收、不以单测挡箭牌 | 第二十五~二十八条 | ADR 0080 / 0185 / 0194；验收评审；本台账留存命令与原始输出 | 重建 jcc.exe 真机启动 `--dump-nodes --json` exit=0 |
| 直白对话、中国法律文书体例 | 第二十九~三十一条 | 条例自身按章-条-项撰写；评审与台账纪律 | 条例正文即法条体例 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 条例正文 ADR 0241（9 章 36 条） | AGENTS.md §0、docs/README.md 场景索引 | ✅ | ✅ `Verify-JccaRegulation.py --check-registry`：9 章 / 36 条双向一致，执法者全部存在 |
| `Verify-JccaRegulation.py` 五项检查 + CI 接入 | `ci-architecture.yml` gate job；本地命令行 | ✅ | ✅ 全量 `[OK]`；`docs/reference/gates.md` 重新生成并 `--check` 通过 |
| 层模型 / 洋葱基线 | `resources/jcca/layers.yaml`、`onion-baseline.txt` | ✅ | ✅ 171 项目全部归层；基线 0 条（初版 20 → 清存量后 0）；红→绿证据见 §5.1、§7 |
| 生产零锁 + PriorityMailbox 去信号量 | `modules/abstractions/async_lock/mailbox/PriorityMailbox.cs` | ✅ | ✅ 重建 jcc 0 警告 0 错误；`AsyncLock.Tests` 过滤 PriorityMailbox 22/22 通过；`--check-locks` 通过 |
| 状态机登记 | `resources/jcca/state_machines.yaml` | ✅ | ✅ 17 个关键流程登记核对通过 |
| 锁基线收紧 | `non_deliverables_tools/lock_gate/lock-primitive-baseline.txt` | ✅ | ✅ `Verify-NoLockPrimitives.py`：27 个文件 63 处存量通过 |

## 5. 真机验收记录

### 5.1 门禁红 → 绿（实跑，不是模拟）

制定过程中自然暴露的红灯（均来自真实扫描）：

- 归层规则最初未放行多项目共享链接源码目录，`--check-layer-model` 报 8 项散落 `.cs`（`modules/generators/shared/*`、`modules/tools/cli_nodes/shared/*`）；在 `layers.yaml` 增加 `allow_dir_names: [shared]` 后转绿。
- 首次 `--check-onion-dependencies` 报 20 项新增洋葱违规（`brain_context_core → brain_query`、`hands_core → guard/downloader/scheduling/plugins_infrastructure`、`agents_coordinator_core → agents_*` 等）；写入 `onion-baseline.txt` 后转绿（只减不增，后续清存量见 §7）。
- `--check-locks` 在移除锁基座豁免后报 1 项：`modules/abstractions/async_lock/mailbox/PriorityMailbox.cs (1 处)`；改为 Channel 唤醒后转绿。

最终一次全量输出：

```
$ python non_deliverables_tools/scripts/Verify-JccaRegulation.py
[OK] JCC-A 条文登记: 9 章 / 36 条，条文与登记双向一致，执法者全部存在
[OK] JCC-A 层模型: 171 个生产项目全部归层（L0=50 / L1=4 / L2=106 / L3=4 / L4=7），无散落 .cs
[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）
[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 27 个文件 63 处（见锁基线，只减不增）
[OK] JCC-A 状态机登记: 17 个关键流程状态机登记核对通过
JCC-A 条例门禁通过
```

本机全量耗时 6.83s（< 30s 门禁上限；已对锁扫描做目录剪枝 + 同口径正则预筛，结果与 `Verify-NoLockPrimitives.py` 的 27 文件 63 处完全一致）。

### 5.2 锁门禁与单元测试补充证据

```
$ python non_deliverables_tools/scripts/Verify-NoLockPrimitives.py
JCC4008 锁原语门禁通过: 27 个文件, 63 处存量
```

```
$ dotnet test modules/abstractions/async_lock_tests/AsyncLock.Tests.csproj -c Debug --nologo --filter "FullyQualifiedName~PriorityMailbox"
已通过! - 失败:     0，通过:    22，已跳过:     0，总计:    22，持续时间: 515 ms - JoinCode.AsyncLock.Tests.dll (net10.0)
```

### 5.3 真机 exe（重建后运行）

```
$ dotnet build modules/apps/cli/JoinCode.csproj -c Debug --nologo
已成功生成。
    0 个警告
    0 个错误
已用时间 00:01:30.03

$ artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --dump-nodes --json
exit=0
nodeCount=274 consumerCount=124
```

另实测 `jcc.exe --help` 正常输出帮助（JoinCode - AI 智能体命令行工具，退出正常）。

**路径覆盖**：成功（条例登记、171 项目归层、17 状态机登记、生产零锁、重建 jcc 启动与节点 dump）；失败（初版归层 8 项散落、初版洋葱 20 项违规、PriorityMailbox 1 处锁，均见 §5.1）；边界（`shared` 共享链接目录放行、测试/Mock 存量保留在锁基线、`docs_only` 时 CI 跳过本步骤但 check 名保留）。

## 6. 残余风险与未验证项

- ✅ **洋葱依赖存量已清零（基线 0 条）**：最后 3 条已通过职责归层 + 插件契约/实现归位消除（§7 第 7–9 行）；门禁此后对任何新增洋葱违规直接拦截，禁止重新加回基线。
- ⚠️ **LINQ 链式装配无机器门禁**：依赖形态无法用简单正则稳定判定（既有 `SelectMany` 装配点与手写生成式并存），条例定为代码评审执法；如需机器化，应在 Roslyn 分析器层按「装配方法内禁止可变列表累加」做规则，需单独设计误报与存量基线。
- ⚠️ **真机未覆盖 PriorityMailbox 生产消费点**：全仓 grep 显示 `PriorityMailbox` 目前仅被 `async_lock_tests` 派生消费，生产模块无派生类；真机只验证了重建后的 jcc 启动与节点 dump，未构造真实业务链接触发优先级邮箱。其行为由 22 项 `PriorityMailbox` 用例补充验证。
- ⚠️ **CI 未在远端跑过**：本地已完成全量门禁与构建；`ci-architecture.yml` 新增步骤尚未 push/PR，远端 Ubuntu runner 上的 PyYAML 由前一已有步骤安装（同一 job），待首次 PR 实际验证。
- 条例中「文件摆放」的既有分析器 JCC10001/JCC10002 在部分项目上未全面阻断（本次未改动其严格度），当前门禁只把「项目目录外散落 `.cs`」与「未归层项目」作为硬红线。

## 7. 清存量批次（洋葱依赖 20 → 0）

按「再继续清」要求逐条消存量，靠真实依赖调整而不是新增豁免：

| # | 处置 | 依据 | 消掉 |
|---|------|------|------|
| 1 | `Hands` / `Hands.Shell` / `Hands.Web` 三个 csproj 删除未使用的 `Plugins.Infrastructure` 引用及对应 `global using Core.Plugins;` | 源码对 33 个公开类型 0 引用；删除后 JoinCode 构建 0 错误 | 3 |
| 2 | `Hands.Core` 删除未使用的 `Downloader` 引用及 `global using Infrastructure.Network.Downloader;`（`Guard` 删除后编译报 13 个错，证明可用传递依赖不可省，已恢复） | 源码对 15 个公开类型 0 引用；下载逻辑使用自有 `SubmoduleParallelDownloader` | 1 |
| 3 | `QueryEngineConfig` 整个文件（含 `ContentReplacementConfig` / `RetryConfig` / `CostTrackingConfig` 与 Builder）从 `brain_query` 迁到 `modules/abstractions/brain/configuration/QueryEngineConfig.cs`；`Brain.ContextCore` 删除 `Brain.Query` 引用 | `Brain.ContextCore → Brain.Query` 仅用这 2 个配置类型，配置 DTO 属契约层；`brain_query` 本就引用 `Abstractions.Brain` | 1 |
| 4 | `TransportConfiguration` 从 `transport_impl` 迁到 `modules/abstractions/transport_contracts/bridge/configuration/TransportConfiguration.cs`；`Composition`、`Slash` 用 `Transport.Contracts` 引用替换 `Transport.Impl` 引用 | `Composition` 仅用该 1 个实现类型，`Slash` 对 71 个实现类型 0 引用；`TransportProtocol` 已在 primitives，`ServiceEntity`/`FeatureFlagCatalog` 由 Abstractions 传递可用（补齐 2 条 `global using`） | 2 |
| 5 | `layers.yaml` 增加规则「目录名含 `coordinator` → 应用层」（ADR 第八条（二）同步措辞） | `agents_coordinator_core` 实际是 AgentCoordinator + Lifecycle + Liveness + AgentFactory + AgentServiceImpl 的协调器，依赖 8 个兄弟 `Agents.*` 模块，属编排应用层而非领域核心 | 8 |
| 6 | 进程内 teammate 契约 5 文件（`IInProcessTeammateTaskExecutor` / `InProcessTeammateDefinition` / `TeammateCompletedEventArgs` / `TeammateStateSnapshot` / `AgentTaskResult`）从 `scheduling` 迁到 `modules/abstractions/agents/agent/teammate/`；`Hands.Core` 删除 `Scheduling` 引用 | Agent 契约归 `Abstractions.Agents`；Scheduling 与 Hands 均可经 `Abstractions.Hands → Abstractions.Agents` 取到；JoinCode 构建 0 警告 0 错误 | 1 |
| 7 | `layers.yaml` 增加 `overrides` 机制并显式登记 `Hands.Core.csproj → L2`（ADR 第八条（二）同步措辞） | `Hands.Core` 内容是工具处理器/技能/桌面自动化/场景，属应用层实现；其依赖护栏、插件、调度是编排本分，领域内核在 `abstractions/hands` 契约层；不再是内层引外层 | 1 |
| 8 | `layers.yaml` overrides 登记 `Mcp.csproj → L3`、`Bridge.csproj → L3`（协议适配），并把 `Composition` / `Slash` / `Pipelines` 登记 `L4`（组合根 / 命令界面 / 宿主管线装配）；ADR 第八条（四）（五）同步措辞 | MCP 客户端传输、Bridge 桥接服务都是协议适配实现，属基础设施层，与 `Transport.Impl` 同层；三处组合/界面项目归最外层后可直接引用插件基础设施而不产生新违规 | 2 |
| 9 | `PluginSkillBridge` 实现迁到 `modules/plugins/plugins_infrastructure/skills/`，`IPluginSkillBridge` 契约迁到 `modules/abstractions/hands/skill/`；`Hands.Core` 删除 `Plugins.Infrastructure` 引用；`Composition` / `Slash` / `Pipelines` 显式补 `Plugins.Infrastructure` 引用 | 契约下沉 L0、实现归 L3 基础设施；消费点直接引用；`skills.yaml` 的 `service/IPluginSkillBridge` 注册不变，ServiceClassification 1089 / PartCatalog 938 / 274 节点 / 124 消费者全部通过 | 1 |

合计清掉 20 条（实清依赖 9 条 + 归层澄清 11 条：coordinator 8 + Hands.Core 1 + Mcp 1 + Bridge 1），基线由 20 条清零到 0 条。

验证输出：

```
$ pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 01:48.79

$ python non_deliverables_tools/scripts/Verify-JccaRegulation.py
[OK] JCC-A 条文登记: 9 章 / 36 条，条文与登记双向一致，执法者全部存在
[OK] JCC-A 层模型: 171 个生产项目全部归层（L0=50 / L1=4 / L2=106 / L3=4 / L4=7），无散落 .cs
[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）
[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 27 个文件 63 处（见锁基线，只减不增）
[OK] JCC-A 状态机登记: 17 个关键流程状态机登记核对通过
JCC-A 条例门禁通过

$ python non_deliverables_tools/scripts/Verify-ServiceClassification.py
[OK] typed=1089 serviceIds=648 baseline=1089 hostOnly=90
$ python non_deliverables_tools/scripts/Verify-PartCatalog.py
[OK] 零件目录一致: nodes=274 services=938 consumers=124 ...
$ python non_deliverables_tools/scripts/Verify-ComponentReferences.py
检查通过：模块引用的条件化与 123 个组件包清单一致。

$ artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --dump-nodes --json
exit=0
nodeCount=274 consumerCount=124
```

**红→绿证据**：删 `Hands.Core` 的 `Guard` 引用时构建报 13 个错误（`Core.Configuration`/`Core.Hooks`/`Core.Security.Platform`/`PlatformGuardNode`/`DeletionGateChain` 等），证明该依赖真实必需并已恢复；首次删 `TransportConfiguration` 放置位置触发 JCC10002（`bridge` 目录文件/子目录混放），随即迁入 `bridge/configuration/` 后通过；`Transport.Contracts` 缺 `ServiceEntity` 等全局 using 时编译失败，补齐后通过。


## 8. rebase main 与冲突处理

w1 合入 main（`1a2c2ca23 refactor: 显式流程状态机接入ReAct行为并收口开关 (#1136)`）后 rebase w2，唯一冲突为 `docs/reference/gates.md` 的门禁脚本总数：main 侧因 w1 新增 `Verify-SituationHostSwitch.py` / `Verify-SituationReactFlow.py` 增至 43，w2 侧因新增 `Verify-JccaRegulation.py` 为 42。处置：不手改冲突块，直接运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 按当前源码重新生成（结果 44 个脚本，w1 两行与 JCC-A 行均在），再 `git add` + `git rebase --continue`；三条提交重放后全部检查复跑通过。rebase 后全量构建：`[build] 通过：239 个项目，用时 01:57.60`；真实 `jcc.exe --dump-nodes --json`：`exit=0 nodeCount=274 consumerCount=124`。

备注：`Hands.Core → Plugins.Infrastructure` 首轮尝试直接把桥接类迁走后，因 `Slash` / `Composition` / `Pipelines` 借道 `Hands.Core` 的传递引用使用 `IPluginManager` / `WorkflowPluginHost` 而编译失败，当时已回退；本轮先把三者按组合根/命令界面归 L4，再迁 `PluginSkillBridge` 并显式补引用，构建 0 警告 0 错误、真机 `jcc --dump-nodes --json` exit=0（nodeCount=274 consumerCount=124，`service/IPluginSkillBridge` 仍在）。

## 9. 条文修订（第二十八条、第三十二条）

- **第二十八条【证据构成】**：验证机制有效性、优化效果或修复成效，应当以对比实验作为证据构成——消融实验（撤去待验机制看是否退化）、AB 实验（新旧方案/实验组对照组对照）、AAB 实验（实验组重复两次与对照组对照校验复现）；报告写明分组、变量、指标、样本与真实输出。`resources/jcca/regulation.yaml` 登记为评审条文（验收评审 + ADR 0080）。
- **第三十二条【分任务提交】**：用户一次提出两个以上任务要求时，应当按任务分别提交（单独 commit）；除用户明确要求合并提交外，不得把多个任务的改动放一起。登记为评审条文（提交评审）。
- 原第二十八至三十四条顺延为第二十九至三十六条，条例对照表引用同步更新；两次条文改动按新第三十二条分别提交。
