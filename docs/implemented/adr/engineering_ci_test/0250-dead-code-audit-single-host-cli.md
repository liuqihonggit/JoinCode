# 0250. 死代码审计唯一宿主：jcc-audit 外部 CLI 与编译内提示分层

> 根因：死代码检测长期散落在三处且语义口径不一致——编译期 `DeadCodeRule` 按名字集合判活、单编译视野且多处整类免检；`code_index` 的 `GraphAnalytics` 只做语法级「无调用方」误报多；NativeAOT trim 保守保留不产出报告。没有明确宿主与边界，新增检测规则会继续落进分析器（受单 `Compilation`、RS 约束、不能读装配配置），全仓根可达性与数据导向性能优化无处安放。
> 触发条件：仓库内新增、修改或迁移任何死代码/可达性检测能力；涉及 `DiagnosticAnalyzer` 与全仓静态分析工具的分工时适用。一次性取证脚本不适用。
> 有效期：2027-12-24（到期复审；条件变化即重估）

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人
- 关联：[ADR 0205](0205-analyzer-feature-switches-and-ratchet.md)（分析器开关与严格度棘轮）、[ADR 0194](0194-test-only-key-points-policy.md)（只守关键点）、[ADR 0080](0080-manual-exe-testing-guide.md) / [ADR 0185](0185-defense-in-depth-acceptance-method.md)（真机/纵深验收）、[ADR 0234](0234-empirical-performance-contract.md)（性能实证）、[ADR 0008](../architecture/0008-archive-to-xxx-not-delete.md) / [ADR 0192](../architecture/0192-archive-directory-name-is-a-single-constant.md)（归档不删除）、[ADR 0157](../cli_jcc/0157-tool-exposure-data-driven-node-cli.md)（CLI 自描述）、[ADR 0180](../component_strategy/0180-service-manifest-yaml-single-truth.md)（YAML 装配单一真相）、[ADR 0209](0209-exemption-free-analyzer-policy.md)（豁免归零）

## 1. 决策

### D1 唯一宿主

全仓死代码/可达性检测统一由 `non_deliverables_tools/jcc_audit_ast_cli`（`jcc-audit.exe`）的 `deadcode` 子命令承载。不得另起独立 exe，也不得把它塞进 `modules/tools/cli_nodes` 的轻量分组 exe（依赖墙为 Abstractions.Primitives.Tools/Shared 且要求 AOT 兼容）。

### D2 分析器只做编译内提示

`aot_safety_generator` 的 JCC7001/7002/7003 只承担单 `Compilation` 内的快速提示（修正后为符号级可达性）。跨项目可达性、根清单、RTA 与三态报告只在 `jcc-audit deadcode` 实现。两边共享的根/判定辅助只放 `aot_safety_shared`（netstandard2.0 + analyzer-safe，禁 IO），不得两处各写一套根语义。

### D3 根清单是配置不是豁免

死代码的根（入口、`JccApiVisibility=public` 契约、`services/*.yaml`/节点/特性/反射标记装配、仅测试可达）声明在 `roots.yaml`。不得用逐点 `#pragma`/`SuppressMessage`/白名单（ADR 0209）。接口/虚分派按实例化点（RTA）解析，不把接口全部实现视为根。

### D4 非 AOT 重型工具

`jcc-audit` 使用 net10.0 JIT 框架依赖（`IsAotCompatible=false`、`PublishAot=false`），可按数据导向使用 `Span`、并行与 SIMD（`--simd auto|off` 可退回标量，输出须逐字节一致）。不得为追求 AOT 而换掉 Roslyn 语义层。

### D5 只读与清理

工具只读、不删除代码。判定死的候选清理走 ADR 0008/0192 归档（`.xxx/`）。全仓 `deadcode audit` 不进同步门禁（超 30 秒上限），同步门禁只跑单项目/变更 scope 快路径。

## 2. 替代方案（不采纳）

- 扩展现有 `DiagnosticAnalyzer` 做全仓分析：单 `Compilation` 视野 + RS 规则（禁 IO、netstandard2.0）+ IDE 性能约束，做不了全仓可达性与根装配。
- 新建独立 exe：重复工程与入口，且与「集中到 jcc-audit」的决定冲突。
- 把 `jcc-audit` 做 NativeAOT：Roslyn/MSBuild 不兼容。
- 用 NativeAOT trim 代替死代码检测：trim 是保守保留算法，不产出死代码清单。