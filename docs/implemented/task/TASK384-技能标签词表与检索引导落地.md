# TASK384 — 技能标签词表与检索引导落地

<!-- TASK-STATUS
status: completed
evidence: SkillTagVocabulary 聚合词表与 AND 过滤；/skills --tags 词表、--tag 筛选、未知标签建议置顶；搜索键并入标签；info 附按标签查找；skill-creator 先查后写引导；子开关 SkillTagDiscovery 关→开真机二值；全量构建 0 警告 0 错误；Hands.Skills.Tests 123 通过 + SkillsCommand/SelectorFilter 37 通过；开关/环境变量/斜杠策略/文书门禁全绿
updated: 2026-12-29
-->

> 状态：completed
> 日期：2026-12-29
> 关联：[ADR 0263](../adr/architecture/0263-skill-tag-vocabulary-and-discovery-guidance.md)（标签受控词表与检索引导）、[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验）、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（多级开关 + 二值验收）、[TASK383](TASK383-技能目录与工具友好报错落地.md)（前置：内置技能与统一入口）

**这份路径从哪到哪：** 从「标签只展示不参与检索、`/skills` 搜索找不到 `excel`、AI 写标签无词表可依」走到「**标签词表由技能聚合可见 → 搜索键含标签 → `/skills --tag` 精确筛选并报错置顶 → `skill-creator` 强制先查词表再写、可复用就不造新词 → 子开关关→开二值可回退**」。

## 1. 查漏补缺清单（TASK383 之后发现的缺口）

| 缺口 | 现状（核对结果） | 本批处置 |
|---|---|---|
| 标签未参与搜索 | `SkillsCommand` 交互选择器搜索键只含 `Badge + Description` | 搜索键并入归一化标签（`BuildSearchText`） |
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
- `/skills` 空态提示 `查看写法: /skills info skill-creator`（总开关开启时）。

## 3. 落地改动

| 落点 | 改动 |
|---|---|
| `SkillTagVocabulary.cs`（新，L0 模型层） | `Normalize` / `NormalizeTags` 归一化（trim、小写、去空、去重）；`Build` 聚合词表（计数降序 → 字母序，含技能名）；`Filter` 多标签 AND；`Suggest` 复用 `SkillNameSuggester`；`BuildSearchText` 生成搜索键（徽章 + 描述 + 标签） |
| `SkillMarkdownParser.cs` | 新增 `ParseTags`：`tags` 按逗号/空白切分后归一化；`tags` 仍可选、不写加载错误；`allowed_tools` 解析不变 |
| `SkillsCommand.cs` | 开态：`--tags` 列词表、`--tag <标签>` 筛选（可重复为 AND）、参数缺失/未知参数/未知标签/无交集均报错置顶；`info` 标签行附按标签查找；交互选择器搜索键改为 `SearchText()`（开关开才含标签）；空态补 `skill-creator` 指引；关态保持 TASK383 行为 |
| `resources/skills/skill-creator/SKILL.md` | 新增「先查标签词表（写 `tags` 前必须执行）」五步；字段表 `tags` 行改为「从词表复用，先查后写」；完成后自检新增 `--tag` 校验 |
| `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `env_catalog.yaml` | 新增子开关 `SkillTagDiscovery`（父 `SkillCatalog`） |
| `SkillCatalogTests.cs` / `SkillsCommandTest.cs` | 新增 10 项：词表聚合/排序、AND 过滤、建议、搜索文本、tags 解析归一化、skill-creator 引导正文；`--tags`、`--tag`、多标签、未知标签置顶、缺参、无交集、info 提示、子开关关态两项、搜索键命中 |

## 4. 开关

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `SkillTagDiscovery` | `JCC_SKILL_TAG_DISCOVERY` | 子（父 `SkillCatalog`） | `true` | `true` | 开：词表、`--tag`/`--tags`、搜索键含标签、按标签查找提示；关：回退 TASK383 行为（不识别 `--tags`/`--tag`，按未知操作报错；搜索键不含标签；info 不加按标签查找行） |

## 5. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `SkillTagVocabulary` 词表聚合、归一化与过滤 | `/skills --tags`、搜索键、`--tag` | ✅ | ✅ 单测 `SkillTagVocabulary_Build_OrdersByCountThenTagAndListsSkillNames` / `Filter_RequiresAllTagsAndIgnoresCase` / `Suggest_ReturnsClosestTag` / `BuildSearchText_IncludesBadgeDescriptionAndTags`；解析归一化单测 `MarkdownParser_Tags_AreNormalizedDeduplicatedAndLowercase`；真机 `--tags` 词表（`office (6)`、`meta (2)` 等，§6.1） |
| `/skills --tags` 列出词表与计数 | `SkillsCommand` 非交互/交互 | ✅ | ✅ 真机 `jcc slash_call "/skills --tags"` 输出 `=== 技能标签 ===`、计数与技能名、`使用 /skills --tag <标签> 按标签筛选`（§6.1）；单测 `Execute_Tags_ListsVocabularyWithCounts` |
| `/skills --tag <标签>` 过滤、未知标签建议、无命中提示 | `SkillsCommand` 非交互/交互 | ✅ | ✅ 真机 `--tag office` → 6 条；`--tag office --tag pdf` → `/pdf` 1 条；`--tag offic` → `未知标签: offic` + `你是不是要找: office` + 查看词表提示；`--tag` → `缺少标签名`（§6.1）；单测 6 项覆盖未知标签顺序（错误先于建议） |
| 搜索键并入标签 | `SkillsCommand` 交互选择器 `SkillEntry.SearchText` | ✅ | ✅ 单测 `SkillTagSearchKey_MatchesSelectorFilterByTag`（`BuildSearchText` 生成键后经 `SelectorFilter` 以 `excel` 命中 `xlsx`）；TTY 交互实机未验（§8） |
| `/skills info` 按标签查找提示 | `WriteSkillTags` → `WriteSkillDetail` | ✅ | ✅ 真机 `/skills info docx` 显示 `标签: office, docx, word` + `按标签查找: /skills --tag office`（§6.1）；单测 `Execute_Info_ShowsTagLookupHint` |
| `skill-creator` 先查后写引导 | 内置技能正文 | ✅ | ✅ 单测 `SkillCreator_BodyGuidesTagVocabularyFirst`（含 `/skills --tags`、`/skills --tag`、`不要造同义词`）；真机 `--tags` 可见 `skill-creator` 的 `meta`/`authoring`/`skill` 标签 |
| 子开关 `SkillTagDiscovery` 关→开二值 | `SkillsCommand` / `JccFeatureFlags` | ✅ | ✅ 真机 §6.2：关态 `--tag`/`--tags` 报未知操作、info 无按标签查找；开态正常；父关回退旧 `/skills`；建议子开关关态未知标签无建议 |
| 生成物与门禁（开关目录、环境变量词典、斜杠帮助/节点、参考文档、文书） | 生成脚本与门禁 | ✅ | ✅ `generate_slash_cli_node.py` / `Gen-UserReferenceDocs.py` 刷新；`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-SlashCommandPolicies.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py` 全绿；全量构建 0 警告 0 错误 |

## 6. 真机验收记录（2026-12-29，jcc.exe Debug 构建）

隔离数据目录：`JCC_APP_DATA_FOLDER=D:/project/w1/.xxx/accept-home`；其中 `skills/good-demo/SKILL.md`（tags: demo, accept）合法、`skills/broken-demo/SKILL.md` 缺 `description`（持续用于验证加载报错仍置顶）。

### 6.1 开关开（默认，无 env 覆盖）

```text
$ jcc slash_call "/skills --tags"
⚠ 1 个技能文件无法加载（已跳过；修复后重新运行 /skills）:
  ✗ D:\project\w1\.xxx\accept-home\skills\broken-demo\SKILL.md
      - frontmatter 缺少 description（模型据此判断何时使用该技能）
  修复提示: 参考 /skills info skill-creator 的 frontmatter 要求

=== 技能标签 ===

  office (6)：docx、html、office-routing、pdf、pptx、xlsx
  meta (2)：skill-creator、skillify
  accept (1)：good-demo
  ...
  word (1)：docx
  xlsx (1)：xlsx

使用 /skills --tag <标签> 按标签筛选
```

```text
$ jcc slash_call "/skills --tag office"
...（加载报错置顶，同上）...
=== 按标签筛选: office (6) ===

    /docx - 创建、读取、编辑 Word 文档（.docx）：报告、合同、公文、说明文档。...
    /html - 生成单文件 HTML 页面、看板、报告页或可交互小工具：...
    /office-routing - 文档/表格/演示文稿/PDF/网页交付物的总入口：...
    /pdf - 读取、提取、总结 PDF 文档：...
    /pptx - 创建、读取、编辑 PowerPoint 演示文稿（.pptx）：...
    /xlsx - 创建、读取、分析、编辑 Excel（.xlsx/.csv）表格：...

使用 /skills info <skill-name> 查看详细信息
```

```text
$ jcc slash_call "/skills --tag office --tag pdf"
=== 按标签筛选: office + pdf (1) ===
    /pdf - 读取、提取、总结 PDF 文档：...
使用 /skills info <skill-name> 查看详细信息

$ jcc slash_call "/skills --tag offic"
未知标签: offic
你是不是要找: office
使用 /skills --tags 查看全部标签

$ jcc slash_call "/skills --tag"
缺少标签名。用法: /skills --tag <标签>
```

```text
$ jcc slash_call "/skills info docx"
名称: docx
描述: 创建、读取、编辑 Word 文档（.docx）：报告、合同、公文、说明文档。...
来源: 内置技能
标签: office, docx, word
按标签查找: /skills --tag office
允许工具: read, write, edit, bash
调用: /docx 或让模型通过 skill 工具调用

$ jcc slash_call "/skills --help"
用法: /skills [list|info <skill-name>|--tag <标签>|--tags]
可用操作: list, info <skill-name>
按标签: --tag <标签> 筛选（可重复表示同时具备）、--tags 查看标签词表
```

回归：`/skills info docxx` 仍输出 `未知技能: docxx` / `你是不是要找: /docx` / `使用 /skills 查看全部可用技能`；`/skills` 仍列出 `[内置技能] (18)` 与 `[用户技能] (1)`。

### 6.2 开关关 → 开二值对比

| 输入 | 关（`JCC_SKILL_TAG_DISCOVERY=false`，父开） | 开（默认） |
|---|---|---|
| `jcc slash_call "/skills --tag office"` | `未知操作: --tag。用法: /skills [list\|info <skill-name>\|--tag <标签>\|--tags]` | `=== 按标签筛选: office (6) ===` + 6 个技能 |
| `jcc slash_call "/skills --tags"` | `未知操作: --tags。用法: ...` | 词表 + `使用 /skills --tag <标签> 按标签筛选` |
| `jcc slash_call "/skills info docx"` | `标签: office, docx, word`（无按标签查找行） | 同左 + `按标签查找: /skills --tag office` |

父开关关（`JCC_SKILL_CATALOG=false`）：
- `jcc slash_call /skills` → `当前无可用技能` + 创建技能引导（旧行为）。
- `jcc slash_call "/skills --tag office"` → `未知操作: --tag...`（不识别标签参数）。

建议子开关关（`JCC_SKILL_CATALOG_SUGGESTIONS=false`，父与标签开关均开）：
- `jcc slash_call "/skills --tag offic"` → `未知标签: offic` + `使用 /skills --tags 查看全部标签`（无「你是不是要找」）。

## 7. 自动化验证

```text
dotnet build build/sln/JoinCode.slnx -c Debug --no-restore -v quiet
→ 已成功生成。0 个警告 0 个错误

dotnet test modules/cognition/hands_skills_tests/Hands.Skills.Tests.csproj --no-build
→ 已通过! - 失败: 0，通过: 123，已跳过: 0，总计: 123

dotnet test modules/composition/composition_tests/Composition.Tests.csproj --no-build --filter "FullyQualifiedName~SkillsCommand|FullyQualifiedName~SelectorFilter"
→ 已通过! - 失败: 0，通过: 37，已跳过: 0，总计: 37

Verify-FeatureFlagCatalog.py → [OK] 开关目录通过：90 开关（多级 68 / 单级存量基线 22）/ 6 阈值 / 1210 参数 / 99 TUI 参数（分域 16 文件）
Verify-EnvCatalog.py → [OK] 环境变量词典通过：190 项（用户 146 / 诊断 21 / 内部 17 / 测试 6）
Verify-SlashCommandPolicies.py → [OK] 斜杠命令对账通过: 97 个命令 / 103 个参数，help/node/策略与源码一致
Verify-DocMetadata.py → 文书三要素门禁通过
Verify-JccaRegulation.py → JCC-A 条例门禁通过
```

## 8. 未验证路径及原因

- 交互式 TTY 下选择器按标签搜索（输入 `excel` 过滤出 `xlsx` 并选中看详情、`/skills --tag office` 的选择器选中路径）：当前终端为非交互自动化环境（`TestEnvironmentDetector.IsNonInteractive`），选择器直接返回取消；同一搜索键由 `SkillTagVocabulary.BuildSearchText` 生成并经 `SelectorFilter` 单测命中，`WriteSkillDetail` 与非交互路径共用，已由 `/skills info docx` 真机覆盖。
- 子命令 `--tag` 的重复标签与第三个标签组合（仅验证两个标签 AND）：逻辑同一 `TryParseTagArgs` 循环，单测覆盖两个标签；三个及以上复用同一路径未单独真机跑。

## 9. 设计取舍

- 词表从已加载技能聚合而非独立 YAML：单一来源，新增标签随技能文件自动进入词表，不产生双档。
- 标签是写入期元数据，不是运行时模型分类：读侧零模型调用，结果确定、可复核。
- 允许新标签但不强制拦截：标签是发现辅助，不是安全门槛；用词表可见与写作步骤约束收敛，不阻塞技能创作。
- tags 解析按逗号与空白切分并统一小写去重：兼容 `tags: office docx` 这类漏逗号写法，也让 `--tag` 与搜索不区分大小写；解析不因标签问题产生加载错误。
- 分页不做：当前规模不足 30，避免翻页状态提高交互成本。
