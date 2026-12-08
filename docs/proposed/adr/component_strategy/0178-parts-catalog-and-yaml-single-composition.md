# ADR 0178: 零件目录与 YAML 单一装配真相

- 状态: **proposed**（本文只定架构与边界；施工由 [TASK164](../../task/TASK164-零件化总纲-零件目录与YAML单一装配.md) 及其 P0–P5 子文档承接）
- 日期: 2026-12-03
- 决策者: 用户（口径：把所有代码当零件，把零件的组合放进 yml，按纵深防御验收）
- 上游: [TASK100](../../task/TASK100-节点化缺口普查与统一消费协议-四问深度版.md)（六类契约落地）、[ADR 0157](../../../implemented/adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md)（工具 YAML 化）、[ADR 0176](../../../implemented/adr/state_machine_serialization/0176-guard-config-yaml-migration.md)（规则表 YAML 化）
- 关联: [ADR 0080](../../../implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（真机验收）、[ADR 0177](../../../implemented/adr/architecture/0177-sleep-resume-active-runtime.md)（活跃时钟，时间回拨验收复用）
- 影响面: `modules/generators/`、`modules/abstractions/abstractions_primitives_attributes/`、`modules/composition/`、`resources/profiles/`、`resources/composition/`、`resources/tools/`、`modules/apps/`、`non_deliverables_tools/scripts/`

## 0. 问题：装配有三份真相

当前「一个实现单元如何进入系统」被记录在三个互不校验的地方：

| 真相 | 载体 | 实测规模 | 问题 |
|---|---|---|---|
| A. DI 真装配 | `[Register(typeof(I), lifetime)]` + 源生成器 | 约 965 处 | 容器里有什么，只有编译后才可观测；YAML 管不到 |
| B. 节点工厂 | `DataDrivenPipelineComposition.NodeFactories.cs` 的 `yield return F("consumer:node", ...)` | 185 处（2026-12-03 实测） | ID 与 `resources/profiles/*.yaml` 双写，改名要改两处 |
| C. 域内节点声明 | `[NodeFactory(consumer,nodeId)]` + `NodeFactoryCatalogGenerator` | 58 处 | 已能自动聚合，但只有约 24% 的节点迁到了这里 |

由此产生三个结构性缺陷：

1. **新增/删除零件仍要改 C#**：删一个节点，YAML 删一条不够，还要删 `F()` 一行；漏删只会在运行期被门禁或 `--dump-nodes` 发现。
2. **YAML 不是装配真相**：`resources/profiles/*.yaml` 是「可选装配清单」，`[Register]` 才是「默认全装」；两套语义无法用一份数据表达「关掉某服务」。
3. **无法表达参数化/泛型工厂**：`CreateCrashSnapshot<T>`、`CreateRateLimit<T>` 这类按消费点变化的实例，只能留在手写 lambda 里，导致「去双写」无法一刀切。

## 1. 决策

### D1 零件全量登记，按契约组合

定义「零件」= 任何可被实现、可被引用的代码单元。**全量登记，不等于全量可组合**：

| PartKind | 来源（自动扫描） | 是否参与 YAML 组合 |
|---|---|---|
| Middleware / Guard / Provider / Role / Capability / CommandGroup | `[NodeFactory]` | 是 |
| Service | `[Register]` | 是（可禁用/覆盖生命周期） |
| Tool / ToolGroup / CliCommand | `[McpTool]`、`resources/tools/*`、`command-dispatch` 节点 | 是 |
| Leaf（渲染原语、纯库、DTO） | 编译期类型登记（可选扫描） | 否，只登记不装配 |

「全量」指：任何进入上述来源的实现都必须出现在生成的 `PartCatalog` 中，并由门禁保证「声明 ↔ 目录 ↔ 实现」三方一致。渲染/UI/终端原语仍按 TASK100 §9 作为叶子，不引入 `NodeBase`。

### D2 YAML 是唯一组合声明

- 一份根清单 `resources/composition/root.yaml` 声明 schema 版本、profile 列表、零件停放台账、各分片入口。
- `resources/profiles/<profile>.yaml` 只保留拓扑与 `includes`；具体 consumer 的节点清单按域拆到 `resources/profiles/<profile>/<domain>.yaml`。
- 分片是**并行施工的硬前提**：每个工作流独占自己的分片文件，避免同时改 `base.yaml` 造成冲突。
- 分片解析在 `NodeProfileLoader` 层完成（内嵌资源与 `JCC_PROFILE_DIR` 外部覆盖同语义），缺文件/循环 include/重复 `consumer:node` 一律 fail-closed。

### D3 装配 fail-closed + 停放台账

- YAML 引用的零件不在目录中、kind/contract 不匹配、互斥契约冲突 → 启动失败并指出 `consumer:node` 与期望类型。
- 目录中未声明的零件必须登记到 `resources/composition/parked.yaml`（原因 + ADR + 负责人 + 到期条件），门禁禁止「未声明且未停放」。
- 停放台账数量只减不增；新增必须带 ADR 编号。

### D4 去双写：`[NodeFactory]` 支持参数化工厂

扩展 `NodeFactoryAttribute`：

```csharp
[NodeFactory("chat-pipeline", "stream-rate-limit-mw", Factory = typeof(StreamRateLimitNodeFactory))]
```

- 无 `Factory` 时生成器按「从 DI 解析实现类型」生成工厂（现有 58 处语义不变）。
- 有 `Factory` 时生成器直接调用静态工厂 `Create(IServiceProvider)`，覆盖泛型/带参数实例。
- 生成目录仍是 AOT 友好的静态代码，不引入反射。

### D5 DI 服务清单：默认全开，YAML 可排除/覆盖

- 新生成器把 `[Register]` 汇总为服务零件目录。
- `resources/composition/services/*.yaml` 只需声明**例外**：`disable`、`lifetime` 覆盖、`order`/`group`。
- 默认 `unlisted: enabled`，保证 965 处存量零改动即可迁移；随后按域收紧。
- 容器装配仍走生成的直接调用；YAML 只提供 `IServicePartPolicy` 数据（AOT 安全）。

### D6 工具与命令表面沿用既有结论

- 工具继续按 [ADR 0157](../../../implemented/adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md)：`resources/tools/base.yaml` + `cli_groups.yaml` + 每组 `node.yaml`；`[McpTool]` 仍是描述来源，不强行改写。
- CLI 子命令继续走 `cli-commands` 契约节点；补齐「帮助文本 / dump / 分发」同源门禁。
- 已删除的 `tool-dispatch` 死声明不再恢复；若未来需要，按 capability 契约新开消费点。

### D7 纵深防御验收是交付的一部分

任何一条装配改造必须通过统一验收协议（见 TASK164 §5）：真机 exe 启动、超时看门狗、退出码断言、开关早退攻击、生命周期攻击、时间回拨、mock 异常流、故障注入、资源/UI 错误、埋点取证、GIF 录制。单元测试只能作为补充，不能替代真机验收。

## 2. 备选方案与否决理由

| 方案 | 否决理由 |
|---|---|
| 保持双写，仅靠门禁兜底 | 门禁只能「发现漂移」，不能消除「改一处漏一处」；新增零件仍是两处编辑 |
| 反射扫描程序集构建目录 | NativeAOT 第一约束；且 `--dump-nodes` 不应为拿清单而建容器 |
| 运行期读 YAML 反射实例化 | AOT 下不可行；也失去编译期类型安全 |
| 把 965 处 `[Register]` 全部改写成 YAML 字面量 | 迁移成本巨大、易错；默认全开 + 例外声明的策略等价且可渐进 |
| 引入 `NodeBase` 类层次 | 与 TASK097 G3 裁决冲突；数据驱动优于继承 |

## 3. 后果

正向：

- 新增零件：在实现类上加一个特性 + 在所属域分片加一条声明；不再改装配层。
- 删除零件：删声明 + 删实现（或反向），门禁双向校验，不存在「幽灵声明/孤儿工厂」。
- 关闭零件：外部 profile `excludes` 即可，无需重编译（判据④全局成立）。
- 并行施工：分片与独占目录让多个 AI 互不改同一文件。

负向/风险：

- 生成器复杂度上升（参数化工厂、跨程序集目录合并），必须用 `--dump-parts` 与门禁锁住。
- 服务零件「默认全开」意味着漏写 `disable` 时行为与今天一致；这是有意的兼容策略，但也要求门禁报告「未分类服务数」并逐步下降。
- 启动期多一次 YAML 解析与校验（毫秒级）；large profile 需要缓存解析结果。
- 三份真相收敛期间会短暂共存，必须按 P0→P1–P5 顺序合并，禁止跨波次混改。

## 4. 迁移与回滚

- 波次：P0 基座（目录 + 分片 + 门禁，零行为变更）→ P1 工厂去双写、P2 服务清单、P3 工具/命令表面、P4 能力/插件（可并行）→ P5 验收基座（可最早开工）。
- 回滚：P0 保留 `BuildLocalNodeFactories()` 的兼容分支；P2 的默认全开策略使回滚只需删除 `services/*.yaml`；所有被替代文件按 AGENTS.md 归档到 `.xxx/`，不删除。

## 5. 明确不做

- 不把渲染/UI/终端原语、纯算法库改造成可组合节点（叶子只登记）。
- 不引入反射式 DI 或运行期程序集扫描。
- 不重写 `[McpTool]` 描述源（ADR 0157 的推迟结论继续有效）。
- 不在本 ADR 内改动任何业务行为；P0 必须先证明 `--dump-nodes` 计数与真机中间件顺序零变化。
