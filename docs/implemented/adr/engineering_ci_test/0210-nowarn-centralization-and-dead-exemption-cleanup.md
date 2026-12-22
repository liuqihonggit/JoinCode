# ADR 0210 — 编译期豁免归零：单一登记表，让编译器说真话

> 根因：ADR 0209 清掉了代码里的 1745 处 [SuppressMessage]，但配置层的散落没动：Directory.Build.props、子目录 props、上百个 csproj 里共有 118 处 NoWarn，同一条警告在多处重复关闭，同一份码表被复制粘贴到四个目录。
> 触发条件：涉及「编译期豁免归零：单一登记表，让编译器说真话」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：已采纳
- 日期：2026-12-13
- 关联：ADR 0205（分析器开关与严格度棘轮）、ADR 0208（抑制治理）、ADR 0209（豁免归零）、TASK228
- 代号：豁免归零（第二阶段：配置层）

## 1. 背景

ADR 0209 清掉了代码里的 1745 处 `[SuppressMessage]`，但配置层的散落没动：`Directory.Build.props`、子目录 props、上百个 csproj 里共有 **118 处** `NoWarn`，同一条警告在多处重复关闭，同一份码表被复制粘贴到四个目录。

用户的诉求很直接：「不要有东一块西一块的豁免和例外，我最讨厌就是例外。」

问题不只是难看。**没有人能回答「仓库现在关了哪些警告、为什么、还能不能关」** —— 因为答案分散在 118 个位置上，且没有一处记录理由。

## 2. 决定

1. **项目级豁免只能有一个来源**：`build/Suppressions.props` 登记表。
2. **L0 全局策略只允许在根 `Directory.Build.props`** 声明（对所有项目都成立的性质）。
3. **层级策略允许在目录级 props 声明**（「一处管一层」不是散落，例如 52 个测试项目共用一处 `Task.Delay` 豁免）。
4. **任何 csproj 不得出现 `NoWarn`** —— 由 `Verify-NoWarnCentralized.py` 门禁强制。
5. 每条登记必须写理由，并区分「结构性接受」与「欠账」；欠账必须写偿还路径。

## 3. 归零实验：先全部删掉，让编译器说真话

不猜哪些豁免有用，**把 118 处全部删除，清空 `obj/`，重新全量构建**，让编译器报出所有真实诊断。

结果暴露三类问题：

### 3.1 大部分豁免是僵尸（关闭了早已不存在的警告）

41 处 `NU5104`（预发布依赖）在清空 `obj/` 后重新 restore + build，**一次都没有出现**。全仓也没有任何一处显式 `PackageReference Version="-preview"`。

**这些豁免关闭的是一个已经不存在的警告。** 豁免会腐烂 —— 依赖升级了、规则修好了、代码改写了，但 `NoWarn` 留在原地，没人会去看它。

同理，`RS2007`（Roslyn 发布跟踪）的 8 处豁免中有 6 处的项目根本不报错。

### 3.2 CS1591 的字符串手术漏了 19 处

ADR 0209 声称把 58 个 csproj 的 `.Replace('CS1591;','')` 收敛为 `<RequireXmlDocs>`，但 `modules/llm/**` 下 19 个项目写的是**三连变体**：

```xml
<NoWarn>$(NoWarn.Replace(';CS1591', '').Replace('CS1591;', '').Replace('CS1591', ''))</NoWarn>
```

上一轮的迁移脚本只认单次 `.Replace`，静默跳过了这 19 处。**这是我上一轮的错误结论，必须在这一轮修正。**

### 3.3 关掉的警告掩盖了真实问题

删掉豁免后暴露并修复的真问题：

| 问题 | 数量 | 修法 |
|---|---|---|
| `CS8603` 可能返回 null | 18 | 重写器方法签名改为 `SyntaxNode?` |
| `IL2026/IL3050` Minimal API 反射绑定 | 4 | 端点显式转 `RequestDelegate`，手写 JSON |
| `IL2026/IL3050` 配置绑定反射 | 4 | 启用 `EnableConfigurationBindingGenerator` |
| `IL2026/IL3050` `JsonArray.Add<T>` | 2 | 显式转 `JsonNode` 选非泛型重载 |
| `CS8604` 可能传 null | 2 | `?? string.Empty` / `?? "兜底文案"` |
| `CS1573` 缺 `<param>` | 3 | 补注释 |
| `JCC10002` 目录混放 | 1 | 16 个测试文件移入 `services/` |
| `NU1510` 冗余包引用 | 4 | 全局策略声明（中央注入与传递依赖重叠） |

## 4. 三个机制性发现（都踩了坑）

### 4.1 restore 阶段不导入 `Directory.Build.targets`

最初把登记表应用逻辑放在 targets 里，`NU` 开头的码（restore 阶段诊断）**静默无效** —— 不报错，就是关不掉。

所以：**`NU*` 码只能进 `Directory.Build.props`**。门禁强制这一条，防止后人重犯。

### 4.2 属性值里的 `@(Item)` 在求值阶段不展开

第一版登记表用「item 清单 + item 变换」：

```xml
<_JccSuppressionCodesText>@(_JccSuppressionCodes)</_JccSuppressionCodesText>
```

实测 `_JccSuppressionCodesText` 的值就是字面量 `"@(_JccSuppressionCodes)"`，NoWarn 里出现了一串垃圾。

改为「每条登记一个带 `Condition` 的 `PropertyGroup`」。**注意**：`@(X, ';')` 带分隔符参数在属性里同样不展开。

### 4.3 MSBuild 属性函数不支持枚举参数

```xml
StartsWith('%(Item.Identity)', $([System.StringComparison]::OrdinalIgnoreCase))
```

报 `MSB4185` 与 `MSB4186`。只能用「两侧统一小写 + 单参 `StartsWith`」实现大小写不敏感 —— 登记表里的路径因此必须全小写，由门禁校验。

### 4.4 反证比正证重要

`Mcp.csproj` 的 `NoWarn;NU5104` 删掉后编译仍然绿 —— 一开始我以为是机制生效了。**做反证（把登记的码改成不存在的码）才发现编译也是绿的**，说明 NU5104 本来就不产生。

没有反证的「绿」不能作为证据。登记表机制最终是靠「改掉 `IDE0007` 立刻出现 88 个错误」确定真的生效。

## 5. Roslyn 发布跟踪：显式关闭，而不是关警告

`RS2000/2001/2002/2007` 全部来自 Roslyn 的 ReleaseTracking 机制：用 `AnalyzerReleases.Shipped/Unshipped.md` 记录每条规则在哪个版本上架、级别何时变更。

**该机制的前提在本仓库不成立**：分析器全部通过 `ProjectReference` 在单仓内消费，没有独立版本线，这套元数据没有消费者。

而且在漂移：迁移前 `Unshipped` 里 32 条含已不存在的规则，`Shipped` 42 条与实际 116 条不符。规则 ID 的唯一真相源是 `Verify-AnalyzerRuleIds.py`（116 条），**再维护一份人工清单必然分叉**。

处置：删除 10 个 `AnalyzerReleases.*.md`（留着才误导；按 ADR 0008 归档到 `.xxx/*.20261213.del`），在 `modules/generators/Directory.Build.props` 一处显式声明关闭，并写清理由。

**这不是「关警告掩盖问题」**：关警告是让提示消失但行为不变；这里是删除不适用的机制，并记录为什么不适用。

## 6. 结果

> ⚠️ 本节最后一条的「全量」当时指的是 `build/sln/JoinCode.slnx` 一个解决方案，**不是全仓**。
> 这个错误定义让 CI 抓到一次假绿，详见 §8。以下数字以 §8.4 为准。

- **项目级 `NoWarn`：118 → 0**（csproj 里一个都没有）
- **登记表：11 条**，其中 9 条结构性接受、2 条欠账（附偿还路径）
  - 结构性：Structura 的 SIMD 风格、3 个 IO 工具的 `JCC9001`、分析器测试宿主的 `RS1038/1041`、Mock 服务器、E2E 测试、IO 层自测、Engine 入口、CLI 入口
  - 欠账：`NativeTui.Host` 的 `CS0436`（生成器类型命名冲突）、`CLI` 的命令实现未下沉
- **CLI 的 `NoWarn` 从 4 条变 1 条**：`CS8604/CS1573/CS1587` 是真问题，已修
- 门禁：`Verify-NoWarnCentralized.py`（散落检测 + 僵尸条目 + restore 码 + 重复前缀）
- 全量 `-t:Rebuild` **0 警告 0 错误**，分析器测试 **333/333**

## 7. 后果

**好处**

- 「仓库关了哪些警告」变成一个问题、一个文件、16 条答案。
- 新增项目不需要再想起写 `NoWarn` —— 需要豁免就去登记表，门禁会提醒。
- 僵尸豁免不可能再积累：门禁检查条目指向的路径是否存在。
- 归零实验顺带修掉 8 类真实缺陷（见 §3.3）与 22 处可空性缺陷（见 §8.2），这些在豁免存在时永远不可见。

**代价**

- 每次构建多一次 props 导入（可忽略）。
- 登记表用 `Condition` 前缀匹配，路径写错会静默失效 —— 靠门禁的「路径必须存在」兜住。
- 6 条欠账仍是欠账：`CS0436` 需改生成器命名、CLI 需把命令实现下沉、GUI 测试的 365 处 `xUnit1051`、`web_host/` 目录待拆。
- 「全量验证」的成本从 1 个解决方案变成 23 个（本地约 5 分钟）。这是必要的代价：只构建一个解决方案时，其余工程的问题不会被任何人看见。

**不要做的事**

- 不要在 csproj 里写 `NoWarn`。门禁会失败。
- 不要把 `NU*` 码写进登记表。restore 阶段读不到，等于没写。
- 不要用 `[SuppressMessage]` 或 `#pragma` 替代登记表 —— 那是 ADR 0209 已经清掉的东西。

## 8. 追加（同日）：为什么「全量 0 警告」是假绿

§6 写下「全量 `-t:Rebuild` 0 警告 0 错误」时，这句是**错的**。CI 红了才暴露：`NativeGui.Core` 在同一份源码上报 6 个 `CS8604` + 60 个分析器错误。

**根因不是漏删豁免，而是漏验。** 我一直把 `build/sln/JoinCode.slnx` 当成「全量」，它有 226 个工程；仓库实际有 **274 个**，剩下 48 个分布在本层看不到的地方：

| 盲区 | 数量 | 为什么不在这里 |
|---|---|---|
| `modules/tools/cli_nodes/groups/**` | 13 | 工具 exe 走 `cli_node.props`，不在主 slnx |
| `modules/generators/**`（部分） | 5 | 生成器有自己的 `module.slnx` |
| `native_gui/**` | 4 | 走独立的 `build/sln/Gui.slnx` |
| `native_tui/**` | 10 | 走 `native_tui/native_tui.slnx`（完全遮蔽根的独立构建树） |
| 探针 / 基准 | 6 | 不参与任何解决方案 |

23 个 `.slnx` 的**并集**覆盖 268 个，只有 6 个探针/基准真的没有解决方案。也就是说「全量验证」的正确答案一直是「构建所有 `.slnx`」，而不是某一个。

这一课的分量在于：**删除豁免这个动作只在项目被编译时才有验证价值**。项目不进构建，删掉它的豁免等于把一个永不执行的断言写进配置里 —— 比留着豁免更糟，因为表格看起来很干净。

### 8.1 门禁：把「有没有工程从不被编译」变成可失败的断言

新增 `Verify-BuildCoverage.py`，断言 274 个工程全部属于某个 `.slnx`，或显式出现在 `NO_BUILD_COVERAGE` 白名单（每条必须写理由，路径必须存在，且不得与 `.slnx` 重复声明）。同时反向检查 `.slnx` 指向的工程是否存在，防止路径漂移后静默失效。

反证：从白名单移除一项 → 立刻 FAIL；塞入僵尸路径 → 立刻 FAIL。

### 8.2 第二种逃逸口：`TreatWarningsAsErrors=false`

补验盲区时又发现 **8 处** `TreatWarningsAsErrors=false`。它比 `NoWarn` 更彻底：`NoWarn` 只关掉指名的码，它把整个项目的编译器警告一起放过，**包括 `CS86xx` 可空性**，而从来没有人写过理由。

清理结果：**7 处是僵尸**（`ctor_scanner` / `gh` / `rg` / `onnx_embedding_verify` / `simd_vector_verify` 修完后 / `PithosDB.Core` 删掉后都是 0 错误），第 8 处 `webview_host_spike` 有真实理由（WebView2 SDK 的 `IL2104/IL3000/IL3002` 会阻断 ILC），改成 `WarningsNotAsErrors` **精确降级三个码**，而不是整体关门。

`cli_node.props` 那处的理由写的是「编译速度」——**这个理由是错的**：省开销靠的是同一文件里的四个分析器开关（`ExcludeJccAnalyzers` / `JccAnalyzers` / `EnableNETAnalyzers` / `EnforceCodeStyleInBuild`），而「警告升级为错误」是编译器内建行为，几乎不增加编译时间。关掉它只是让 22 处真实空引用静默通过。

这 22 处（`CS8601/8602/8603/8604/8619/8600`）全部修掉，修法遵循同一条原则：**让类型说实话，而不是用 `!` 压警告**。

| 模式 | 处数 | 修法 |
|---|---|---|
| `Where(x => x is not null).Select(x => x)` | 3 | `OfType<T>()` |
| `x as T` 之后直接解引用 | 3 | `if (x is not T t) continue;` |
| `Path.GetDirectoryName(p)` 传给非空参数 | 7 | 目录单列一个属性/局部变量，把不存在的 null 分支从类型里去掉 |
| `TryGet(id, out var v)` 转发字典查询 | 1 | out 参数标注 `[NotNullWhen(true)]` |
| `T r = default;` 再在循环里赋值 | 2 | 首次调用提到循环外，类型自然非空 |

门禁加了第 6 项检查：不得出现 `TreatWarningsAsErrors=false`。

### 8.3 门禁自己的两个漏洞 —— 它们都验证不出自己

**① 可以借用邻居的注释。** 「每条登记必须有理由」原本检查 `PropertyGroup` **之前 10 行**内有没有 `<!--`。于是紧邻区块标题或上一条登记的条目，可以**借用别人的注释**通过 —— 新加的 `native_gui.host` 那条就无理由过了闸。改为检查**块内**（`PropertyGroup` 与 `NoWarn` 之间），标准同时提高一档：每条必须自己写理由。

**② 在 Windows 上跑不出「大小写敏感」的 bug。** 门禁接入 CI 后第一次跑，**16 条登记全部被判成僵尸**。原因：登记表路径强制全小写（`Directory.Build.targets` 里统一 `ToLowerInvariant()`），而 `os.path.exists(小写路径)` 在 Windows/macOS 上会通过、在 Linux 上不会。

这两条合起来说明一件事：**门禁自己也必须跑在「与本地有差异」的环境里才算数**。第一版门禁在本地全绿、在 CI 全红，和 §8 开头那次假绿是同一个病 —— 本地环境的宽容会掩盖问题，无论被掩盖的是代码还是检查代码的脚本。

### 8.4 修正后的事实

- 项目级 `NoWarn`：**118 → 0**；`TreatWarningsAsErrors=false`：**8 → 0**（1 处改为精确的 `WarningsNotAsErrors`）
- 登记表：**16 条**（10 条结构性接受 + 6 条欠账）
- 构建覆盖：274 个工程，23 个 `.slnx` 覆盖 268 个，白名单 6 个
- **23 个 `.slnx` 全部 0 警告 0 错误**（这才是「全量」的定义）
- 新增欠账并写明偿还路径：`NativeGui.Core.Tests` / `NativeGui.Host.Tests` 的 365 处 `xUnit1051`（测试未传 `TestContext.Current.CancellationToken`）、`NativeGui.Core` 的 `web_host/` 目录 342 文件待拆
- 顺带修掉 `modules/async_primitives/module.slnx` 的重复条目（该文件此前**整个无法解析**，即该模块从未被构建过）

### 8.5 留给下一次的

- `RunAnalyzers=false`（`PithosDB.Core`）是第三个维度：它关掉的是分析器而非编译器警告。语义上可能成立（外部引入的库），但同样没有记录理由。
- 6 个白名单工程（探针/基准）不在构建验证范围内 —— 改动它们时必须手动 `dotnet build`。这条写在门禁脚本的注释里，但没有任何机制强制。
