# TASK385 — 技能目录分页搜索与词表引导闭环落地

<!-- TASK-STATUS
status: in_progress
evidence: 待实现与验收（分页/搜索/词表引导闭环）
updated: 2026-12-29
-->

> 状态：in_progress
> 日期：2026-12-29
> 关联：[ADR 0264](../adr/architecture/0264-skill-catalog-paging-search-and-vocabulary-guidance.md)（分页搜索与词表引导）、[ADR 0263](../adr/architecture/0263-skill-tag-vocabulary-and-discovery-guidance.md)（标签受控词表）、[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验）、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（多级开关 + 二值验收）、[TASK384](TASK384-技能标签词表与检索引导落地.md)（前置）

**这份路径从哪到哪：** 从「所有技能出口按几十个技能假设全量输出、上万技能即刷屏、AI 不调用 skill-creator 就看不到词表、重复标签只显示不提示」走到「**全出口分页 + 统一搜索 + 标签词表防爆与确定性重复检测置顶 + 系统提醒/skill_list 常驻词表与写入指令 + 子开关关→开二值 + 1 万技能真机规模验证**」。

## 1. 查漏补缺清单

| 出口 / 缺口 | 现状（核对结果） | 本批处置 |
|---|---|---|
| `/skills` 非交互列表 | `WriteGroup` 全量循环，无分页无搜索 | 默认每页 20（`--page`/`--page-size` 上限 200），`--search` 全量匹配后分页，页脚带下一步命令 |
| `/skills` 交互选择器 | `Selector.PrintList` 全量渲染；按键只有数字/关键字 | 选择器支持 `pageSize` 分页与 `n`/`p` 翻页，过滤全量后回第 1 页，序号按当前页 |
| `/skills --tag` 筛选结果 | 全量输出 | 与列表共用分页/搜索/页脚；`--tag` 可与 `--search` 组合 |
| `/skills --tags` 词表 | 标签行罗列全部技能名，无分页 | 每标签最多 5 个技能名（超出 `… 等 N 个`），词表分页与 `--search` 搜索 |
| 疑似重复标签 | 只在词表并列出现，无提示 | 确定性检测（分隔符/单复数/编辑距离≤1），`--tags` 列表前输出合并建议（保留次数多者） |
| `skill_list` MCP 工具 | 无参数、全量输出、无标签词表 | 增加 `search`/`tag`/`page`/`page_size`，分页输出并附词表摘要与写入指令 |
| CLI `tools skill_list` | 全量枚举并打印 | 增加 `--search`/`--tag`/`--page`/`--page-size` 分页输出 |
| AI 最后一公里：未调用 `skill-creator` 直接写技能 | 系统提醒只有技能名/描述，无词表与写入约束 | `ToolListingService` 注入词表摘要（≤20 标签）+ 写入指令，词表变化时随增量重注 |
| 统一分页实现 | 无 | 新增 `SkillPager`（L0 纯函数）统一切片/页数/常量 |
| `SkillService.ReloadInternalAsync` | 开态下先 `LoadExternalSkillsSync` 又 `LoadExternalSkillsAsync`，外部技能重复加载 | 开态只走同步加载，关态保留旧异步路径 |
| 前端/输出规模验证 | 无上万技能数据 | 生成 10,000 个隔离技能文件做真机分页/搜索/首屏规模验收 |

## 2. 面向 AI 的引导（补上最后一公里）

- 系统提醒（`ToolListingService`）在技能清单后附带：
  - `标签词表（写技能 tags 时优先复用）：office(6)、docx(1)、…`（最多 20 个，超出标总数）
  - 固定指令：`新建或修改技能文件 SKILL.md 的 tags 时，必须优先复用上述词表标签，不要为已有标签另造同义词；词表无贴切标签时才新增，并在回复中说明原因。`
- `skill_list` 工具结果同样附上述词表摘要与指令；其错误（未知标签/页码越界/页大小非法/无匹配）首行给出错误与合法范围。
- `/skills --tags` 在重复标签时先输出 `⚠ 疑似重复标签（建议合并，保留使用次数多者）`，逐条给出保留项、冗余项与原因，不改写文件。
- `skill-creator` 已有的五步「先查词表→复用→新词说明→克隆继承→保存自检」保持不变。

## 3. 落地改动

| 落点 | 改动 |
|---|---|
| `SkillPager.cs`（新，L0） | `SkillPage<T>`、`SkillPager.Slice`、默认/最大页大小常量与页大小合法性 |
| `SkillTagVocabulary.cs` | 新增 `SkillTagMergeSuggestion` 与 `FindMergeSuggestions`；`FormatSkillNames` 截断技能名；`BuildCompactVocabulary` 词表摘要；`MatchesSearch` 统一 AND 匹配；写入指令常量 |
| `SelectorComponents.cs` | 构造参数增加 `pageSize`/`initialPage`；分页渲染、`n`/`p` 翻页、过滤回第 1 页、提示行与页信息 |
| `SkillsCommand.cs` | 统一选项解析（`--tag`/`--search`/`--page`/`--page-size`/`--tags`）；分页与搜索列表；越界报错置顶；词表分页/截断/重复提示；交互选择器分页；关态保持旧行为 |
| `SkillToolHandlers.cs` | `SkillListAsync` 增加分页与筛选参数、词表摘要与写入指令、越界/未知标签/无匹配报错 |
| `ToolListingService.cs` | 注入词表摘要与写入指令（受 `SkillTagDiscovery` 控制，词表签名变化才重注） |
| `ToolSkillCommands.cs`（CLI 节点） | `SkillListAsync` 支持 `--search`/`--tag`/`--page`/`--page-size` 分页输出 |
| `resources/tools/policies/tools.yaml` | `skill_list` 参数策略登记 `search`/`tag`/`page`/`page_size` |
| `SkillService.cs` | 重载全量时开态不再重复调用 `LoadExternalSkillsAsync` |
| `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `env_catalog.yaml` | 新增子开关 `SkillListingPaging`（父 `SkillCatalog`） |
| 测试 | `SkillCatalogTests`（分页切片、词表截断、重复检测、搜索匹配）、`SkillsCommandTest`（分页/越界/搜索/组合/词表分页与截断/重复提示/开关二值）、`SkillToolHandlers` 与 `ToolListingService` 测试、`Selector` 分页测试 |

## 4. 开关

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `SkillListingPaging` | `JCC_SKILL_LISTING_PAGING` | 子（父 `SkillCatalog`） | `true` | `true` | 开：列表/选择器/词表/`skill_list` 分页与搜索、标签名截断、重复标签提示。关：回退 TASK384 行为（全量输出、不识别分页/搜索参数、选择器不分页） |

## 5. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `SkillPager` 统一分页 | `/skills`、`--tags`、`skill_list`、CLI `skill_list` | ⏳ | ⏳ |
| `/skills` 非交互分页/搜索/组合与越界报错 | `SkillsCommand` | ⏳ | ⏳ |
| 交互选择器分页（`n`/`p`） | `Selector<T>` | ⏳ | ⏳ |
| `--tags` 截断、分页、搜索与疑似重复提示 | `SkillsCommand`、`SkillTagVocabulary` | ⏳ | ⏳ |
| 词表摘要常驻注入（系统提醒 + `skill_list`） | `ToolListingService`、`SkillToolHandlers` | ⏳ | ⏳ |
| `skill_list` / CLI `skill_list` 参数与分页 | MCP 工具处理器、CLI 节点 | ⏳ | ⏳ |
| 子开关 `SkillListingPaging` 关→开二值 | `SkillsCommand`、`skill_list` | ⏳ | ⏳ |
| 万级技能规模真机验证 | 隔离数据目录 10,000 技能 | ⏳ | ⏳ |
| 生成物与门禁 | 开关目录/环境变量/斜杠策略/工具策略/参考文档/文书 | ⏳ | ⏳ |

## 6. 真机验收记录

待填充（十万/万级技能数据生成方式、命令、真实输出、耗时）。

## 7. 自动化验证

待填充。

## 8. 未验证路径及原因

待填充。

## 9. 设计取舍

- 分页放在展示出口而非加载层：技能总数、加载集合仍需全量可见（搜索/建议依赖），但任何输出都只呈现一页；避免为分页改变 `SkillDefinition` 缓存语义。
- 分页与标签开关分离为 `SkillListingPaging`：让「分页/搜索」可独立关态回退与二值验收，不污染标签开关语义。
- 重复标签检测保持确定性、零模型：只提示不自动改文件，合并决策可 review、可 diff。
