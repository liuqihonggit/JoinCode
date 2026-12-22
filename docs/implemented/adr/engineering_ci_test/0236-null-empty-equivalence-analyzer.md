# ADR 0236 — null/空串同义字段的编译期守卫契约

> 根因：TASK331 全项目扫描发现三处「is null 守卫漏空串」缺陷（MicrocompactService 误计 token、ChatStreamChunkProcessor 发噪音事件、AgentWorktreeManager 丢 hook 结果）。清理后需要一个编译期拦截防止复发——土豆姐反金字塔的最底层（类型/静态分析）。
> 触发条件：涉及「null/空串同义字段的编译期守卫契约」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：implemented
- 日期：2026-12-21
- 关联：ADR 0207（引导式诊断）、ADR 0233（拦截即引导）、ADR 0235（不变量登记册）、TASK331 / TASK332

## 1. 背景

TASK331 全项目扫描发现三处「`is null` 守卫漏空串」缺陷（MicrocompactService 误计 token、ChatStreamChunkProcessor 发噪音事件、AgentWorktreeManager 丢 hook 结果）。清理后需要一个**编译期拦截**防止复发——土豆姐反金字塔的最底层（类型/静态分析）。

## 2. 决策

引入 **显式标记驱动的精确规则**，而非通用规则：

1. 新增 `NullAndEmptyEquivalentAttribute`，标记「null 与空串同义」的 string 属性。
2. 新增 Roslyn 规则 `JCC12014`：对**带该标记的属性**使用 `x is null` / `x == null` 守卫时报错，要求改用 `string.IsNullOrEmpty(x)`。
3. 严重级别直接设为 **error**（`.editorconfig`），不经过 warning 观察档——因为存量已清零，且这是语义契约而非风格偏好。

### 为什么不用通用规则

全项目 `is null` 共 **2889 处**。其中大量是 null 与空串**不同义**的合法场景：

- YAML 标量 `scalar.Value is null`：空串是合法 scalar 值，null 表示无标量节点；
- 语法树 `method.Body is null`：非 string 类型；
- `SdkStreamInputLine.Text`：解析器以 `Blank = new(null, null)` 显式约定空行=null，空串不是合法输入。

通用规则会误伤这些，把正确逻辑改坏。显式标记把判断从「分析器猜语义」变成「类型作者声明语义」——这正是土豆姐说的「规则沉到类型层」。

## 3. 三要素（ADR 0233）

- **根因**：`is null` 只挡 null；空串 `""` 穿过守卫后，要么被当作有内容处理，要么走进 `JsonDocument.Parse("")` 抛异常。
- **可执行替换**：把 `x is null` / `x == null` 改为 `string.IsNullOrEmpty(x)`；反转为「有内容」判断时用 `!string.IsNullOrEmpty(x)`。
- **豁免出口**：① **测试项目**（`ProjectType=test`）不注册本规则——测试用 `is null` 做精确断言，改成 `IsNullOrEmpty` 会弱化断言；② 若该字段 null 与空串**语义确实不同**（如需要区分「未提供」与「提供空值」），**不要打标记**——这是类型作者的声明权，不是调用方的静默权。禁止用 `#pragma` / `NoWarn` 绕过（ADR 0207/0233）。

## 4. 标记清单

| 类型 | 属性 | 依据 |
|------|------|------|
| `ApiMessage` | `Content` | TASK331：空串曾被替换成占位符并计 1 token |
| `StreamEvent` | `Content` | TASK331：空串 delta 发 `Text("")` 噪音事件 |
| `HookResult` | `Message` | TASK331：空串让 `JsonDocument.Parse("")` 抛异常中断 hook 流 |

新增标记必须同步：① 本表；② 可执行断言（ADR 0235 登记册）；③ TASK 验收记录。

## 5. 验收口径

- **正例**：三个标记属性改用 `string.IsNullOrEmpty` 后，全项目编译 0 错误。
- **反例**：在任一标记属性上注入 `is null`，编译必须报 JCC12014 且退出码非零。
- **不误伤**：未标记属性（YAML 标量 / 语法树 / `SdkStreamInputLine.Text`）上的 `is null` 保持放行。
- **引导质量**：诊断 Description 含三要素，且经 `Verify-AnalyzerGuidance.py --strict` 校验。

## 6. 后果

- 正向：空串边界从「事后扫描 + 属性测试发现」前移到「编译期硬阻断」。
- 代价：新增标记需改类型定义（跨项目），但这是一次性成本，且语义声明本就该在类型层。
- 不做：通用化到所有 string 属性；自动推断「同义性」——语义不可推断，推断即误伤。
