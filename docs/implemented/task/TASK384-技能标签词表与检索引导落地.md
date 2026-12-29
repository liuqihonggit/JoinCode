# TASK384 — 技能标签词表与检索引导落地

<!-- TASK-STATUS
status: in_progress
evidence: 文档先行批已落地 ADR 0263 / TASK384；功能批待实现（SkillTagVocabulary、/skills --tags 与 --tag、搜索键并入标签、skill-creator 先查后写引导）
updated: 2026-12-29
-->

> 状态：in_progress
> 日期：2026-12-29
> 关联：[ADR 0263](../adr/architecture/0263-skill-tag-vocabulary-and-discovery-guidance.md)（标签受控词表与检索引导）、[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验）、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（多级开关 + 二值验收）、[TASK383](TASK383-技能目录与工具友好报错落地.md)（前置：内置技能与统一入口）

**这份路径从哪到哪：** 从「标签只展示不参与检索、`/skills` 搜索找不到 `excel`、AI 写标签无词表可依」走到「**标签词表由技能聚合可见 → 搜索键含标签 → `/skills --tag` 精确筛选并报错置顶 → `skill-creator` 强制先查词表再写、可复用就不造新词 → 子开关关→开二值可回退**」。

## 1. 查漏补缺清单（TASK383 之后发现的缺口）

| 缺口 | 现状（核对结果） | 本批处置 |
|---|---|---|
| 标签未参与搜索 | `SkillsCommand` 交互选择器搜索键只含 `Badge + Description` | 搜索键并入归一化标签（`BuildSearchKey`） |
| 无标签筛选入口 | `/skills` 只有 `list` / `info`，无 `--tag` / `--tags` | 新增 `/skills --tags` 词表、`/skills --tag <标签>` 筛选 |
| 无词表可读 | 标签散落在 7 个 `SKILL.md` 与 11 个 C# 技能定义里 | `SkillTagVocabulary` 聚合词表（计数降序），命令可见 |
| AI 无写作引导 | `skill-creator` 只写「`tags` 逗号分隔，用于分组」 | 写「先查词表 → 复用 → 新词需说明 → 克隆继承 → 保存自检」强制步骤 |
| 读侧不可发现筛选 | `/skills info` 只展示 `标签: ...` | 标签行后附 `按标签查找: /skills --tag <首个标签>` |
| 标签不规范化 | `ParseList` 原样保留，大小写/重复值会进模型 | 解析期 trim、小写、去空、去重；不记加载错误 |
| TASK383 关联链接失效 | 指向 `0201-real-user-experience.md`，实际文件为 `0201-real-user-experience-priority-and-evidence.md` | 本批顺带修正 |

## 2. 面向 AI 的引导设计（写进 `skill-creator` 的可执行步骤）

写完新技能或修改旧技能时，按顺序执行，不得跳步：

1. **先读词表**：运行 `/skills --tags`，看现有标签与使用次数。
2. **能复用就复用**：能从词表选到贴切标签就只写现有标签；已有 `office` 就不再写 `办公` / `document` / `work` 等同义词。
3. **新词必须说明**：现有词表都不贴切时才新增标签，并在回复中明确写「新增标签：X（原因：现有词表中无同义项）」。
4. **克隆继承**：基于已有技能改造时，先读原技能 `tags` 并保留，只增删确实发生变化的部分。
5. **保存后自检**：运行 `/skills --tag <刚写的标签>` 确认能筛到本技能；运行 `/skills info <name>` 确认标签行与「按标签查找」提示出现。

读侧的引导（由命令输出承担，不依赖模型记忆）：
- `/skills --tags` 末尾提示 `使用 /skills --tag <标签> 按标签筛选`。
- `/skills info <name>` 标签行后附 `按标签查找: /skills --tag <首个标签>`。
- `/skills --tag <未知标签>` 首行报错 + 相近标签建议 + `使用 /skills --tags 查看全部标签`。
- `/skills` 空态提示阅读 `skill-creator` 后再创建。

## 3. 落地改动（功能批规划）

| 落点 | 改动 |
|---|---|
| `SkillTagVocabulary.cs`（新，L0 模型层） | `Build(skills)` 聚合归一化标签并计数；`Filter(skills, tags)` 多标签 AND 过滤；标签名归一化 `Normalize` |
| `SkillMarkdownParser.cs` | `tags` 解析后归一化（trim、小写、去空、去重） |
| `SkillsCommand.cs` | 开态：识别 `--tags` / `--tag <标签>`；未知标签、无命中、缺参数走报错先浮顶；`info` 标签行附按标签查找；交互选择器搜索键含标签；关态保留 TASK383 行为 |
| `resources/skills/skill-creator/SKILL.md` | 写入「先查标签词表」强制步骤；字段表 `tags` 行改为复用词表说明；完成后自检加入 `--tag` |
| `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `env_catalog.yaml` | 新增子开关 `SkillTagDiscovery`（父 `SkillCatalog`） |
| `SkillCatalogTests.cs` / `SkillsCommandTest.cs` | 词表聚合/过滤/归一化单测；`--tags`、`--tag`、未知标签建议、信息行提示、空态、开关二值单测；`skill-creator` 正文包含引导关键词的断言 |

## 4. 开关

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `SkillTagDiscovery` | `JCC_SKILL_TAG_DISCOVERY` | 子（父 `SkillCatalog`） | `true` | `true` | 开：词表、`--tag`/`--tags`、搜索键含标签、按标签查找提示；关：回退 TASK383 行为 |

## 5. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `SkillTagVocabulary` 词表聚合与归一化 | `/skills --tags`、搜索键、`--tag` | ⬜ | ⬜ |
| `/skills --tags` 列出词表与计数 | `SkillsCommand` 非交互/交互 | ⬜ | ⬜ |
| `/skills --tag <标签>` 过滤、未知标签建议、无命中提示 | `SkillsCommand` 非交互/交互 | ⬜ | ⬜ |
| 搜索键并入标签 | `SkillsCommand` 交互选择器 | ⬜ | ⬜ |
| `/skills info` 按标签查找提示 | `WriteSkillDetail` | ⬜ | ⬜ |
| `skill-creator` 先查后写引导 | 内置技能正文 | ⬜ | ⬜ |
| 子开关 `SkillTagDiscovery` 关→开二值 | `SkillsCommand` / `JccFeatureFlags` | ⬜ | ⬜ |
| 生成物与门禁（开关目录、环境变量词典、斜杠策略、参考文档） | 生成脚本 | ⬜ | ⬜ |

## 6. 真机验收记录

待功能批补：隔离数据目录 `JCC_APP_DATA_FOLDER=D:/project/w1/.xxx/accept-home`，`JCC_SKILL_TAG_DISCOVERY=false/true` 二值对比，含 `/skills --tags`、`/skills --tag office`、`/skills --tag offic`、`/skills info docx`。

## 7. 自动化验证

待功能批补。

## 8. 未验证路径及原因

待功能批补。

## 9. 设计取舍

- 词表从已加载技能聚合而非独立 YAML：单一来源，新增标签随技能文件自动进入词表，不产生双档。
- 标签是写入期元数据，不是运行时模型分类：读侧零模型调用，结果确定、可复核。
- 允许新标签但不强制拦截：标签是发现辅助，不是安全门槛；用词表可见与写作步骤约束收敛，不阻塞技能创作。
- 分页不做：当前规模不足 30，避免翻页状态提高交互成本。
