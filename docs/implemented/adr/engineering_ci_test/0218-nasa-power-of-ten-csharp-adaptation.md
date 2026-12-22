# 0218. NASA Power of 10 十条规则在语法分析器中的 C# 适配

> 根因：NASA JPL «Power of 10» 是面向安全关键软件（航天）的十条编码规则。项目已有 Roslyn 分析器 modules/generators/aot_safety_generator（JCC 规则，见 ADR 0205），将十条规则做成编译期检查可以提升代码严谨性。但十条规则出自 C 语言语境，不能逐条照搬，且存量代码体量巨大（modules/ 33637 个方法，其中超过 60 行的 359 个；
> 触发条件：涉及「NASA Power of 10 十条规则在语法分析器中的 C# 适配」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）
> 🔗 **上游**: [0205](0205-analyzer-feature-switches-and-ratchet.md)（分析器功能开关与严格度棘轮）、[0209](0209-exemption-free-analyzer-policy.md)（豁免归零）、[0027](0027-treat-warnings-as-errors.md)（全警告零容忍）

- 状态：accepted
- 日期：2026-12-17
- 决策者：项目负责人

## 1. 背景

NASA JPL «Power of 10» 是面向安全关键软件（航天）的十条编码规则。项目已有 Roslyn 分析器 `modules/generators/aot_safety_generator`（JCC 规则，见 ADR 0205），将十条规则做成编译期检查可以提升代码严谨性。但十条规则出自 C 语言语境，不能逐条照搬，且存量代码体量巨大（`modules/` 33637 个方法，其中超过 60 行的 359 个；`while(true)` 164 个文件），必须遵循 ADR 0205 的「独立开关 + 新规则 suggestion 观察档」与 ADR 0209 的「不写逐点豁免」。

## 2. 十条规则 → C# 适配判定

| # | NASA 规则 | C# 适配 | 落地 |
|---|-----------|---------|------|
| 1 | 只用简单控制流：禁 goto、禁递归 | goto 纯语法可判；递归只在直接自递归时可用符号精确判定 | **JCC9501**（v1；2026-12-18 升 error，见 §5） |
| 2 | 循环必须有固定上界 | 「上界」静态不可证（`while(true)` 里常靠 `break` 退出），规则化误报高 | v1 暂不落地 |
| 3 | 初始化后禁止动态内存分配 | 托管语言处处 `new`，照搬会全仓报错；高频路径分配已有 Performance 组「分配」规则 | 不适用，由现有规则覆盖 |
| 4 | 单个函数不超过一页纸（60 行） | 纯语法按函数体行跨度可判；现有 JCC8001 只管文件 ≤2000 行 | **JCC9504**（v1；2026-12-18 升 error，见 §5） |
| 5 | 每个函数至少 2 条断言 | 全仓 `Debug.Assert` 仅 74 处，对 33637 个方法近零覆盖；先以 suggestion 观察再定口径 | v2 待定 |
| 6 | 数据对象作用域最小化 | 需要数据流/语义分析（局部变量可降为参数、字段可降为局部），成本高 | v2 待定 |
| 7 | 检查所有非 void 返回值、校验所有参数 | 忽略返回值可用语义模型判定；参数校验已有 GuardClause 组 | 部分覆盖，v2 补返回值 |
| 8 | 预处理器只用于 include 与简单宏 | C# 无宏，`#if` 是合法条件编译手段（项目仍大量使用）；只可禁 `#define/#undef` | v1 不落地 |
| 9 | 指针解引用不超过一级 | 仅 `unsafe` 中存在，NativeAOT 纪律本就少用 unsafe | 不适用 |
| 10 | 全警告编译 + 静态分析零警告 | `TreatWarningsAsErrors` + 自研分析器已强制执行（ADR 0027） | **已满足**，无需新规则 |

## 3. 决策

### 3.1 独立分析器组 `NasaPowerOfTen`

- 入口 `NasaPowerOfTenRules`（`[DiagnosticAnalyzer]`），规则放 `rules/nasa_power_of_ten/`，走 ADR 0205 L1 开关（`JccAnalyzerFeatures` 可整组关）。
- 新规则一律 `.editorconfig` 设 `suggestion` 观察档（ADR 0205 §2.3），存量（goto 3 处、超 60 行方法 359 个）不阻断构建；清零后按任务文档逐条升档。
- 不引入逐点 `[SuppressMessage]` / `#pragma` 豁免（ADR 0209）。

### 3.2 JCC9501 — 简单控制流（规则 1）

- 匹配 `SyntaxKind.GotoStatement` 的 `goto label;`；`goto case` / `goto default` 属 switch 结构化惯用写法，不在本规则范围。
- 递归：`MethodDeclaration` / `LocalFunctionStatement` 体内调用自身（符号相等，含泛型 OriginalDefinition 比较）；仅直接自递归，互递归需全编译调用图，v1 不覆盖。
- 成本等级：goto 纯语法；递归语法+符号（只在方法节点进入后做语义查询，符合 ADR 0205 §2.4 先语法后语义）。

### 3.3 JCC9504 — 函数体不超过 60 行（规则 4）

- 覆盖方法、构造函数、析构函数、运算符、转换运算符、访问器、本地函数；按函数体 `{` 到 `}` 的行跨度计数（含首尾花括号行），超过 60 行报。
- 表达式体成员（`=> ...`）固定 1 行，不报。
- 成本等级：纯语法，零语义查询。

## 4. 替代方案

- **一次性全量十条全部做成 error**：存量债务直接炸构建（359 个长方法、164 个 `while(true)`），且 2/3/6/8/9 在 C# 中语义不成立，被否。
- **仅写文档不做规则**：不产生编译期约束，与诉求「让项目更严谨」不符，被否。
- **沿用点豁免标注存量**：违反 ADR 0209「豁免归零」，被否。

## 5. 升档记录

- 2026-12-18（TASK296）：JCC9501 / JCC9504 存量清零后，按 ADR 0205 §2.3 棘轮将 `.editorconfig` 中两条规则从 `suggestion` 升为 `error` 闸门，不保留任何路径或逐点豁免。
- 升档后全仓无增量重编译暴露出并清理 3 处违规：`DshSettingsStore.Flatten`、`WriteLevel` 的直接递归改为显式栈迭代；`CommitCommand.ExecuteAsync`（68 行）拆分预检与提交职责。
- 真机红绿验收与全仓构建记录见 `docs/implemented/task/TASK296-NASA-Power-of-Ten规则升error闸门.md`；具体日志为 `.xxx/logs/probe-nasa-red.log`（注入递归/goto/65 行方法命中 JCC9501/JCC9504 error）、`.xxx/logs/probe-nasa-green.log`（归档探针后构建恢复 0 错误）、`.xxx/logs/build-nasa-ratchet-full-rebuild3.log`（239 工程无增量全仓构建通过）。
