# TASK164 — 零件化总纲：零件目录与 YAML 单一装配
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 上游 ADR：[0178](../adr/component_strategy/0178-parts-catalog-and-yaml-single-composition.md)
> 本文是并行施工的**唯一总纲**：定义目标架构、工作流边界、文件所有权、合并顺序、统一验收协议与迁移台账。
> 子任务文档：P0 [TASK165](TASK165-P0-零件目录基座与Profile分片.md) · P1 [TASK166](TASK166-P1-节点工厂去双写.md) · P2 [TASK167](TASK167-P2-DI服务零件清单YAML化.md) · P3 [TASK168](TASK168-P3-工具与命令表面统一.md) · P4 [TASK169](TASK169-P4-能力与插件清单YAML化.md) · P5 [TASK170](TASK170-P5-纵深防御验收基座与GIF录制.md)

## 1. 目标与非目标

### 目标

1. **一处实现，一处声明**：每个可装配单元在代码里只出现一次（实现 + `[Register]`/`[NodeFactory]`），在 YAML 里只出现一次（组合声明）。
2. **改组合不改代码**：增删/排序/开关/覆盖生命周期只改 YAML；外部 `JCC_PROFILE_DIR` 覆盖后无需重编译。
3. **全量可观测**：`jcc --dump-nodes --json`（P0 起扩展为 `--dump-parts`）能看到每个零件的 kind、来源、声明位置、parked 原因。
4. **错误早暴露**：声明↔目录↔实现三方不一致时启动失败或 CI 失败，禁止静默少一块功能。
5. **可并行施工**：文件所有权互不重叠；分片文件按域拆分；合并顺序明确。

### 非目标

- 不引入 `NodeBase`/反射 DI；AOT 是第一约束。
- 不重写 635 工具契约与 `[McpTool]` 描述源（ADR 0157 结论继续有效）。
- 不把渲染/UI/终端原语变成可组合节点；它们只登记为 `Leaf`。
- 本总纲不直接改业务行为；行为变更必须由对应子任务单独证明。

## 2. 术语与统一模型

| 术语 | 定义 |
|---|---|
| 零件（Part） | 任何可被实现、被引用的代码单元。有稳定 `partId`。 |
| 组合（Composition） | YAML 中对零件的选择、排序、开关、配置、生命周期覆盖。 |
| 消费点（Consumer） | 一组零件的组合位置，带 `contract` 决定组合语义。 |
| 契约（Contract） | `middleware`（顺序叠加）、`guard`（顺序+短路）、`provider`（互斥）、`role`（互斥）、`capability`（存在即提供）、`command-group`（分类聚合）、`service`（容器注册）。 |
| 停放（Parked） | 已登记但明确不参与组合的零件，必须有原因 + ADR + 到期条件。 |
| 分片（Fragment） | profile 按域拆出的 YAML 文件，单工作流独占。 |

冻结接口（P0 交付，其他工作流按此编码，不得自行改签名）：

```csharp
namespace JoinCode.Abstractions.Parts;

public enum PartKind {
    Middleware, Guard, Provider, Role, Capability, CommandGroup,
    Tool, ToolGroup, CliCommand, Service, Leaf
}

public sealed record PartDescriptor(
    string Id,                    // 稳定 kebab-case，如 "chat-pipeline:stream-rate-limit-mw" / "service/IUserStore"
    PartKind Kind,
    string? Contract,             // middleware/guard/provider/...；Service/Leaf 为 null
    Type ImplementationType,
    ServiceLifetime Lifetime,
    string SourceAssembly,
    string SourceFile,
    string? Consumer,             // 节点类零件才有
    string? NodeId);

public interface IPartCatalog {
    IReadOnlyList<PartDescriptor> Parts { get; }
    bool TryGet(string id, out PartDescriptor descriptor);
}
```

## 3. 现状基线（2026-12-03 实测，施工前后必须对账）

| 指标 | 数值 | 取证命令 |
|---|---|---|
| 唯一节点 / 消费点 | **258 / 120** | `jcc --dump-nodes --json` |
| 契约分布 | middleware=84, guard=12, provider=8, capability=8, role=4, command-group=4 | 同上 |
| 手写节点工厂 | **0**（已清零） | `jcc --dump-nodes --json` → `parts.factorySources.handwritten` |
| 域内 `[NodeFactory]` | **258**（catalog 覆盖 258/258） | 同上 `parts.factorySources.catalog` 与 `parts.nodeCount` |
| `[Register]` 服务 | 约 **965** 处（dump `serviceCount=830`） | `grep -c '\[Register(' -r modules`；`jcc --dump-nodes --json` → `parts.serviceCount` |
| 节点一致性门禁 | 通过：258 节点 / 120 消费点 | `python non_deliverables_tools/scripts/Verify-NodeConsistency.py` |
| profile 文件 | base/ci/headless/sdk 共 4 个 | `resources/profiles/` |

已知事实来源：

- 节点工厂双写：[DataDrivenPipelineComposition.NodeFactories.cs](file:///d:/project/w1/modules/composition/pipelines/registration/DataDrivenPipelineComposition.NodeFactories.cs)
- 域内目录生成器：[NodeFactoryCatalogGenerator.cs](file:///d:/project/w1/modules/generators/mcp_tool_dispatch_generator/NodeFactoryCatalogGenerator.cs)
- DI 自动注册生成器：[ServiceRegistrationGenerator.cs](file:///d:/project/w1/modules/generators/mcp_tool_dispatch_generator/ServiceRegistrationGenerator.cs)
- `[Register]` 定义：[RegisterAttribute.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_attributes/src/RegisterAttribute.cs)
- `[NodeFactory]` 定义：[NodeFactoryAttribute.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_attributes/src/NodeFactoryAttribute.cs)
- Profile 加载：[NodeProfileLoader.cs](file:///d:/project/w1/modules/composition/composition/node_registry/profile/NodeProfileLoader.cs)
- dump 实现：[Program.cs](file:///d:/project/w1/modules/apps/cli/core/commands/core/Program.cs#L275-L412)
- 功能开关门面：[JccFeatureFlags.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs)
- 运行环境变量：[JccEnvVar.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs)

## 4. 目标资源布局

```
resources/
  composition/
    root.yaml                 # schema + profiles + parked + 分片入口（P0 新建）
    parked.yaml               # 停放台账（P0 新建）
    services/                 # 服务零件例外清单（P2 新建）
      core.yaml
      telemetry.yaml
  profiles/
    base.yaml                 # 只留 name + includes（P0 改造）
    base/                     # 分片，每域一个文件（P0 新建，后续各流独占）
      chat.yaml
      preprocess.yaml
      query.yaml
      guard.yaml
      llm.yaml
      tools.yaml
      commands.yaml
      prompt.yaml
    ci.yaml / headless.yaml / sdk.yaml
  tools/                      # 已存在，P3 收口
    base.yaml
    cli_groups.yaml
    policies/*.yaml
```

分片合并语义（P0 定义并 fail-closed）：

- 同一 `consumer` 出现在多个分片 → 合并节点列表；同一 `consumer:node` 重复 → 启动失败。
- `includes` 支持文件相对路径与内嵌资源逻辑名；缺文件、循环、空分片 → 启动失败并列出行号。
- 外部 `JCC_PROFILE_DIR` 按文件名整体覆盖同名分片，新增文件即为新增分片（与现有语义一致）。

## 5. 统一验收协议（纵深防御，所有工作流强制）

> 任何子任务交付前必须执行本协议中适用的全部项，并在任务文档回填**真实命令 + 原始输出 + 未覆盖路径**。
> 单元测试只作为补充，不得替代真机验收。

### 5.1 启动与生命周期

| # | 攻击/场景 | 判据 |
|---|---|---|
| A1 | 正常启动 `jcc.exe -p "hi"` | 有硬超时（默认 60s）；超时按失败处理，杀进程树 |
| A2 | 退出码断言 | 正常=0；配置错误=2；超时=124（脚本约定）；禁止「卡住但退出码 0」 |
| A3 | 连续启动/退出 50 次 | 无孤儿进程、无文件锁残留、每次退出码一致 |
| A4 | 启动即中断（Ctrl+C / SIGTERM / 关闭 stdin） | 10s 内退出，退出码符合约定，无未处理异常栈 |
| A5 | 极小终端 / 非 tty / 重定向 stdin | TUI 明确拒绝或降级，不崩溃、不死锁 |

### 5.2 开关早退攻击

| # | 场景 | 判据 |
|---|---|---|
| B1 | 外部 profile `excludes` 掉首节点 | 启动成功；该节点打点零命中；后续链路正常 |
| B2 | 关掉末节点 | 启动成功；产物/落盘行为按设计缺失，不报「成功假象」 |
| B3 | 用 `enabled-when` 关闭能力 | 能力对应工具/命令不出现；`[CAPS]` 打点如实显示 |
| B4 | 引用不存在的节点 | **启动失败**，错误含 `consumer:node` 与期望类型；不得静默跳过 |
| B5 | 同一互斥消费点声明两个 provider/role | 启动失败，错误指出冲突键 |

### 5.3 时间回拨

| # | 场景 | 判据 |
|---|---|---|
| C1 | 墙钟回拨 1 小时（测试时钟偏移） | `WallRollbacks` 递增；活跃时长不倒退；不触发超时/不重复计费 |
| C2 | 墙钟前跳 3 小时 | 判定为挂起缺口；`Suspended` 递增；后台任务不被误杀（ADR 0177） |
| C3 | 单调钟与墙钟同时跳变 | 命中双判据之一即可；无异常、无死循环 |

### 5.4 Mock 数据流与故障注入

| # | 场景 | 判据 |
|---|---|---|
| D1 | MockServer 正常响应 | 端到端出话，请求计数=1 |
| D2 | 500 / 畸形 JSON / 超时 / 断连 | 错误文案可读，退出码符合约定，无崩溃 |
| D3 | `JCC_FAULT_AT=part:<id>` 注入异常 | 在该零件解析/调用处抛出带 `[FAULT]` 的明确错误；不产生半装配状态 |
| D4 | 资源错误：只读目录、锁定文件、端口占用、profile 目录缺失 | fail-closed，错误信息含可操作处置 |

### 5.5 埋点与取证

- 统一使用 `Diag.WriteLine("[TAG] ...")`，受 `JCC_DEBUGLOG=1` 控制；标签清单：`[PART-CATALOG]`、`[COMPOSE]`、`[PROFILE-FRAGMENT]`、`[PARKED]`、`[FAULT]`、`[CLOCK]`。
- 无法用正常行为触达的边界，使用唯一助记符打印（一个边界一个助记符），并在任务文档登记「助记符 → 触发条件 → 期望输出」。
- 日志统一写 `.xxx/logs/acceptance/<日期>/`，禁止散落仓库根。

### 5.6 GIF 录制

- 启动即开始录制（不能等界面稳定后再录），覆盖：启动 → 关键交互 → 退出。
- 方案：优先 `Record-RunGif.ps1`（P5 交付，PowerShell + System.Drawing 录控制台窗口帧）；若本机已有 `asciinema+agg` 可用，可作为等价款。
- 产物放 `.xxx/records/<任务号>-<场景>.gif`，在任务文档登记路径与录制命令。
- 无法录制时必须在文档写明原因与替代证据（完整日志 + 时间戳），禁止留空。

## 6. 并行工作流与文件所有权

> **硬规则**：一个工作流只能修改自己「独占」的路径；「共享」路径只能由 P0 或指定的唯一负责人修改。
> 违反所有权导致的冲突由违规方负责回退。

| 工作流 | 目标 | 独占路径（只能它改） | 依赖 |
|---|---|---|---|
| **P0** 基座 | 零件目录 + 冻结接口 + 分片 + 门禁 | `modules/abstractions/abstractions_primitives_attributes/`（新增 Part 模型）、`modules/generators/part_catalog_generator/`（新项目）、`modules/composition/composition/node_registry/profile/`、`modules/composition/composition/Composition.csproj`、`resources/composition/root.yaml`、`resources/composition/parked.yaml`、`resources/profiles/base.yaml` + `resources/profiles/base/`、`non_deliverables_tools/scripts/Verify-Part*.py`、`Verify-ProfileFragments.py` | 无（最先合并） |
| **P1** 工厂去双写 | 185 处 `F()` → `[NodeFactory]` | `modules/composition/pipelines/registration/`、各域实现类上的 `[NodeFactory]` 标注（按域分批） | P0 |
| **P2** 服务清单 | `[Register]` 目录 + `services/*.yaml` | `modules/generators/mcp_tool_dispatch_generator/ServiceRegistration*.cs`（与 P1 共项目时需先约定文件）、`modules/composition/composition/dependency_injection/`、`resources/composition/services/` | P0 |
| **P3** 工具/命令表面 | 工具组与命令面同源收口 | `resources/tools/`、`modules/tools/`、`modules/apps/cli/core/commands/` | P0 |
| **P4** 能力/插件 | 8 插件与 22 字段上下文化 | `modules/apps/engine/app/modules/McpInitModule.cs`、`modules/apps/engine/session/EngineServiceContext.cs`、`resources/composition/capabilities/`、`resources/composition/plugins.yaml` | P0 |
| **P5** 验收基座 | 脚本 + GIF + 故障注入 + 时钟 | `non_deliverables_tools/scripts/acceptance/`、`test/mock/` 下新增 harness | 无（可最先开工） |

> 迁移台账（§9）由总负责人在本文维护；各工作流只回填自己任务文档的「验收结果」，不直接改本文台账，避免并行冲突。

共享文件（**谁都不许私改**，需要变更时在文档里向 P0 负责人提变更单）：

- `modules/composition/pipelines/registration/DataDrivenPipelineComposition.cs` 及 `*.Registration.cs`（P1 独占；P2 不得碰）
- `modules/apps/cli/core/commands/core/Program.cs`（dump 扩展由 P0 做；P3 只读）
- `resources/profiles/base.yaml`（P0 拆完分片后，任何流只改自己的分片）
- `GlobalUsings.cs`、`*.csproj`（除 P0 新增项目、P5 新增 harness）

## 7. 合并顺序与工作树纪律

1. **P5 可立即开工**（不改生产装配，只加脚本；合并风险最低）。
2. **P0 必须第一个合并**。P0 合并后打 tag/记录 commit，作为其他流的分支起点。
3. P1/P2/P3/P4 从 P0 之后的主干各开工作树并行：`git worktree add ../w1-pX -b part/pX <P0-commit>`。
4. 任一工作流**禁止** `git pull` / `git pull --rebase` / `git commit` 到共享分支；只在自己的分支提交，PR 由总负责人统一发起与合并。
5. 合并顺序建议：P0 → P1 → P2 → P3 → P4；P5 可随时合入。冲突时以「所有权矩阵」判责，不互相 rebase 对方文件。
6. 每个工作流合并前必须：本域编译通过 + 相关门禁绿 + 真机验收记录齐全。

## 8. 门禁清单（P0 交付，后续工作流按需扩展）

| 门禁 | 检查 | 命令 |
|---|---|---|
| `Verify-PartCatalog.py` | 声明 ↔ 目录 ↔ 工厂三方一致；无重复 `partId` | `python non_deliverables_tools/scripts/Verify-PartCatalog.py` |
| `Verify-ProfileFragments.py` | 分片存在、无循环 include、无重复 `consumer:node`、根清单完整 | `python non_deliverables_tools/scripts/Verify-ProfileFragments.py` |
| `Verify-ParkedParts.py` | 未声明零件必须 parked；parked 必须带原因+ADR；数量不增长 | `python non_deliverables_tools/scripts/Verify-ParkedParts.py` |
| 既有 `Verify-NodeConsistency.py` | 258/120 基线不回退 | 原命令 |
| 既有 `Verify-NodeFactoryCoverage.py` | 实例型节点工厂来源可解释 | 原命令 |
| 既有 `Verify-FailFastConsumers.py` | 实例消费点 fail-fast 不回退 | 原命令 |

所有脚本必须 30 秒内结束；超时视为脚本缺陷，禁止加大超时掩盖。

## 9. 迁移台账（总账，逐项回填）

| 项 | 目标值 | 当前 | 负责人流 | 证据 |
|---|---|---|---|---|
| 手写 `F()` 工厂 | 0 | **0** | P1 已交付 | `jcc --dump-nodes --json` → `parts.factorySources = {handwritten:0, catalog:258, both:0}` |
| `[NodeFactory]` 覆盖节点 | 258/258 | **258** | P1 已交付 | 同上 `catalog=258`、`nodeCount=258` |
| `[Register]` 服务被目录覆盖 | 100% | 830/830（`default: enabled` 全开，YAML 只写例外） | P2 已交付 | `jcc --dump-nodes --json` → `parts.serviceCount=830` |
| 服务例外清单已分类 | 100% | **569 / 569 个 ID（覆盖 830 / 830 个实现）**（只登记 id，不带行为改动；ADR 0179 多实现共享接口开关） | P2d 完成（含长尾扫尾） | `services/*.yaml` 四十一份清单；`Verify-PartCatalog.py` / `Verify-ServiceClassification.py`（基线 569）绿；`[COMPOSE] services loaded=569 files=41 disabled=0` |
| `tool-dispatch` 死声明 | 0 | 0（已删） | P3 复核 | |
| 硬编码插件清单 | 0 | 0（`plugins.yaml` + `CapabilityPluginCatalog`） | P4 已交付 | TASK169 §8；`Verify-Capabilities.py` `[OK]`；`Test-CapabilityComposition.ps1` 10/10 PASS |
| 验收脚本覆盖 A1–D4 | 100% | **43 PASS / 0 FAIL / 0 SKIP**（D2c 由 #840 转 PASS；C0–C4、D1–D4、A1–A5、P4、GIF 全 PASS） | P5 + A/B 流 | `.xxx/logs/acceptance/20261204-012132/summary.md` |
| GIF 录制 | 每次交付 1 条 | 2 条（P5、P4） | P5 已交付 | `.xxx/records/20261203-220529-run.gif` |

## 10. 给外部 AI 的开工模板（每个工作流复制一段）

```text
你在仓库 d:\project\w1 执行 <P0/P1/P2/P3/P4/P5>。
先读：AGENTS.md、docs/proposed/adr/0178-parts-catalog-and-yaml-single-composition.md、
      docs/proposed/task/TASK164-零件化总纲-零件目录与YAML单一装配.md、<本流任务文档>。
工作方式：
1) git worktree add ../w1-<流>-<日期> -b part/<流>-<日期> <起点 commit>；禁止 git pull/rebase 他人分支。
2) 只改本流「独占路径」；共享文件一律不改，需要变更先写变更单交给总负责人。
3) 小步施工：每完成一个可编译单元就 Debug 编译 + 相关门禁；不要憋大改。
4) 验收按 TASK164 §5：真机 exe、超时/退出码、开关早退、生命周期、时间回拨、mock 异常流、
   故障注入、资源/UI 错误、埋点、GIF。单元测试只作补充。
5) 结束时在任务文档回填：真实命令、原始输出摘要、覆盖路径、未覆盖路径及原因、GIF/日志路径。
禁止：删除文件（移到 .xxx/ 归档）、跳过验收、伪造「通过」、修改他人所有权文件。
```

## 11. 每个子任务的完成定义（DoD）

1. 代码：本域 Debug 编译 0 错误；改动跨域时跑 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`。
2. 门禁：§8 中与本流相关的全绿；新增门禁必须包含负向实验（故意破坏 → 红 → 恢复 → 绿）。
3. 真机：按 §5 执行适用项，记录命令与原始输出；至少 1 条 GIF 或等价证据。
4. 文档：回填本流任务文档的「验收结果」表；未覆盖路径必须写明原因。
5. Git：仅自己的分支提交；commit 消息按 AGENTS.md 格式；禁止包含分支名/PR 号。
6. 归档：被替代文件按 AGENTS.md 移到 `.xxx/{原名}.{时间戳}.del`，禁止删除。
