# TASK362 死代码检测 CLI 化与全仓可达性引擎

- 状态：implemented（已完成）
- 日期：2026-12-24
- 范围：`non_deliverables_tools/jcc_audit_ast_cli/`、`modules/generators/aot_safety_shared/`、`modules/generators/aot_safety_generator/rules/dead_code/`、`modules/perception/code_index/analytics/`（退役评估）、`docs/`
- 依据：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（总条例与开关二值验收）、[ADR 0205](../adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)（分析器开关与严格度棘轮）、[ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)（测试只守关键点）、[ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)、[ADR 0185](../adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md)（真机/纵深验收）、[ADR 0234](../adr/engineering_ci_test/0234-empirical-performance-contract.md)（性能实证）、[ADR 0008](../adr/architecture/0008-archive-to-xxx-not-delete.md)、[ADR 0192](../adr/architecture/0192-archive-directory-name-is-a-single-constant.md)（归档不删除）、[ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md)（独立 CLI 自描述）、[ADR 0209](../adr/engineering_ci_test/0209-exemption-free-analyzer-policy.md)（豁免归零）、[ADR 0180](../adr/component_strategy/0180-service-manifest-yaml-single-truth.md)（YAML 装配单一真相）、[ADR 0042](../adr/state_machine_serialization/0042-json-relaxed-serializer-unification.md)/[ADR 0133](../adr/state_machine_serialization/0133-json-dto-typed-conversion-ban-concat.md)（JSON 序列化）

## 1. 目标与非目标

目标：把死代码检测统一收敛到现有 `jcc-audit.exe` 的 `deadcode` 原生命令（不新起 exe），提供全仓跨项目可达性 + 声明式根清单 + 实例化点分派（RTA）+ 三态报告；内核按 net10.0 数据导向写法，允许用 `Span<T>`、并行、SIMD 做性能优化；同一 CLI 同时服务本仓库脚本/门禁与 jcc 通用 Agent（bash + `-h` 自描述 + 稳定 JSON）。

非目标：

- 不做 NativeAOT：Roslyn + MSBuild 与 NativeAOT 不兼容，`jcc-audit` 保持框架依赖 JIT（`IsAotCompatible=false`、`PublishAot=false`）。
- 不把跨项目可达性塞进 `DiagnosticAnalyzer`：分析器只看单个 `Compilation`，且受 RS 约束；只做编译内快速反馈。
- 不自动删除任何代码：删除一律按 ADR 0008 归档到 `.xxx/`。
- 不把 `code_index` 的语法级 `graph_detect_dead_code` 升格为判据（最多保留为 AI 线索）。
- 不替换现有 `jcc-audit audit`（逐项目分析器外跑）入口，两者语义分开。

## 2. 现状基线（P0 实测后填入）

| 检测位置 | 机制 | 已知缺陷 |
|---|---|---|
| `DeadCodeRule`（JCC7001/7002/7003，`modules/generators/aot_safety_generator/rules/dead_code/DeadCodeRule.cs`） | 单编译内语法扫描 + 方法名集合判活 | 名字级匹配漏报；`HasCustomAttribute` 一刀切；`HasInternalsVisibleTo` / `HasPublicMembers` 整类免检；无传播（死环互调不报）；跨程序集不可见；默认 `Info` 未进 `.editorconfig` 档位 |
| `GraphAnalytics.DetectDeadCodeAsync`（`modules/perception/code_index/analytics/GraphAnalytics.cs`） | 索引调用图“无调用方” | 语法级按名提取；`IsEntryPoint` 只认 `Main/MainAsync/Program/On*`；不识别接口实现/事件/DI，误报多；只适合提示 |
| NativeAOT trim（Release + `TrimMode=full`） | 发布时保守保留/裁剪 | 不是报告器；接口/虚分派/反射可达一律保留；只覆盖发布根 |

P0 需执行并原样记录（输出写 `.xxx/logs/deadcode/`，命令与数字抄入本文档）：

- `artifacts/bin/JccAuditCli/Debug/net10.0/jcc-audit.exe audit build/sln/JoinCode.slnx --fast --filter JCC7001 --analyzer-dir artifacts/bin/AotSafety.Generator/Debug/netstandard2.0 --format json --output .xxx/logs/deadcode/baseline-jcc7001.json`
- 同口径跑 `JCC7002`、`JCC7003`。（自动搜索找不到 `artifacts` 下的分析器目录，须显式 `--analyzer-dir`。）
- 记录：各规则条数、耗时、项目数。

| 基线项 | 数字 | 命令/证据路径 |
|---|---|---|
| JCC7001 条数 | 393（216 项目，111.6s） | `.xxx/logs/deadcode/baseline-jcc7001.json` |
| JCC7002 条数 | 247（216 项目，107.8s） | `.xxx/logs/deadcode/baseline-jcc7002.json` |
| JCC7003 条数 | 1（216 项目，93.7s） | `.xxx/logs/deadcode/baseline-jcc7003.json` |
| 全仓分析耗时 | 111.6s / 107.8s / 93.7s（三次） | 各 baseline `*.stdout.log` 末行 |

## 3. 关键设计决定（先定，后写代码）

| 决定 | 内容 |
|---|---|
| 唯一宿主 | 全部死代码检测集中到 `non_deliverables_tools/jcc_audit_ast_cli`（`jcc-audit.exe`）；不新建 exe、不加 `jcc-tool-*` 轻量依赖墙 |
| 长期规则落 ADR | 已落 [ADR 0250](../adr/engineering_ci_test/0250-dead-code-audit-single-host-cli.md)：全仓死代码审计只由 `jcc-audit` 外部 CLI 承载；分析器只做编译内提示；`jcc-audit` 非 AOT 事实登记 |
| 根清单（唯一来源） | `roots.yaml`：`entry`（Main/宿主/ModuleInitializer）· `contract`（`JccApiVisibility=public` 项目的 public/protected、声明契约）· `assembly`（`resources/composition/services/*.yaml`、`node.yaml`、`[McpTool]`、`[DynamicDependency]`、`JsonContext`）· `test`（仅测试可达单列） |
| 接口/虚分派 | 按实例化点（`new`/工厂/YAML 装配/DI 注册）做 RTA，不采用“接口所有实现都活”（CHA）；无实例化点的实现是候选死代码或漏注册缺陷 |
| 三态输出 | `dead`（确定不可达）/ `test-only`（仅测试可达）/ `uncertain`（契约或动态存疑）；每项附 reason + 保护根或到根的路径；`protected` 不入报告 |
| 输出契约 | JSON `schemaVersion: 1` + `timingsMs`；stdout 只打摘要；完整报告写 `--output`；退出码默认 0、`--fail-on` 命中 2、用法错 64、内部错 1；只读不删文件 |
| 性能内核 | net10.0；`int` 节点 + CSR 邻接 + bitset frontier（`Span<ulong>`）；`Span<T>`/`ArrayPool`/`Parallel`（图只读、局部累积、确定性归并，零显式锁）；`--simd auto|off` 可退回标量；输出确定性（docId 排序分配 ID、固定输出顺序） |
| 门禁边界 | 全仓 `deadcode audit` 不进同步门禁（超 30 秒上限）；同步门禁只跑单项目/受影响 scope 快路径 |
| 与共享层边界 | 两边都要用的根/判定小函数放 `modules/generators/aot_safety_shared`（netstandard2.0 + analyzer-safe，禁 IO）；新引擎只放 `jcc-audit` 侧，不被分析器项目引用 |

## 4. 分批计划（先 → 后，前批过退出判据才进下一批）

### P0 文档与基线（不改行为）

- [x] 新增 1 篇 ADR（ADR 0250），门禁通过。
- [x] 跑 §2 三条基线命令，数字与耗时抄入 §2（393 / 247 / 1，216 项目）。
- [x] 建最小夹具仓库 `.xxx/deadcode-accept/fixtures/`（`FixtureApp` + `FixtureTests` + `roots.yaml`，覆盖 10 类，`dotnet build` 0 警告 0 错误）。
- 退出判据：ADR 落盘且相关门禁 exit 0；基线数字有原样证据；夹具可编译。

### P1 CLI 骨架与契约（jcc-audit 内）

- [x] `Program.cs` 注册 `deadcode` 子命令（`audit` / `analyze` / `explain` 占位，参数先定）；`jcc-audit deadcode -h` 自描述。
- [x] 参数：`--path <slnx|csproj|dir>`、`--roots <yaml>`、`--scope <dir>`、`--format json|text`、`--output <file>`、`--fail-on none|dead|new`、`--simd auto|off`、`--jobs <n>`、`--baseline <file>`。
- [x] 报告 DTO + `JsonSerializerContext` 源生成（不手拼 JSON）；退出码常量；分阶段计时 `timingsMs`（load/parse/graph/reachability/report）。
- 退出判据：真机 `jcc-audit.exe deadcode -h` 与缺参用法提示（exit 64）；工程 0 警告；未实现路径明确返回“未实现”而不是假报告。

### P2 单编译符号级扫描（`deadcode analyze`）

- [x] 单项目：Roslyn 语义 + 编译内可达性 fixpoint；根 = public/接口实现/override/特性/入口；彻底去掉“按名字集合判活”。
- [x] 夹具测试：死方法报、活方法不报、死环互调报、接口实现不误报、方法组引用不误报、泛型调用不误报。
- 退出判据：夹具真跑符合预期；同一输入两次运行 JSON 字节一致。

### P3 全仓跨项目图 + 根清单 + RTA + 三态（`deadcode audit`）

- [x] 跨项目符号归一（`SymbolKey`/docId）+ 边类型（调用、构造、属性、方法组、类型引用、特性、泛型、接口/虚分派）；项目流式加载，抽取紧凑事实后释放 `Compilation`。
- [x] 根加载 `roots.yaml`：通用默认 + 本仓库 `non_deliverables_tools/jcc_audit_ast_cli/configs/deadcode-roots.yaml`（`JccApiVisibility=public`、`services/*.yaml`、`node.yaml`、`[McpTool]`、`[DynamicDependency]`、`JsonContext`）。
- [x] RTA：仅从实例化点集合解析接口/虚方法目标。
- [x] 三态 + reason + root/protecting path；`explain <symbol>` 输出到根路径或保护根。
- 退出判据：先 `--scope modules/<单域>` 跑通，再 `build/sln/JoinCode.slnx` 全仓出报告；`dead` 类抽样 20 条人工核对 0 误报（记录表）；JSON `schemaVersion=1`。

### P4 性能内核（数据导向 + Span/并行/SIMD）

- [x] 图内核：`int` 节点 + CSR + bitset frontier；`Vector128/256/512` 热循环（运行时 `IsHardwareAccelerated` 分发）+ 标量回退；`--simd auto|off`；`PLINQ` 并行建图；零显式锁。
- [x] 减少语义查询：对 `MemberAccess/Invocation/ObjectCreation/Attribute` 下冗余 `SimpleNameSyntax` 预筛跳过；语义模型按语法树缓存复用；生成源码加载跳过框架生成器目录（保留自定义生成器输出以维持可达性）。
- [x] 同一 scope 跑 3 次取中位数，分阶段计时写 `.xxx/logs/deadcode/p4-services-*.json` 并抄入本文档。
- 退出判据：`--simd off` 与 `--simd auto` 同一输入输出 sha256 相同；相对 P3 基线耗时下降并留有数据（ADR 0234）；`grep` 无显式锁。

### P5 基线与门禁（只卡新增）

- [x] `--baseline <file>`、`--fail-on new|dead`；baseline 只减不增。
- [x] `non_deliverables_tools/scripts/Verify-DeadCode.py`：`timeout 30`，只跑 `deadcode analyze` / 受影响 scope 快路径；全仓 `audit` 走异步/定期任务，不进同步门禁。
- 退出判据：夹具注入 1 个新死方法 → 门禁红（exit 2/脚本 exit 1）；移除 → 绿；`--fail-on none` 同输入 exit 0；原样输出留档。

### P6 分析器 P0 修正（JCC7001/2/3）

- [x] `DeadCodeRule` 改为符号级 + 编译内可达性 fixpoint；去掉 `SyntaxReferencedMethodNames`/`AttributeMethodNames`/`EventSubscribedMethodNames` 名字集合判活、`HasCustomAttribute` 一刀切、`HasInternalsVisibleTo`/`HasPublicMembers` 整类免检；`IsInterfaceImplementation` 及 override 保留为保护根。
- [x] 共享根/判定辅助放 `aot_safety_shared`（netstandard2.0、analyzer-safe），与 CLI 根语义同源。
- [x] 分析器测试正反例（按 ADR 0194 只守关键点）。
- 退出判据：`JccAnalyzerFeatures=-DeadCode` 与 `DeadCode` 二值真机对比记录（见 §5）；全仓编译 0 警告。

### P7 消费接入、旧路径退役与清理

- [x] 旧检测路径：`GraphAnalytics.DetectDeadCodeAsync`、`DeadCodeEntry`、`GraphToolHandlers.DetectDeadCodeAsync`、`GraphDetectDeadCode` 相关枚举/DTO/测试已按归档流程退役（`DeadCodeEntry.cs` 归档 `.xxx/DeadCodeEntry.cs.20261224.del`）；`DeadCodeHintAnalyzer` 保留为情绪提示并改写为指向 `jcc-audit deadcode`。
- [x] jcc 通用 Agent 可见性：`jcc-audit -h` 覆盖全部子命令；不新增薄 delegate 组——`jcc-audit.exe` 可经 shell 直接调用且 `-h` + 稳定 JSON 自描述，避免在 `cli_nodes` 轻量 AOT 依赖墙重复一份参数面；后续确有 `jcc tool find` 发现诉求时再按 `github` 组模式评估。
- [x] 首轮清理：全仓 110 条 `dead` 候选全部处理（原文件归档 `.xxx/deadcode-cleanup-20261224/`，方法级移除由临时 Roslyn 脚本精确执行，脚本不落仓库）；其中 109 条经清理移除，`SwissTableHelper.FindForInsert.cs` 整文件归档 `.xxx/SwissTableHelper.FindForInsert.cs.20261224-2208.del`。剩余 1 条 `PromptSectionGenerator.PromptSectionInfo.WithTriggers` 编译验证为误报：根因是 `FastProjectLoader` 同时加入包引用 `System.Collections.Immutable` 8.0 与运行时框架 10.0 导致 CS0433 绑定错误、`Select(info => info.WithTriggers(...))` 调用边丢失；已在加载器按程序集简单名去重（保留先加入的项目/包引用）并补 `FastProjectLoaderReferenceTests` 回归测试，源码恢复后全仓审计 `dead=0`，基线清空为 0 条。
- 退出判据：旧符号源码/资源登记 `grep` 0 命中（仅历史文档保留引用）；`git status --short` 无意外新增文件；全仓编译 0 警告 0 错误；全仓审计 `dead=0`、基线 0 条；清理记录见 §9。

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `jcc-audit deadcode` 子命令骨架 + JSON 契约 + `-h` | 本仓库脚本/门禁、jcc 通用 Agent | 已实现（P1） | 已验收（P1 真机） |
| `deadcode analyze` 单编译符号级扫描 | 分析器同源语义对照、门禁快路径 | 已实现（P2） | 已验收（P2 夹具真跑 + 单测） |
| `deadcode audit` 全仓图 + 根清单 + RTA + 三态 | 死代码报告与清理决策 | 已实现（P3） | 已验收（P3 真机全仓 + 抽样 20 条 0 误报 + 单测 19/19） |
| 数据导向图内核 + Span/并行/SIMD + 分阶段计时 | 全仓性能 | 已实现（P4） | 已验收（P4：off/auto 规范化输出一致；scope 3 次中位数 27.1s→21.9s；全仓 274.5s→165.4s） |
| `--baseline`/`--fail-on` + `Verify-DeadCode.py` | CI 异步/本地门禁 | 已实现（P5） | 已验收（P5：夹具注入红→回退绿；fail-on none 载荷一致；单测 22/22；scope 快路径 26.8s 通过） |
| `DeadCodeRule` 符号级可达性修正 + 共享根定义 | `aot_safety_generator` 编译期提示 | 已实现（P6） | 已验收（P6：8/8 单测；DoD 旧符号 0 命中；开关二值 on=JCC7001/2/3 3 条、off=0；全仓 240 项目 0 警告 0 错误） |
| 旧 `GraphAnalytics` 死代码路径退役 + 首轮清理 | code_index/工具目录 | 已实现（P7） | 已验收（P7：旧符号源码/资源 0 命中；工具面 47→46 门禁通过；全仓编译 240 项目 0 警告；110 条候选清理 109 条 + 1 条误报经引用去重修复；全仓审计 `dead=0`、基线 0 条；受影响测试 CLI 24/24、60/60、9/9；单域门禁 exit 0） |

## 6. 真机二值验收表（关 → 开）

原始输出保存在 `.xxx/deadcode-accept/logs/`；同一输入、两条命令、原样贴出；缺任何一侧 = 未验收（ADR 0241 第十三条/第二十五条）。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| JCC7001/2/3 分析器组：`/p:JccAnalyzerFeatures=-DeadCode` vs `DeadCode`，夹具（`.xxx/deadcode-accept/analyzer-fixture/`）含死 private 方法、接口实现+活 helper、活 public 方法、未用 internal 类型/枚举 | 已验收：`p6-analyzer-off4.sarif`，JCC7001/2/3 0 条；build exit 0，0 警告 0 错误 | 已验收：`p6-analyzer-on4.sarif`，只命中 `JCC7001 void Holder.Dead()`、`JCC7002 UnusedType`、`JCC7003 UnusedEnum`；接口实现 `Runner` 及其 `Active` helper 不报；build exit 0，0 警告 0 错误 | 关=无诊断；开=精准命中 3 条，不误报接口实现/活方法 |
| SIMD 路径：`jcc-audit deadcode audit build\sln\JoinCode.slnx --scope modules\services --simd off` vs `--simd auto` | 已验收：`p4-services-off-run{2,3}.json`/`p4-services-off.json`，`dead=9 test-only=4 uncertain=25`，规范化载荷 sha256 `839BE9D3…3EC4134` | 已验收：`p4-services-auto*.json`，同一 `dead=9 test-only=4 uncertain=25`，规范化载荷 sha256 `839BE9D3…3EC4134` | 6 次运行 Summary+Findings 规范化载荷完全一致；仅 `Timestamp`/`timingsMs` 变化（两字段不参与哈希） |
| 门禁：`--fail-on none` vs `--fail-on new`，同一夹具含 1 个新增死方法 | 已验收：`p5-cli-none.json`，exit 0，`dead=4` | 已验收：`p5-cli-new.json`，exit 2，`baseline=3 new=1 resolved=0`，命中 `M:FixtureApp.Program.DeadInjected` | 只有退出码与 `baseline/new` 诊断变化；`Summary`+`Findings` 载荷一致（`reportPayloadEqual=True`） |
| 基线棘轮：无 baseline vs 有 baseline（仅存量 dead） | 已验收：夹具当前 3 条存量 dead、基线 3 条，`new=0` exit 0；`--update-baseline` 模拟旧基线多 1 条时收缩 4→3 | 已验收：新增 1 条后 `new=1` exit 2；`--update-baseline` 遇新增 dead 拒绝扩大基线 exit 1 | 存量不计新增；基线只减不增 |
| P7 旧路径退役与首轮清理（无运行时开关，按前 → 后对照留痕）：`graph_detect_dead_code` 退役 + 110 条 dead 清理 | 退役前工具面 `search` 组 47 项、旧符号命中；清理前 P4 全仓 `dead=110` | 退役后 `search` 组 46 项、旧符号源码/资源 `grep` 0 命中；109 条清理移除 + `WithTriggers` 误报经 `FastProjectLoader` 程序集简单名去重后转活，最终全仓审计 `dead=0`、基线 0 条；全仓编译 240 项目 0 警告 0 错误；测试 CLI 24/24 + 60/60 + 9/9；单域门禁 exit 0 | 旧路径代码/登记归零；110 条 dead 全部归零且基线清空；误报候选未误删 |

## 7. 其他验收方式

| 方式 | 做法 | 判据 |
|---|---|---|
| 关键点单元测试（ADR 0194） | 根模型（4 类根）、RTA（有/无实例化点）、三态分类、确定性输出；只守核心语义与曾经出 bug 的模式 | 每条正反例各一；不补 getter/DTO 测试 |
| 夹具真机验收（ADR 0080） | `.xxx/deadcode-accept/fixtures/` 10 类模式跑 `jcc-audit deadcode audit/analyze/explain` | 每类输出与原样命令日志相符 |
| 确定性 | 同一输入连跑两次，`sha256sum` 对比 JSON | 完全一致（并行/SIMD 下仍稳定） |
| 与既有分析器对账 | `jcc-audit audit build/sln/JoinCode.slnx --fast --filter JCC7001 --format json` 与 `deadcode analyze` 结果逐条 `explain` 分类 | 差异每条归档：盲区 / 漏报 / 误报；误报=0 或修复后为 0 |
| 真实仓库抽样审查 | 全仓报告 `dead` 类随机抽 20 条人工核对，`uncertain` 抽 10 条 | `dead` 误报 0；存疑类不判删 |
| 性能实证（ADR 0234） | 同一 scope 跑 3 次取中位数；P3 与 P4 前后对比；`--simd off/auto` 对比 | 分阶段计时表 + 输出一致；`perf:` 提交带基线与实测 |
| 红绿注入 | 夹具临时新增死方法 → 门禁/诊断红；撤销 → 绿（保留原样输出） | 红→绿可重复 |
| 旧路径退役与清理回归（P7） | 删除旧工具登记后跑 `Verify-ToolSurface.py` 等工具面门禁；清理 109 个 dead 方法并修复 1 条误报后跑全仓编译、全仓审计、受影响测试、旧符号 grep、单域门禁 | 编译 0 警告、测试全绿、旧符号 0 命中、`dead=0`、基线 0 条 |
| 静态门禁 | `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-AdrNumbering.py`、`Verify-FeatureFlagCatalog.py`（若新增开关）、`Build-AllDomains.ps1`（动共享层时） | 全部 exit 0；未验证路径逐条写明原因 |

## 8. 清理方式

### 8.1 判死代码的清理（永不直接删除）

1. 确认 `dead`（且不在 `protected`/`uncertain`）→ 同模块成批（≤10 文件/批）执行。
2. `Move-Item` 到 `.xxx/{原文件名}.{原后缀}.{yyyymmdd}.del`（ADR 0008 / 0192；**禁用** `Remove-Item`/`del`/`rm`，**禁用** `git mv`）。
3. 修复引用：`<see cref>` 改文字描述、清理 `GlobalUsings.cs` 残留、相关测试同批归档。
4. 编译 + 相关测试 + 有行为变更的真机验收通过 → `git commit`（`refactor: ...`），由提交记录删除。
5. 每次清理后同步下调 baseline（只减不增，ADR 0209/0210 棘轮）。

### 8.2 旧检测实现的退役

- 新 CLI 验收通过后，`GraphAnalytics.DetectDeadCodeAsync` / `DeadCodeEntry` / `GraphToolHandlers.DetectDeadCodeAsync` / `GraphDetectDeadCode`（含 DTO、`CodeToolName` 枚举、工具目录登记、测试）按 8.1 归档；`DeadCodeHintAnalyzer` 仅保留提示，不参与判据。
- `DeadCodeRule` 改造前先归档旧版整文件（`.xxx/DeadCodeRule.cs.{yyyymmdd}.del`）；删除的旧常量/规则同步归档。
- 归零原则（ADR 0209）：不新增逐点 `#pragma`/`SuppressMessage`/白名单；确需动态根声明 → 写进 `roots.yaml` 的 `assembly` 段（声明式根，不是例外）。

### 8.3 临时产物、配置与收尾

- 所有报告/基准/计时写 `.xxx/logs/deadcode/`；不落仓库根（调用一律显式 `--output`，避免 `audit-report-*.json` 散落 cwd）。
- `roots.yaml` / baseline 文件：每项带原因；baseline 只降不升；过期或有变更即复审并归档旧版。
- 收尾检查：`git status --short` 仅含预期文件；`.xxx/` 归档文件存在；旧符号 `grep` 0 命中；全仓编译 0 警告；本文档转 `implemented/` 并同步 `docs/README.md` 计数（`Verify-DocMetadata.py --check-index` 对账通过）。

## 9. 验证记录（逐批累计）

- P0：`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`（245 ADR）、`Verify-TaskNumbering.py` 均 exit 0；基线 JCC7001=393 / JCC7002=247 / JCC7003=1（216 项目，111.6s / 107.8s / 93.7s），报告在 `.xxx/logs/deadcode/baseline-jcc700*.json`；夹具 `dotnet build` 0 警告 0 错误。
- P1：`dotnet build JccAuditCli.csproj` 0 警告；`DeadCodeCliTests` 10/10；真机 `deadcode -h` exit 0、`deadcode` exit 64、`deadcode audit --format json` exit 64、`deadcode audit .xxx/deadcode-accept/fixtures` exit 3 并输出“尚未实现”，原样输出在 `.xxx/deadcode-accept/logs/p1-*.txt`。
- P2：`dotnet build JccAuditCli.csproj` 0 警告；新增 `DeadCodeSingleCompilationAnalyzer`、`DeadCodeAnalyzeCommand`、`DeadCodeReportWriter`、`DeadCodeTargetResolver`，`FastProjectLoader` 支持外部日志、按 `ImplicitUsings` 补全局 using 语法树并过滤运行时目录非托管 DLL（消除 13 个 CS0009，夹具 0 绑定错误）；`DeadCodeSingleCompilationAnalyzerTests` 1/1（`--filter FullyQualifiedName~DeadCode` 11/11）；夹具真机 `jcc-audit.exe deadcode analyze .xxx/deadcode-accept/fixtures/FixtureApp/FixtureApp.csproj --format text` exit 0，命中 `DeadCycleA`/`DeadCycleB`/`DeadPrivate` 3 项，未误报 `OnChanged`（事件方法组）、接口实现、泛型调用、特性参数引用，原样输出在 `.xxx/deadcode-accept/logs/p2-fixture-analyze.txt`；`--fail-on dead --output` exit 2 且写出 JSON 报告（`.xxx/deadcode-accept/logs/p2-fixture-failon.json`）；同一输入两次运行，去除易变字段 `Timestamp`/`TimingsMs` 后规范化载荷 sha256 一致（`467CE10A…`）。已知限制：自举分析 `JccAuditCli.csproj` 时 `FastProjectLoader` 仍有 920 个绑定错误（Roslyn 等包引用未解析，stderr 已告警“可达性结果可能不完整”），列为 P3 全仓加载前置修复项。
- P3：`dotnet build JccAuditCli.csproj` 0 警告；新增 `DeadCodeSymbolId`、`DeadCodeRootsConfig`、`DeadCodeGraphModels`、`DeadCodeFactExtractor`、`DeadCodeGlobalAnalyzer`、`DeadCodeAuditCommand`、`DeadCodeExplainCommand` 与默认 `configs/deadcode-roots.yaml`；`dotnet test --filter FullyQualifiedName~DeadCode` 19/19 通过（新增模块初始化器根、不确定分派向上游传播单测）。真机 scope 验证：`jcc-audit.exe deadcode audit build/sln/JoinCode.slnx --scope modules/services` exit 0，`projects=13 total=38 dead=15 test-only=4 uncertain=19 protected=2918`（`ApplyReload` 归 `test-only`，保护根 `test:JoinCode.Hub.Tests`）；`--scope modules/generators` exit 0，`projects=15 total=3 dead=3 test-only=0 uncertain=0 protected=1280`；`--scope modules/storage` exit 0，`projects=10 total=33 dead=15 test-only=2 uncertain=16 protected=2429`（`MonitorSession.ToStatus` 已保护）；`--scope modules/apps/engine` exit 0，`projects=1 total=5 dead=2 test-only=0 uncertain=3 protected=842`（`CapabilityPluginCatalog.LoadAsync<TPlugin>` 经生成代码可达）。全仓最终命令：`artifacts\bin\JccAuditCli\Debug\net10.0\jcc-audit.exe deadcode audit build\sln\JoinCode.slnx --format text --output .xxx\logs\deadcode\p3-full.json > .xxx\logs\deadcode\p3-full.stdout.log 2> .xxx\logs\deadcode\p3-full.stderr.log`，exit 0，耗时 274.5s，`dead=110 test-only=101 uncertain=100 protected=62112 total=311`（报告 234 个项目，`schemaVersion=1`，`projects=234`；原样输出在 `.xxx\logs\deadcode\p3-full.stdout.log`）。P3 质量修正与验收：接口显式实现/公共接口实现纳入契约根；生成器入口与 `[Generator]` 实例化；`resources/composition/services/*.yaml` 的 `type:`/`factory:` 加入根；`ProjectReference` 传递闭包 + 按 `<AssemblyName>` 精确解析输出 DLL；MSBuild `<Using>` 全局 using 与 `<InternalsVisibleTo>` 合成；主 slnx 未纳入的测试项目自动补充（`Hub.Tests` 等）；`[ModuleInitializer]` 作为 entry 根；RTA 未命中的分派目标沿调用边传播为 `uncertain`（不再把其被调方法误报 dead）；纳入 `artifacts/obj/*/generated` 源码生成器输出且生成方法不作为报告候选。抽样：从 `.xxx/logs/deadcode/p3-full.json` 的 110 条 `dead` 以随机种子 20261226 抽取 20 条人工核对，0 误报（记录表如下）。

| # | 符号 | 项目 | 核对结论 |
|---|---|---|---|
| 1 | `Core.Configuration.ModelFetch.ModelListFetcher.ParseStringArray` | JoinCode.Guard.Configuration | 全仓无调用，真 dead |
| 2 | `McpToolRegistry.RemoteClientRegistry.GetAllEntries` | Mcp | 仅声明无调用（`ClearAllAsync` 直接取 `snapshot.Values`），真 dead |
| 3 | `JoinCode.CliCommands.SlashSchemaExecutor.WriteUnknownCategory` | jcc | 同文件重复定义，共享类只调用旧版本，真 dead |
| 4 | `Api.LLM.AnthropicToolChoice.Named` | JoinCode.Llm | 全仓无调用，真 dead |
| 5 | `Structura.Collections.SR.Format(IFormatProvider?, string, params object?[]?)` | Structura | 无调用方（现有调用走 1~3 参数重载），真 dead |
| 6 | `JoinCode.Entry.StartupWorkflow.RunOnboardingIfNeededAsync` | jcc | 全仓无调用，旧 onboarding 流程，真 dead |
| 7 | `Structura.Collections.SwissTableHelper.ProbeFindForInsertValueType` | Structura | 仅被死链 `ProbeCoreFindForInsert` 调用，真 dead |
| 8 | `JoinCode.Entry.StartupWorkflow.HandleInteractiveStepAsync` | jcc | 仅被死链 `RunOnboardingIfNeededAsync` 调用，真 dead |
| 9 | `AotSafety.Generator.Rules.SyncDisposeOnAsyncDisposableRule.IsWhitelistedDualInterface` | AotSafety.Generator | 仅声明固定返回 false，无调用，真 dead |
| 10 | `McpToolDispatch.GitHubRunLogFilter.GetSectionPreview` | jcc-gh | 仅声明无调用，真 dead |
| 11 | `Core.Bridge.BridgeApiErrors.DescribeHttpError` | Bridge | 仅声明无调用（测试调用的是 `BridgeDebugUtils.DescribeHttpError`），真 dead |
| 12 | `JccAuditCli.AsyncIssueRewriter.TryAddAwaitToInitializer` | jcc-audit | 仅声明无调用，真 dead |
| 13 | `Structura.Collections.SwissTableHelper.ProbeFindForInsertCustomComparer` | Structura | 仅被死链 `ProbeCoreFindForInsert` 调用，真 dead |
| 14 | `Core.Configuration.ExternalRulesLoader.Deduplicate` | JoinCode.Guard.Configuration | 仅声明无调用，真 dead |
| 15 | `Core.Prompts.Sections.SectionResources.SplitLines` | JoinCode.Brain.Prompts | 仅被死链 `Lines(string,string)` 调用，真 dead |
| 16 | `Core.Bridge.ClientRegistry.GetAllSockets` | Bridge | 仅声明无调用，真 dead |
| 17 | `Tools.Shell.BuildOutputToolHandlers.BuildGetOutputFailedDiagnostic` | JoinCode.Hands.Shell | 仅声明无调用，真 dead |
| 18 | `JoinCode.Entry.StartupWorkflow.BuildUpdatedConfig` | jcc | 仅被死链 `PromptAndSaveProviderConfigAsync` 调用，真 dead |
| 19 | `Structura.Collections.SwissTableHelper.FindForInsertForSse2` | Structura | 仅被死链 `DispatchFindForInsert` 调用，真 dead |
| 20 | `Tools.Handlers.FileToolHandlers.RecordFileOperationTelemetry` | JoinCode.Hands.Core | 仅声明无调用（调用方直接调用 `_telemetry.RecordFileOperationTelemetry`），真 dead |

- P4：新增 `DeadCodeBitset`（位图 + `Vector512/Vector256/Vector128` 运行时 OR 分发 + 标量回退）与 `DeadCodeGraphKernel`（PLINQ 并行构建 CSR 邻接、位图分层 BFS、RTA 分派遍历、父指针 `int[]`）；`DeadCodeGlobalAnalyzer` 适配 CSR/位图/`int[]` 父指针；`DeadCodeAuditCommand` 传递 `--jobs`/`--simd`；`DeadCodeFactExtractor` 跳过被父节点覆盖的冗余 `SimpleNameSyntax` 语义查询；`FastProjectLoader` 生成源码加载跳过 `System.Text.Json.SourceGeneration`、`System.Text.RegularExpressions.Generator`、`Microsoft.Extensions.Configuration.Binder.SourceGeneration`、`Microsoft.Interop.LibraryImportGenerator`，保留自定义生成器（`McpToolDispatch`/`EnumMetadata`/`PartCatalog`/`ToolPrompt` 等）。验证：`dotnet build non_deliverables_tools\jcc_audit_ast_cli\JccAuditCli.csproj -v:minimal` 0 警告 0 错误；`dotnet test ... --filter FullyQualifiedName~DeadCode` 19/19 通过。二值：`artifacts\bin\JccAuditCli\Debug\net10.0\jcc-audit.exe deadcode audit build\sln\JoinCode.slnx --scope modules\services --format text --output <file> --simd off|auto` 各跑 3 次全部 exit 0；归一化 `Summary`+`Findings`（剔除 `Timestamp`/`TimingsMs`）载荷 sha256 六次全为 `839BE9D32F95AB82CC729E5A63E53DEB4923940C6D9C44E8FFEEDA8263EC4134`，`dead=9 test-only=4 uncertain=25`。计时（3 次中位数）：auto `LoadMs=21691.3 GraphMs=40.5 ReachMs=4.2 TotalMs=21912.7`；off `LoadMs=23669.9 GraphMs=30.8 ReachMs=3.8 TotalMs=23869.2`；P3 同 scope 基线 `LoadMs=26854.8 GraphMs=35.8 ReachMs=3.0 TotalMs=27061.8`（日志 `.xxx/logs/deadcode/p4-services-*.json`）。全仓：`jcc-audit.exe deadcode audit build\sln\JoinCode.slnx --format text --output .xxx\logs\deadcode\p4-full.json` exit 0，耗时 165.4s（P3 274.5s，-39.7%），`projects=234 total=310 dead=110 test-only=94 uncertain=106 protected=55997`；与 `.xxx\logs\deadcode\p3-full.json` 的 `dead` 符号集合逐条一致（无新增 dead），`BuildTokenUsage` 归 protected，6 条 JsonConverter 由 test-only 归 uncertain（更保守）；`protected` 下降来自框架生成器方法不再入图。显式锁扫描 `lock(`/`Monitor.`/`SemaphoreSlim`/`Mutex`/`SpinLock` 0 命中。
- P5：新增 `DeadCodeBaseline`（支持逐行文本与历史 `DeadCodeReport` JSON；`--fail-on new` 仅拦当前 dead 不在基线中的新增项，退出码 2，诊断写 stderr，报告载荷不变）；`DeadCodeReportWriter` 在写报告前校验基线，缺基线/解析失败 exit 64 且不写报告；新增 `configs/deadcode-baseline.txt`（从 P4 全仓报告生成的 110 条存量 dead）；新增 `non_deliverables_tools/scripts/Verify-DeadCode.py`（内建 `timeout=30` 上限、只允许 `--scope` audit 或 `--project` analyze，禁止全仓默认路径；`--update-baseline` 只允许收缩、`--init-baseline` 显式初始化）。验证：`dotnet build JccAuditCli.csproj` 0 警告；`dotnet test --filter FullyQualifiedName~DeadCode` 22/22 通过（新增 `DeadCodeBaselineTests` 3 条：文本解析、JSON 只取 dead、new/resolved 计算）。夹具红绿：`Verify-DeadCode.py --project .xxx/deadcode-accept/fixtures/FixtureApp/FixtureApp.csproj --roots .xxx/deadcode-accept/fixtures/roots.yaml --baseline .xxx/deadcode-accept/baselines/fixture-baseline.txt` 存量 3 条时 exit 0（`.xxx/deadcode-accept/logs/p5-gate-green.stdout.log`）；向 `Program.cs` 注入 `DeadInjected` 后脚本 exit 1（`baseline=3 new=1 resolved=0`，`p5-gate-red.stdout.log`），CLI `--fail-on new` exit 2 且命中 `M:FixtureApp.Program.DeadInjected`，`--fail-on none` 同输入 exit 0，报告 `Summary`+`Findings` 载荷一致（`p5-cli-new.json` vs `p5-cli-none.json`）；回退注入后门禁 exit 0（`p5-gate-green-after-revert.stdout.log`）。棘轮：伪造旧基线多 1 条 → `--update-baseline` 收缩 `4 -> 3` exit 0（`p5-baseline-shrink.stdout.log`）；基线仅含 1 条存量 → `--update-baseline` 拒绝扩大 exit 1 并列出新增 2 条（`p5-baseline-grow-refuse.stdout.log`）。单域快路径：`python non_deliverables_tools\scripts\Verify-DeadCode.py --scope modules\services` exit 0，耗时 26.8s（内建 30s 上限内），`baseline=110 new=0 resolved=101`，`dead=9`（`p5-gate-scope-services.stdout.log`）。
- P6：新增共享 `modules/generators/aot_safety_shared/DeadCodeRootSemantics.cs`（入口/静态构造/ModuleInitializer/用户特性/生成器入口/外部可见契约/接口实现/重写保护根），并在 `AotSafety.Generator.csproj` 链接进分析器；新增 `rules/dead_code/DeadCodeCompilationGraph.cs`（单编译全语法树符号收集、语义模型引用边、保护根 BFS fixpoint、候选方法/类型/枚举），`DeadCodeRule` 改为 `RegisterCompilationEndAction` 单次整图分析并输出 JCC7001/2/3；CLI `DeadCodeFactExtractor` 改用共享 `DeadCodeRootSemantics`，删除本地重复根判定。旧 `SyntaxReferencedMethodNames`/`AttributeMethodNames`/`EventSubscribedMethodNames`/`HasCustomAttribute`/`HasInternalsVisibleTo`/`HasPublicMembers` 符号在当前规则文件 0 命中；旧版 `DeadCodeRule.cs` 归档 `.xxx/DeadCodeRule.cs.20261224.del`。验证：`dotnet build modules\generators\aot_safety_generator\AotSafety.Generator.csproj -v:minimal` 0 警告 0 错误；`dotnet test modules\generators\aot_safety_tests\AotSafety.Tests.csproj --filter FullyQualifiedName~DeadCodeRulesTests` 8/8 通过（死方法、死环、可达链、接口实现+override helper、事件/特性根、含 public 成员未用类型、未用枚举、IVT 不整编译免检）；`dotnet build non_deliverables_tools\jcc_audit_ast_cli\JccAuditCli.csproj` 0 警告，CLI `--filter DeadCode` 22/22 通过。二值：夹具 `.xxx/deadcode-accept/analyzer-fixture/AnalyzerFixture.csproj` 执行 `dotnet build ... --no-incremental -p:JccAnalyzerFeatures=-DeadCode|-DeadCode -p:ErrorLog=<abs>.sarif`：两侧 exit 0、0 警告 0 错误；关闭侧 `p6-analyzer-off4.sarif` JCC7001/2/3=0，开启侧 `p6-analyzer-on4.sarif` 精准 3 条（`void Holder.Dead()`、`UnusedType`、`UnusedEnum`），接口实现 `Runner`/helper `Active` 不报。全仓：`pwsh non_deliverables_tools\scripts\Build-AllDomains.ps1` exit 0，240 项目，用时 2:19.82，`warningLines=0 errorLines=0`（`.xxx/logs/build/20261224-215409-full.log`）。
- P7：旧检测路径退役——`IGraphAnalytics.DetectDeadCodeAsync`/`GraphAnalytics.DetectDeadCodeAsync`/`IsEntryPoint`/`GraphToolHandlers.DetectDeadCodeAsync`/`GraphDetectDeadCode` 枚举、DTO 序列化注册与 3 个 `GraphAnalyticsTests` 旧测试删除，`DeadCodeEntry.cs` 归档 `.xxx/DeadCodeEntry.cs.20261224.del`；`DeadCodeHintAnalyzer` 提示改为指向 `jcc-audit deadcode audit/explain`；`tool_permissions.yaml`/`tool_execution.yaml`/`tool_catalog.yaml`/`policies/search.yaml`/`cli_groups.yaml`/`search/node.yaml`/`help.txt` 移除 `graph_detect_dead_code`（`search` 组工具数 47→46）；`DeadCodeCli` 移除未实现退出码占位，`Program.Fix.cs` 顶层帮助补 deadcode 退出码。工具面门禁 `Verify-ToolSurface.py`、`Verify-ToolGroupNodes.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ExecutionToolRegistry.py`、`Verify-CliNodeInheritance.py`、`Verify-FeatureFlagCatalog.py`、`Verify-DocMetadata.py` 均 exit 0（日志 `.xxx/logs/p7-*.log`）；旧符号（`DetectDeadCodeAsync|GraphDetectDeadCode|DeadCodeEntry|graph_detect_dead_code`）在 `modules/`、`resources/`、`non_deliverables_tools/` 的代码/配置/资源中 `grep` 0 命中，仅历史文档保留。首轮清理——用临时 Roslyn 工具（置于系统临时目录、不落仓库）按 `.xxx/logs/deadcode/p4-full.json` 将 110 条 `dead` 精确映射到 60 个文件的 110 个 `MethodDeclarationSyntax`（干跑 `files=60 matched=110 failures=0`），归档原文件到 `.xxx/deadcode-cleanup-20261224/<相对路径>.20261224.del` 后移除方法；首次全仓编译暴露 2 个项目问题：`PromptSectionGenerator.WithTriggers` 在 `Initialize` 的 `RegisterSourceOutput` lambda 内被调用（说明 P4 报告该条为误报），`SwissTableHelper.FindForInsert.cs` 被移除方法后仅剩无引用的 `InsertSlotTracker` 嵌套类（CS0649）。处理：从归档恢复 `PromptSectionGenerator.cs` 并仅移除真 dead `EscapeRegex`；将只剩无用嵌套类的 `SwissTableHelper.FindForInsert.cs` 整文件 `Move-Item` 归档到 `.xxx/SwissTableHelper.FindForInsert.cs.20261224-2208.del`；`WithTriggers` 源码恢复并暂留 `configs/deadcode-baseline.txt` 1 条待定性（基线由 110 条收缩为 1 条）。验证：`pwsh non_deliverables_tools\scripts\Build-AllDomains.ps1` exit 0，240 项目，用时 01:47.93，`warningLines=0 errorLines=0`（`.xxx/logs/build/20261224-220758-full.log`）；`dotnet build JccAuditCli.csproj` 0 警告 0 错误；全仓审计 `jcc-audit.exe deadcode audit build\sln\JoinCode.slnx --output .xxx\logs\deadcode\p7-full.json --fail-on new --baseline non_deliverables_tools\jcc_audit_ast_cli\configs\deadcode-baseline.txt` exit 0，耗时 170.5s，`projects=220 total=202 dead=1 test-only=95 uncertain=106 protected=56021`，`baseline=110 new=0 resolved=109`（审计时旧基线尚为 110；随后收缩为 1）；`Verify-DeadCode.py --scope modules\services --baseline ...` exit 0，`baseline=1 new=0 resolved=1`、`dead=0`（`.xxx/logs/p7-gate-services.log`）；受影响测试 `JccAuditCli.Tests --filter DeadCode` 22/22、`CodeIndex.Tests --filter GraphAnalyticsTests` 60/60、`McpToolDispatch.Tests --filter DeadCodeHintAnalyzerTests` 9/9。jcc 通用 Agent 接入决定：不新增 `cli_nodes` 薄 delegate 组，理由见 §4 P7；`jcc-audit -h` 与稳定 JSON 已满足 shell 调用。

- P7 补充（WithTriggers 误报的通用修复）：复现发现单独分析 `PromptSection.Generator.csproj` 有 19 个绑定错误 `CS0433`（`System.Collections.Immutable` 8.0.0.0 与 10.0.0.0 同名冲突），根因是 `FastProjectLoader` 先加入 `.deps.json`/包引用，再无条件加入运行时目录全部框架 DLL，未按程序集简单名去重，导致语义模型绑定 `Select(info => info.WithTriggers(...))` 失败、调用边丢失。通用修复：`FastProjectLoader.BuildCompilation` 在合并引用后调用 `DeduplicateReferencesByAssemblyName`，按程序集简单名保留先加入的引用（项目/包引用优先于运行时框架 DLL），覆盖所有项目而非针对该符号；新增 `FastProjectLoaderReferenceTests.DeduplicateReferencesByAssemblyName_Keeps_First_Reference_Per_Simple_Name` 回归测试。验证：`dotnet build JccAuditCli.csproj` 0 警告 0 错误；`PromptSection.Generator.csproj` 单项目 `deadcode analyze` 0 绑定错误、`dead=0`；`JccAuditCli.Tests --filter "FastProjectLoaderReferenceTests|DeadCode"` 24/24 通过（`DeadCode` 22 + `FastProjectLoaderReferenceTests` 2）；全仓审计 `jcc-audit.exe deadcode audit build\sln\JoinCode.slnx --output .xxx\logs\deadcode\p7-dedup-full.json --fail-on new --baseline ...` exit 0，`baseline=1 new=0 resolved=1`，`projects=234 total=200 dead=0 test-only=94 uncertain=106 protected=56023`（耗时 185.1s，日志 `.xxx\logs\deadcode\p7-dedup-full.*`）；随后 `configs/deadcode-baseline.txt` 清空为 0 条，`Verify-DeadCode.py --scope modules\services --baseline ...` exit 0，`baseline=0 new=0 resolved=0`、`dead=0`（`.xxx/logs/p7-gate-services-empty.log`）。