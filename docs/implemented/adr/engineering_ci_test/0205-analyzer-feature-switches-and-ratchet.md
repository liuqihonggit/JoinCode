# 0205. 分析器功能开关与规则严格度棘轮

> 根因：仓库已有 104 个诊断 Id、15 个 DiagnosticAnalyzer 入口。现状是两类粗粒度控制。
> 触发条件：涉及「分析器功能开关与规则严格度棘轮」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）
> 🔗 **上游**: [0029](0029-analyzer-rules-jcc5002-jcc9006.md)（分析器铁律）、[0161](../../proposed/adr/engineering_ci_test/0161-architecture-contract-analyzer-and-gate.md)（架构契约双层执行面）、[0186](0186-dev-loop-startup-budget.md)（高频反馈预算）、[0194](0194-test-only-key-points-policy.md)（测试只守关键点）
> 📋 **执行计划**: [TASK223](../../implemented/task/TASK223-分析器功能开关与经典错误规则.md)

- 状态：accepted
- 日期：2026-12-13
- 决策者：项目负责人

## 1. 背景

仓库已有 104 个诊断 Id、15 个 `DiagnosticAnalyzer` 入口。现状是两类粗粒度控制：

- `JccAnalyzers`（`Directory.Build.props:24,173`）：整个自定义分析器挂载/卸载，只有 `true/false` 两档；
- `.editorconfig` 的 `dotnet_diagnostic.JCCxxxx.severity`：Roslyn 原生逐规则四档，但只压诊断、不阻止分析器注册 `SyntaxNodeAction`，因此**关掉诊断不会省 CPU**。

用户诉求有三条，必须同时满足：

1. **每个功能一个开关** —— 一组规则（一个分析器）要能整体开/关；
2. **规则可以越来越严格** —— 同一条规则允许从 `none → suggestion → warning → error` 逐级拧紧，不能一次到位否则存量债务炸掉；
3. **开关决定分析器是否开** —— 关闭必须真正不注册节点动作，而不是只把诊断藏起来。

不走现有运行时 `JccFeatureFlags`（`modules/abstractions/.../JccFeatureFlags.cs`）：那是进程运行期的功能开关，读环境变量；分析器在编译期运行，进程是 `ServiceHub.RoslynCodeAnalysisService` / `VBCSCompiler`，读不到 CLI 的 `JCC_*` 环境变量。两者作用域不同，不合并。

## 2. 决策

### 2.1 三级开关（单一事实源 = MSBuild 属性 + .editorconfig）

| 级别 | 载体 | 取值 | 默认 | 语义 |
|------|------|------|------|------|
| L0 总开关 | `JccAnalyzers`（MSBuild 属性） | `true` / `false` | `true` | `false` → 分析器程序集不挂到 `OutputItemType=Analyzer`，零加载、零注册 |
| L1 功能开关 | `JccAnalyzerFeatures`（MSBuild → `build_property` → `AnalyzerConfigOptions`） | 分号分隔的分析器 Id；`-Id` 排除；`*` 全部 | 空 = 全部 | 关闭的组**不注册任何节点动作**，真省 CPU |
| L2 规则档位 | `.editorconfig` 的 `dotnet_diagnostic.JCCxxxx.severity` | `none` / `suggestion` / `warning` / `error` | 规则 `[AnalyzerRule]` 特性声明值 | 单条规则严格度；Roslyn 原生，IDE 与 build 行为一致 |

**不引入第四套配置**：不开新 YAML/JSON manifest，不复制 `JccFeatureFlags` 枚举。
**关键透传环节**：`build_property.*` 不会自动进入 `AnalyzerConfigOptions`——必须在根 `Directory.Build.props` 的 `CompilerVisibleProperty` ItemGroup 中登记属性名（与 `JccDomain` / `ProjectType` 同一处）。漏登记时编译不报错、开关静默失效，因此验收必须做真实编译红绿，不能只看单元测试。

### 2.2 L1 解析语义

`ProjectContext.From` 读取一次，得到 `EnabledFeatures`：

- 未设置 / 空 / `*` → 全部启用（fail-open，与 `JccFeatureFlags` 未设置即启用一致；拼错开关名不会把整个分析器关掉）；
- 仅正向项（如 `Performance;AsyncSafety`）→ **只**启用列出的组；
- 含 `-` 前缀项（如 `-ClassicPitfalls`）→ 从"全部"里排除该项；正负同时出现时先取正向集合再剔除负向项；
- 匹配大小写不敏感，首尾空白忽略；未知 Id 静默忽略（fail-open）。

每个 `DiagnosticAnalyzer` 在 `RegisterCompilationStartAction` 内先过闸：

```csharp
if (!projectContext.IsFeatureEnabled(AnalyzerId)) return;
```

关卡在 `ProjectContext` 之后、任何 `RegisterSyntaxNodeAction` 之前——这是"关闭即零成本"的关键位置。

### 2.3 L2 严格度棘轮

档位只能沿 `none → suggestion → warning → error` 单向升级：

- 新规则一律以 `suggestion` 上架（观察期），不阻塞 build；
- 存量清零后由任务文档驱动升档，一次只升一条或一组；
- **降档必须写说明**：在任务/修复文档中记录原因、影响范围和复升计划；禁止静默改 `.editorconfig`；
- 升档前必须已有真机红绿验收（见 §2.5）与正/反例测试。

与 [ADR 0161](../../proposed/adr/engineering_ci_test/0161-architecture-contract-analyzer-and-gate.md) 的 `.editorconfig severity` 先降后升、baseline 只减不增是同一纪律，扩展到全部规则。

### 2.4 成本纪律（与预算守卫挂接）

L1 关闭的组不注册语法节点动作；开启的组仍遵守"先语法后语义"：

1. 每条规则只在必要 `SyntaxKind` 上注册，禁止 `RegisterSyntaxTreeAction` 后全树遍历；
2. 语义查询（`GetSymbolInfo` / `GetTypeInfo`）必须在纯语法前置条件全部通过之后；
3. 编译期可缓存的 `INamedTypeSymbol` 在 `CompilationStart` 取一次，禁止逐节点取；
4. 每个回调首行检查 `CancellationToken`。

新增规则必须标注成本等级（`纯语法` / `语法+符号` / `需要全编译视图`）；第三类不得进 IDE 默认开启的组，只能由 CI 显式指定 `JccAnalyzerFeatures` 开启。

### 2.5 启动诊断与可观测性

- `Directory.Build.props` 用 `Message Importance="low"` 输出 `JccAnalyzers` 与 `JccAnalyzerFeatures` 的生效值，binlog 可查；
- `ProjectContext` 对新增属性写 XML 注释，登记合法值与默认值；
- 每条规则的 XML 注释必须声明所属功能组与成本等级——与"新增开关同步注释"一致。

### 2.6 验收口径（按 ADR 0185）

| 路径 | 判据 |
|------|------|
| 总开关关闭 | `/p:JccAnalyzers=false` 编译，目标规则零诊断 |
| 功能开关关闭 | `/p:JccAnalyzerFeatures=-ClassicPitfalls` 编译，该组零诊断；其他组仍报 |
| 白名单开启 | `/p:JccAnalyzerFeatures=ClassicPitfalls` 编译，只报该组 |
| 严格度升档 | 改 `.editorconfig` 档位后，同一违规片段由 suggestion 变 error，build 红 |
| 红绿验收 | 注入违规 → 诊断出现 → 撤销 → 诊断消失，命令与输出原样留档 |

规则本体的正/反例测试按 ADR 0194 只守关键点：核心语义边界 + 曾经出过 bug 的模式，不补 getter/DTO 类测试。

## 3. 考虑的替代方案

| 方案 | 放弃理由 |
|------|----------|
| 复用运行时 `JccFeatureFlags` + 环境变量 | 编译期进程读不到 CLI 环境变量；且布尔开关无法表达四档严格度 |
| 每条规则一个 MSBuild 布尔属性 | 104 条规则 = 104 个属性，`Directory.Build.props` 膨胀且无法表达档位；`CompilerVisibleProperty` 不支持通配 |
| 只靠 `.editorconfig severity=none` 关规则 | 只压诊断不省 CPU；与"关闭即零成本"诉求不符 |
| 把开关写进源码特性 `[AnalyzerRule(Enabled=false)]` | 改档位要重新编译分析器本体；配置与代码耦合，无法按项目/环境灰度 |
| 新增独立的 analyzer-switches.json | 与 `Directory.Build.props` / `.editorconfig` 双源，必然漂移（同 ADR 0161 方案 D 的理由） |

## 4. 后果

### 正面

- 一个属性关掉整组分析器，IDE 卡顿可即时逃生；
- 新规则以观察档上架，不阻塞任何人的 build，严格度可按债务清理节奏逐级提升；
- 开关位置统一在 `ProjectContext`，新增规则只需声明功能组与成本等级，不重复造门控；
- 与现有 `JccAnalyzers` / `.editorconfig` 完全兼容，存量行为零变化。

### 负面 / 缓解

- 开关层级变多，误配风险上升 → L1 采用 fail-open，未知 Id 静默忽略，并在 binlog 输出生效值；
- 规则作者需要标注成本等级 → 写进 ADR 与规则 XML 注释，review 时检查；
- `.editorconfig` 降档仍需人工纪律 → 由任务文档强制说明，后续可接 automated ratchet 门禁。

## 5. 验证

- [ ] L0：`/p:JccAnalyzers=false` 编译无 JCC 诊断
- [ ] L1：`-ClassicPitfalls` 关闭该组、其他组仍报；白名单只报该组
- [ ] L2：档位由 suggestion 升 error 后 build 红
- [ ] 新规则各有正例/反例测试，编译通过
- [ ] 真机红绿验收记录（命令 + 原样输出）附于 TASK223
