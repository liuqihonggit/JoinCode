# 0263. 技能标签受控词表与检索引导

> 根因：技能标签（`tags`）只用于展示，`/skills` 的搜索键只含徽章与描述，标签不参与搜索与筛选——用户看到 `tags: office, xlsx, excel`，输入 `excel` 却搜不到 `xlsx`。同时标签若由模型在运行时现场推断，同义词会各自发明（`word` / `docx` / `office` / `文档`），结果不可复核、每次不同；而技能写作入口（`skill-creator`）没有说明「先读现有标签再写」，新标签只能靠模型自由发挥。
> 触发条件：涉及技能 `tags` 的解析、搜索、筛选、展示；`SKILL.md` 与 `SkillDefinition.Tags` 的书写；`/skills` 列表/详情/筛选与 `skill` 工具对技能创作、未知标签与无命中的引导文案。
> 有效期：2027-12-29（到期复审；条件变化即重估）

- 状态：accepted（2026-12-29）
- 关联：[ADR 0201](0201-real-user-experience-priority-and-evidence.md) · [ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [TASK383](../../task/TASK383-技能目录与工具友好报错落地.md) · [TASK384](../../task/TASK384-技能标签词表与检索引导落地.md)

## 1. 决策

### D1 读写分离：读侧零模型，写侧先查词表

- 读、搜、筛、展示只读已加载技能的 `SkillDefinition.Tags`，全部是确定性纯函数；运行时不得调用模型推断标签、补同义词或做语义分类。
- 模型只在「写技能文件」时作为标签起草者出现，且必须先读到当前词表、优先复用现有标签，写完后固化在 `SKILL.md` 或被嵌入的技能定义里，可 review、可 diff。

### D2 词表由已加载技能聚合，不另建真源文件

新增 `SkillTagVocabulary`（`modules/abstractions/abstractions_models/models/models_code/skill/SkillTagVocabulary.cs`，L0 纯函数）从全部已加载技能聚合标签：归一化后去重并计数。词表是只读派生数据，不维护独立标签 YAML——新增标签首次写入技能即自动进入词表，不产生双源。

`/skills --tags` 输出按「计数降序 → 字母序」排列，每行含标签、使用次数与技能名，并附筛选用法提示：

```text
=== 技能标签 ===
  office (5)：docx、html、office-routing、pptx、xlsx
  ...
使用 /skills --tag <标签> 按标签筛选
```

### D3 搜索键并入标签，`/skills --tag` 精确筛选

- 交互选择器搜索键 = 徽章 + 描述 + 标签（拼接为一个字符串）：输入 `excel` 命中 `xlsx`，输入 `office` 命中全部办公技能。选择器的过滤语义仍是 `SelectorFilter` 的大小写不敏感 AND 子串匹配，不引入新匹配算法。
- `/skills --tag <标签>`：大小写不敏感精确匹配；多个标签重复传参视为 AND（`--tag office --tag pdf` 命中同时带两标签的技能）。非交互文本与交互选择器使用同一过滤结果。
- 未知标签走「报错先浮顶」：首行 `未知标签: X`，其后用 `SkillNameSuggester` 给出相近标签建议（最多 3 个），末行 `使用 /skills --tags 查看全部标签`；不静默返回空列表。
- 已知标签但无技能命中（空集合）：首行说明 `没有技能使用标签: X`，不报未知标签，给 `使用 /skills --tags 查看全部标签`。

### D4 引导是交付物的一部分：先查后写

写入与读取两侧都必须有可照做的引导，不能只存在于实现者的想法里：

1. `resources/skills/skill-creator/SKILL.md` 在 frontmatter 字段表之前给出强制步骤：运行 `/skills --tags` 读词表 → 优先复用现有标签、不造同义词 → 词表无贴切项才新增，并在回复中写明「新增标签：X（原因）」→ 克隆/改造已有技能时先保留原标签、只增删变化部分 → 保存后运行 `/skills --tag <标签>` 自检。
2. `/skills info <name>` 的标签行之后输出 `按标签查找: /skills --tag <首个标签>`，让读侧发现标签可用于筛选。
3. `/skills --tag` 未知标签、无命中与 `/skills` 空态分别给出下一步命令（查看词表、查看全部技能、阅读 `skill-creator`）；`/skills --tags` 提示筛选用法。
4. 模型侧通过读取 `skill-creator` 技能正文获得同一套步骤；不在 `skill` 工具描述里重复抄一份，避免两处漂移。

### D5 解析期规范化，但标签不是加载门槛

`SkillMarkdownParser` 解析 `tags` 时统一 trim、转小写、去空、去重，展示、词表、搜索、筛选共用归一化后的值。`tags` 仍为可选字段；缺失、空值或未知标签不写入 `SkillLoadIssue`、不阻止技能加载——标签是发现辅助，不是安全或正确性门槛。内置 C# 技能的 `Tags` 同样以同一归一化规则进入词表。

### D6 开关与回退

| key | env | 父开关 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `SkillTagDiscovery` | `JCC_SKILL_TAG_DISCOVERY` | `SkillCatalog` | `true` | `true` | 开：词表聚合、搜索键并入标签、`--tags` / `--tag` 可用、`info` 附按标签查找行。关：回退 TASK383 行为——不识别 `--tags` / `--tag`（按未知操作报错），搜索键不含标签，`info` 不加按标签查找行 |

父开关 `SkillCatalog` 关闭时子开关不生效（整体回退旧 `/skills` 行为）。二值验收按 ADR 0243 D2 对「关 → 开」同输入对比。

### D7 规模扩展：分页、搜索与词表防爆

技能规模不设上限假设（可能上万）；列表分页、关键字搜索、词表分页/技能名截断、疑似重复标签提示与 AI 常驻词表注入见 [ADR 0264](0264-skill-catalog-paging-search-and-vocabulary-guidance.md)。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 运行时让模型给技能打标签或扩展同义词 | 结果不稳定、不可复现、无法经 git diff 审阅，每次查询增加延迟与成本；同义词问题应在写入时用词表约束，而不是查询时猜 |
| 独立维护一份标签词表 YAML 作为真源 | 与技能文件里的 `tags` 双源漂移，新增标签需人肉登记；词表从已加载技能聚合即可自动跟随 |
| 只展示标签、不接入检索 | 用户看到 `excel` 却在搜索里找不到 `xlsx`，标签变成死元数据，违反工具友好 |
| 按当前规模预估、不做分页与搜索 | 用户技能规模不可预估；上万技能时展示层先刷屏、溢出上下文并变慢，见 ADR 0264 |
| 把引导只写在代码注释与 ADR 里 | 使用者与模型看不到；必须落到 `skill-creator` 正文、命令输出与报错文案中才可执行 |

## 3. 后果

- 正面：标签可检索、可筛选、可提示；词表自动跟随技能声明，无独立维护物；模型写技能有明确「先查后写」步骤；读侧全程零模型调用。
- 负面：词表质量仍取决于作者是否遵守先查后写；同义标签不被强制拦截（避免为了标签阻塞创作），只能靠 `/skills --tags` 暴露重复与 `skill-creator` 步骤提醒收敛。
- 中性：`tags` 仍为可选；`/skills` 原有 `list` / `info`、`SkillCatalog` 关态行为不变；分页与搜索规则见 [ADR 0264](0264-skill-catalog-paging-search-and-vocabulary-guidance.md)。
