# ADR 0208：抑制治理、严格度棘轮与编译成本归因

> 根因：仓库当前有 116 条分析器规则、259 个可编译项目、2513 处警告抑制。要回答三个问题。
> 触发条件：涉及「抑制治理、严格度棘轮与编译成本归因」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted
- 日期：2026-12-13
- 关联：ADR 0205（分析器功能开关与严格度棘轮）、ADR 0207（AI 引导式诊断契约）、TASK226

## 1. 背景

仓库当前有 116 条分析器规则、259 个可编译项目、2513 处警告抑制。要回答三个问题：

1. 「打开所有抑制」是否可行？
2. 「警告改错误」的真实存量是多少？
3. 分析器是否拖慢编译？

实测与审计后，三个问题的答案都不在直觉位置，需要把判断固化成决策。

## 2. 决策一：抑制的三层载体语义不同，禁止混为一谈

抑制存在三个物理位置，此前被当作同一件事统计，导致结论失真：

| 载体 | 粒度 | 语义 | 治理态度 |
|------|------|------|----------|
| `NoWarn`（MSBuild 属性） | 项目 / 解决方案 | **整类问题被无视** | 欠账（DEBT） |
| `#pragma warning disable` | 文件内区间 | 单点豁免，带注释说明 | 规则设计提供的出口（KEEP） |
| `[SuppressMessage]` | 成员级 | 单点豁免，带 Justification | 规则设计提供的出口（KEEP） |

实测分布（`non_deliverables_tools/scripts/Verify-WarningSuppression.py`）：

```
抑制总数 2513 处
  NoWarn            454 处
  #pragma           279 处
  SuppressMessage  1780 处   ← 其中 1745 处集中在 JCC11003
```

`JCC11003`（禁止 null-forgiving `!`）的 1745 处 SuppressMessage **不是欠账**：该规则描述明确写着「仅在反射/延迟初始化等确需边界抑制时用 `[SuppressMessage]` 并注释说明原因」，点豁免就是它设计好的出口。若按「统一清零」处理，等于废掉这条规则。

**因此：抑制审计必须先按载体分层，再看 code。**

## 3. 决策二：抑制只允许从 NoWarn 降级为 pragma，不允许反向

清理项目级 `NoWarn` 的正确方向是**降级为文件内 `#pragma` 并注明原因**，而不是直接删除后硬扛。原因：

- 删除 NoWarn 会让整类诊断重新出现，若存量未清则直接阻断构建；
- 降级为 pragma 后，豁免**可见、可 grep、可逐条审计**，且范围从「整个项目」收缩到「具体几行」；
- 棘轮方向单一：`NoWarn` 数量只减不增。

**禁止新增项目级 `NoWarn` 来抑制 JCC 规则**；确需豁免时用 pragma + 原因注释。

例外：`JCC3007/3010/3011/3012`（测试中 `Task.Delay` 盲等与循环串行 await）原先在 52 个 csproj 各写一遍，已收拢到 `modules/Directory.Build.props` 与 `test/Directory.Build.props` 的条件组，一处声明 + 注释登记为存量欠账。收拢不等于清零，但把「52 个隐形豁免」变成「1 个显形声明」。

## 4. 决策三：严格度只升不降，所有规则目标 error

现状是「`TreatWarningsAsErrors=true` 兜底」：

- 116 条规则里仅 26 条在 `.editorconfig` 显式配置；
- 其余 90 条走 Roslyn 默认 warning，被 `TreatWarningsAsErrors` 升为 error；
- 真正「软」的只有 15 条 `suggestion` + 2 条 `warning`。

本次调整：

| 规则 | 原档 | 新档 | 理由 |
|------|------|------|------|
| JCC12001/12006/12008/12013 | warning / suggestion | **error** | 架构契约破坏会污染所有下游模块，必须硬阻断；`JCC12006` 存量已清（89 个项目补 public 声明） |
| JCC12007 | suggestion | suggestion（观察档） | **属性传递机制缺陷**，见 §4.3 |
| JCC10011 | warning | **error** | 公开 API 禁元组，存量已清零 |
| JCC6801/6802/6803 | suggestion | **error** | 纯语法零语义查询，报错即代表运行期真会出错 |
| JCC6020/6021/6022/6023 | suggestion | **error** | 语义等价、替换机械，AI 可一轮改对 |
| JCC9401/9402/9403 | suggestion | suggestion（观察档） | **实测 104 处误报**，见 §4.2 |
| JCC6031 | suggestion | suggestion（观察档） | 选举/限流/计时存在合法的每轮取时场景 |

### 4.1 一个必须记住的机制：warning 在本仓库等价于 error

`TreatWarningsAsErrors=true` 会把所有 `severity = warning` 升为 error。因此**「保留 warning 作为观察档」在本仓库是无效的**——设成 warning 就会阻断构建，观察档只能用 `suggestion`（IDE 可见为建议、build 静默）。

这条机制曾让我在初稿里把 9402/9403 写成「保留 warning」，实际一编译就变成 12 个 error。

### 4.2 所有权流整组误报（原判断被实测推翻）

升档实测中 `OwnershipFlow` 组报了 104 处，逐一核对后**全部是误报**：

```csharp
// JCC9401 —— 测试里的常态写法，传参是借用不是 move（78 处，集中在两个测试项目）
using var tracker = new ActivityTracker();
var ctx = new FileContext(tracker);   // 构造参数，不接管释放责任

// JCC9402/9403 —— 共享引用被当成第二个所有者（AsyncLock 12 处）
var handle = new ChildActorHandle(...);
_children[workerId] = handle;   // 注册进字典，容器统一释放
await handle.StartAsync(...);   // 9403 误报「转移后使用」
return handle;                   // 9402 误报「第二个所有者」
```

**我曾判断「9401 判定条件明确（using 变量外泄 = 必然双重释放），应第一个升 error」，这个判断是错的。** 规则无法区分「把引用交给构造函数持有」与「转移释放责任」，而 C# 里前者是绝对主流。

根因即 ADR 0206 所述：**「所有权基数」检测必须先能证明「拥有者唯一」才有意义**；在引用类型语言里做不到这一点，检测就必然退化为误报机器。规则保留（`SafeHandle` / 值类型句柄场景仍有效），等加上前置判定再升档。

### 4.3 JCC12007 的属性传递缺陷

`JccAllowInternalsVisibleTo` 设计为「中央默认值 + 项目级追加」：

```xml
<!-- modules/Directory.Build.props -->
<JccAllowInternalsVisibleTo>JoinCode.Plugins.Infrastructure</JccAllowInternalsVisibleTo>
<!-- 项目 csproj -->
<JccAllowInternalsVisibleTo>$(JccAllowInternalsVisibleTo);JoinCode.Brain</JccAllowInternalsVisibleTo>
```

验证结果：

| 检查点 | 实际值 |
|--------|--------|
| 生成的 `GeneratedMSBuildEditorConfig.editorconfig` | `JoinCode.Plugins.Infrastructure;JoinCode.Brain` ✓ 完整 |
| 分析器通过 `GetOptions(tree)` 读到 | `JoinCode.Plugins.Infrastructure` ✗ 丢了项目级追加 |
| 分析器通过 `GlobalOptions` 读到 | `JoinCode.Plugins.Infrastructure` ✗ 同上 |

清空 `artifacts/obj/Brain.Cache` 后重建仍然如此，排除增量缓存。二者取值一致说明是属性 → analyzer config 的传递链路问题，与规则逻辑无关（`SplitList` 支持 `;` 与 `,`，已单独确认）。

**处理**：57 个项目的登记配置已补齐并保留，规则退回 `suggestion`。修好传递链路后可直接升 `error`，无需再改配置。升档前置条件：先写一个能验证「中央值 + 项目级追加同时可读」的测试。

### 4.4 JCC12006 的存量：264 处报错 = 2 个项目漏配

升档后 `JCC12006` 在首轮报 264 处，全部集中在 `Abstractions.Perception`(250) 与 `Abstractions.Exceptions`(14)——两个项目有 public 类型却没声明 `JccApiVisibility`。

修复分两轮暴露：先补这 2 个项目，编译推进后又浮现 19 个项目，再补后仍有遗漏。最终用「扫描所有 csproj + 正则检测 public 顶层类型」一次性补齐 **89 个项目**，才收干。

**教训**：这类「默认值与现实脱节」的规则，不能靠跑编译逐个打地鼠——应当先做全量静态扫描，一次补齐。

同时删除 `WarningsNotAsErrors=JCC3021`：裸 `_ = Task.Run` 无 Dispose 守卫、异常静默丢失，不允许作为 warning 逃逸。

**档位调整必须附理由写在本文件或 `.editorconfig` 注释里；降档需在 ADR 中说明，并在下次评审推翻。**

## 5. 决策四：编译成本归因——成本在项目图，不在规则执行

### 5.1 实验方法与失败教训

用同一 solution、`-t:Rebuild` 全量、切换 `-p:JccAnalyzers` / `-p:EnableNETAnalyzers` / `-p:EnforceCodeStyleInBuild` 做 A/B。共三轮、13 次全量编译。

**第一轮结论是错的**：首组 269s 慢于后续 172s，因为首组是冷启动（VBCSCompiler 未预热、文件缓存空），直接比较会得出「全关比全开更慢」的荒谬结论。

**第二轮同样不可信**：

```
warmup  150s | off-all 225s | both-on 160s | jcc-only 211s | net-only 172s | off-all-retest 223s
```

`off-all` 与 `off-all-retest` 同配置同参数，墙钟 225s vs 223s（一致），但 MSBuild 累计任务耗时差异巨大：

| 指标 | off-all | off-all-retest | 偏差 |
|------|---------|----------------|------|
| Csc 累计 | 391,342 ms | 315,870 ms | −19% |
| Copy 累计 | 96,624 ms | 112,139 ms | +16% |
| GenerateMSBuildEditorConfig | 912 ms | 12,110 ms | **+1228%** |
| Copy（全组极差） | 96,624 ms | 186,356 ms（warmup） | **+93%** |

**同配置、同参数、同代码，单项任务耗时波动可达一个数量级。** 根因是 259 个项目 Rebuild 产生大量文件写入，实时防护扫描与文件缓存状态主导了测量结果，噪声底大于待测量。

**结论：本机不具备做编译耗时定量测量的条件。任何单次墙钟对比都不具有证明力。** 后续若需定量，必须换干净环境（关闭实时防护、固定电源模式、独立磁盘）或改用 CPU 采样 profiler；在本机上只能做结构性判断。

### 5.2 可用的结构性结论

尽管定量失败，有一个反证成立：**全关与全开的 Csc 累计差异落在噪声带内（−19%~+23%），方向不一致**。如果分析器是编译耗时主导因素，全关应当稳定显著更快——实测没有。

结合 `build/build.ps1` 的既有实践（Fast 模式保留 `JccAnalyzers=true`，只关 `EnableNETAnalyzers` / `AnalysisLevel` / `EmitCompilerGeneratedFiles`），可判定：

- 自研分析器（116 条规则，绝大多数纯语法、候选短路）**不是编译瓶颈**；
- 编译侧真实可压缩的成本是 **IO**：生成文件写盘、引用解析、每项目的 EditorConfig 生成。

### 5.3 据此落地的三项优化

| 改动 | 依据 | 收益性质 |
|------|------|----------|
| `EmitCompilerGeneratedFiles` 默认 `true` → `false` | 全仓曾写出 12,878 个生成 `.cs` 文件、近 400 个 `obj/generated` 目录；文档已记录它导致 `native_tui` 报 `CS0111` 假错误 | 减少 259 项目的写盘 IO，同时消除一类假错误 |
| 删除 3 处 `<BuildInParallel>false</BuildInParallel>` | 该名称是 MSBuild **任务参数**，不是项目属性；作为项目属性零消费点（全仓无 `$(BuildInParallel)` 引用），从未关闭任何并行 | 消除「并行被关掉了」的误判；项目级并行实际由 `-m` 控制，默认已开 |
| `WarningsNotAsErrors` 删除 | 见决策三 | 消除唯一警告逃逸口 |

保留未动：`EnableNETAnalyzers=true` / `AnalysisLevel=latest` / `EnforceCodeStyleInBuild=true`。这些是质量基线，降它们等于用正确性换速度；需要快时用 `build/build.ps1 -Mode Fast`，而不是改全局默认。

## 6. 决策五：规则 Id 唯一性与号段

`non_deliverables_tools/scripts/Verify-AnalyzerRuleIds.py` 为门禁脚本，退出码非 0 表示存在重号。

当前状态：116 条规则 / 116 个唯一 Id / **无重号**。历史重号（`JCC9305` 被「局部变量泄漏」与「Actor fire-and-forget」共用）已修复为 `JCC9309`。

遗留问题：**号段交叉**。`AotSafety` 组横跨 `JCC1001..JCC9312`，与 `Concurrency` 的 `JCC3001..9309`、`AsyncSafety` 的 `JCC2001..3021` 完全重叠，无法凭号段判断归属。

**不重排存量号**：会让 `.editorconfig` 档位、279 处 pragma、1745 处 SuppressMessage 全部失效，风险远大于收益。

**规则：新增规则必须开新号段，不复用已有组的号段。** 已有先例：`ClassicPitfalls` 6801-6803、`LinqIdioms` 6020-6023、`OwnershipFlow` 9401-9403。老组不再加新规则。

## 7. 后果

- 抑制审计有了可重复的报告工具与分层口径，不再需要人工翻 2513 处。
- `NoWarn` 中的 JCC 豁免从 62 个散落 csproj 收敛为 2 处中央声明，未来新增测试项目自动继承。
- 15 条软档规则收敛为 11 条 error + 4 条 warning（后者各有明确误报风险理由）。
- 编译耗时无法在本机定量，已记录失败方法与噪声证据，避免后人重复同样的错误实验。
- 生成文件默认不落盘，需要看生成代码时显式 `/p:EmitCompilerGeneratedFiles=true`。

## 8. 未验证 / 遗留

- **升 error 后的全仓存量未逐条确认**：本轮只验证了「全量编译 0 警告 0 错误」，说明存量确实为零；但 `JCC9402/9403/6031` 保持 warning 的误报率未量化。
- **`JCC9001`（直连 File IO）在 17 个项目被项目级关闭**，属真实欠账，需专项改造为 `IFileSystem` 注入。
- **`JCC3007/3010/3011/3012` 已收拢但未清零**，52 个测试项目仍有 `Task.Delay` 盲等，需改 `FakeTimeProvider.Advance()`。
- **`RS2007`（分析器 release tracking）8 处未收拢**。
- 编译耗时需在干净环境复测才能给出定量结论。
