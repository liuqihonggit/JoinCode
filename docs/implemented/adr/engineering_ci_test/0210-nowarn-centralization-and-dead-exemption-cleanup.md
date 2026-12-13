# ADR 0210 — 编译期豁免归零：单一登记表，让编译器说真话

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

- **项目级 `NoWarn`：118 → 0**（csproj 里一个都没有）
- **登记表：11 条**，其中 9 条结构性接受、2 条欠账（附偿还路径）
  - 结构性：Structura 的 SIMD 风格、3 个 IO 工具的 `JCC9001`、分析器测试宿主的 `RS1038/1041`、Mock 服务器、E2E 测试、IO 层自测、Engine 入口、CLI 入口
  - 欠账：`NativeTui.Host` 的 `CS0436`（生成器类型命名冲突）、`CLI` 的命令实现未下沉
- **CLI 的 `NoWarn` 从 4 条变 1 条**：`CS8604/CS1573/CS1587` 是真问题，已修
- 门禁：`Verify-NoWarnCentralized.py`（散落检测 + 僵尸条目 + restore 码 + 重复前缀）
- 全量 `-t:Rebuild` **0 警告 0 错误**，分析器测试 **333/333**

## 7. 后果

**好处**

- 「仓库关了哪些警告」变成一个问题、一个文件、11 条答案。
- 新增项目不需要再想起写 `NoWarn` —— 需要豁免就去登记表，门禁会提醒。
- 僵尸豁免不可能再积累：门禁检查条目指向的路径是否存在。
- 归零实验顺带修掉 8 类真实缺陷（见 §3.3），这些在豁免存在时永远不可见。

**代价**

- 每次构建多一次 props 导入（可忽略）。
- 登记表用 `Condition` 前缀匹配，路径写错会静默失效 —— 靠门禁的「路径必须存在」兜住。
- 2 条欠账仍是欠账：`CS0436` 需要改生成器命名，CLI 需要把命令实现下沉。

**不要做的事**

- 不要在 csproj 里写 `NoWarn`。门禁会失败。
- 不要把 `NU*` 码写进登记表。restore 阶段读不到，等于没写。
- 不要用 `[SuppressMessage]` 或 `#pragma` 替代登记表 —— 那是 ADR 0209 已经清掉的东西。
