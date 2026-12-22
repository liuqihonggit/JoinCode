# 0175. D-ToT 节点本体化与提示词单一目录

> 根因：DSG055 已把 D-ToT 的图定义、追问提示词迁到 yml，但「规则在 yml、代码只做解释器」只做了一半。
> 触发条件：涉及「D-ToT 节点本体化与提示词单一目录」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）
> 🔗 **关联**: [DSG055](../../../proposed/design/DSG055-D-ToT确定性前置检查与提示词yml化设计.md)（D-ToT 与提示词 yml 化）、[0137](../data_core_selection/0137-colocation-module-isolation.md)（域内自包含）

- 状态：accepted
- 日期：2026-12-01
- 决策者：项目架构组

## 背景

DSG055 已把 D-ToT 的图定义、追问提示词迁到 yml，但「规则在 yml、代码只做解释器」只做了一半：

1. **图在 yml，执行仍在 C# 里按节点 id 分支**：`DToTStateMachine` 用 `switch (node.Id)` 执行 8 个节点，新增节点必须改 C# 并保证 id 常量与 yml 同步。
2. **用户可见文案在 C# 里拼接**：清单、回显、追问前缀由 `BuildChecklist/BuildEchoText/BuildClarifyText` 拼字符串，改一句话要改代码。
3. **启发式词表硬编码**：任务动词、代码标记、通用词、意图关键词散落在三个 C# 类里，无法检索、无法审阅。
4. **提示词元数据双写**：`resources/prompts/**/*.yml` 已是正文唯一来源，但每个模板类还挂 `[PromptTemplate(Name/Category/Description/HasParameters)]`，由源码生成器再产出一份 `PromptTemplates.GetContent(name)` 查表 —— 其实现只是 `PromptResourceLoader.Default.TryGet(name)`，纯属同名元数据与一层间接。

用户诉求：**规则与文案都应是「检索即见」的文本，C# 只保留解释器；能用一张表关联 yml 的，不要再写 C# 表达**。

## 决策

### 1. D-ToT 节点 = id + kind + handler + 事实契约 + 转移

- yml 节点新增必填 `handler` 字段；`kind` 保留为节点类别（`deterministic` / `llm_bounded` / `user_interaction`，后者表示该节点允许挂起打断用户）。
- C# 侧新增 `IDToTNodeHandler` 与 `DToTNodeHandlers` 注册表（`FrozenDictionary<handler 名, 实现>`），状态机只按 `node.Handler` 派发，删除 `switch (node.Id)`。
- 加载期校验新增规则 0：节点的 `handler` 必须已注册，否则 fail-closed。
- 新增节点默认只改 yml；只有出现**新行为**时才实现并注册一个 handler。
- 回边计数改为通用 `DToTRunState.BackEdgeCount`（同一节点第二次执行即一次回边），不再依赖具体节点 id。

### 2. 用户可见文案全部来自 `resources/dtot/texts.yml`

- 清单每行、回显头/依据/引导语、追问重试前缀与证据尾注都是 `blocks`，运行时只做 `{{参数}}` 替换（`DToTTextCatalog`）。
- C# 只决定「哪些行适用」，不再出现文案字面量。

### 3. 确定性词表全部来自 `resources/dtot/keywords.yml`

- 任务动词、代码标记、通用词、意图序号前缀、意图关键词与匹配优先级都在 yml。
- `DToTTaskSignalDetector` / `DToTIntentParser` / `DToTKeywordExtractor` 改为读词表（由 `DToTGraphCatalog` 注入），算法留在 C#。

### 4. 提示词单一目录：删除 `[PromptTemplate]` 与生成注册表

- 删除 `PromptTemplate.Generator` 生成器项目、`PromptTemplateAttribute`、`PromptTemplateCategory`、`PromptTemplateGroupAttribute` 及 12 处特性标注、5 个生成器项目引用、5 个 slnx 条目。
- 生产调用点直接用 `PromptResourceLoader.Default.GetContent(name)`（缺名即抛 `PROMPT-MISSING`，比原来的 `?? throw` 更早失败）。
- 目录元数据（name/category/description/params）只存在于 yml 的 front matter，`PromptResourceCatalog` 就是那张「name → 资源」的表。
- 一致性门禁 `Verify-PromptYamlConsistency.py` 改为只校验 yml 自身：schema、文件名=name、占位符声明、content/blocks、名称全局唯一（内嵌按文件名扁平化，重名会静默覆盖）。

### 5. MCP 提示词保持本地化 StringKey，不迁 yml（有意为之）

`mcp_workflow` 的 5 条提示词有中英双语（`LocalizerInitializer.Core.cs` 的 default/zh 两套）。`PromptResource` 一个 name 只承载一份 content，迁 yml 会丢掉英文版本，属于功能回退。因此该处保留 `L.T(StringKey)`，并在门禁里不再需要「无 yml 豁免」条目。

## 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 继续 `switch (node.Id)`，仅在 yml 加节点 | 新增节点仍要改 C#，yml 与常量双维护，正是要消除的冗余 |
| 保留 `[PromptTemplate]` 生成注册表 | 元数据与 yml front matter 双写；生成代码只是 `PromptResourceLoader` 的一层 switch 间接 |
| 文案继续在 C# 拼接 | 文案不可检索、不可由非 C# 角色审阅，违背「清单化可见」 |
| 让生成器读 yml AdditionalFiles 自动产注册表 | 生成器需要拿到 `resources/prompts` 路径与解析器，构建期耦合更重；而运行时目录已是同一张表，没必要在编译期再生成一次 |
| MCP 提示词迁 yml | 丢失中英双语 |

## 影响

- 新增 D-ToT 节点：只改 `resources/dtot/state_machine.yml`（复用既有 handler 时零 C# 改动）。
- 改文案/词表：只改 `resources/dtot/texts.yml` / `keywords.yml`，无需重编译；`JCC_DTOT_DIR` 可整目录覆盖。
- 提示词：yml 是唯一来源；`GetContent` 由目录提供，缺名立即报错。
- 删除的 API：`XxxPromptTemplates.GetContent/GetAllTemplates`（唯一生产调用点 `CodeLlmMiddleware` 已切换到目录）。
- 门禁：CI 步骤改为 `Verify-PromptYamlConsistency.py`（无 `--strict-all`）。

## 本体化边界（明确不做什么）

避免为了「万物皆节点」而过度工程，以下保持现状并记录理由：

| 对象 | 结论 | 理由 |
|------|------|------|
| `DirectionChangeGate` | 保留为策略校验器，不做节点 | 它约束的是「改图」这一动作而非图内一步；规则以异常形式落地（需要栈帧与处置建议），阈值已由 `resources/dtot/policy.yml` 提供 |
| guard hooks（命令重写/拦截链） | 保留为代码管线 | 属于安全行为实现，不存在「规则可枚举成数据」的部分，节点化只会增加间接层 |
| `DToTNodes` 常量 | 保留（仅测试引用） | 生产执行已不按 id 分支；常量只用于测试断言与快照语义 |
| `[PromptSection]` | 保留特性 | 其 `Name/IsDynamic/InjectOn/Keywords` 参与段落编排（生成器要用），不是纯文档元数据 |
| MCP `mcp_workflow` 提示词 | 保留 `L.T(StringKey)` | 中英双语，迁 yml 会丢英文版本 |

## 验证

| 项 | 结果 |
|----|------|
| `Brain.Query` 编译 | 0 警告 0 错误 |
| D-ToT 测试（状态机 / 图加载 / 探针 / 中间件） | 59 通过 |
| 提示词目录相关测试（Prompts/Hands.Skills/Dream/Clock/Mcp） | 16 通过 |
| 提示词门禁 | 78 个 yml 全部通过 |
| 目录清单门禁 | `Sync-CatalogDocs.py --check` 通过（清单与 yml 一致） |
| 架构门禁 | `-Mode Validate` PASS（JCC12002=479、JCC12003=0、JCC12011=0） |
| 真机：S3 追问挂起 | `[DTOT-S1] git=0, docs=9` → `[DTOT-S2] Partial` → `[DTOT-S3] 追问已输出` |
| 真机：PASS 清单逐条可见 | `[DTOT-ECHO] 清单已生成，信息充分=True` + 「1. 任务是否已实现过 / 2. 完成度 / 3. 用户意图」三行，`[DTOT-PASS] 放行旧链路` |
| 真机：中途插入要求 | 无法跨进程（`-r` 需要会话 transcript，而无 API Key 时首轮不进模型、不落 transcript）；由 `SupplementaryInput_*` 单测覆盖 |
| 全仓编译 | 交给 CI 16 域有序编译 |
