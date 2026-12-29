# TASK385 — 技能目录分页搜索与词表引导闭环落地

<!-- TASK-STATUS
status: completed
evidence: 全出口分页/搜索（/skills、选择器、--tags、skill_list、CLI skill_list）与词表截断/重复提示/常驻注入落地；子开关 SkillListingPaging 关→开同输入真机二值；隔离目录 10,000 技能规模真机首屏 31 行/5.3s、越界报错置顶；全量构建 0 警告 0 错误；Hands.Skills 129 + Composition 58 + Brain.Prompts 7 通过；开关/环境变量/斜杠/工具策略/工具节点/文书门禁全绿
updated: 2026-12-29
-->

> 状态：completed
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
| CLI `tools skill_list` | 全量枚举并打印 | 增加 `--search`/`--tag`/`--page`/`--page_size` 分页输出 |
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
| `ToolSkillCommands.cs`（CLI 节点） | `SkillListAsync` 支持 `--search`/`--tag`/`--page`/`--page_size` 分页输出；技能目录跟随 `JCC_APP_DATA_FOLDER` |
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
| `SkillPager` 统一分页 | `/skills`、`--tags`、`skill_list`、CLI `skill_list` | ✅ | ✅ 单测 + 万级真机（501 页切分） |
| `/skills` 非交互分页/搜索/组合与越界报错 | `SkillsCommand` | ✅ | ✅ 真机：默认 20 条、`--page 2`、越界首行报错、多词 AND、`--tag` 组合 |
| 交互选择器分页（`n`/`p`） | `Selector<T>` | ✅ | ✅ `SelectorPaginationTests` 3 项 + 非交互真机分页输出；真实 TTY 按键回放见 §8 |
| `--tags` 截断、分页、搜索与疑似重复提示 | `SkillsCommand`、`SkillTagVocabulary` | ✅ | ✅ 真机：截断 `… 等 6 个`、3 页词表、`offce → office` 置顶、关态全量列名 |
| 词表摘要常驻注入（系统提醒 + `skill_list`） | `ToolListingService`、`SkillToolHandlers` | ✅ | ✅ 单测：注入词表/写入指令、开关关闭不注入、签名不变不重注、`skill_list` 附词表 |
| `skill_list` / CLI `skill_list` 参数与分页 | MCP 工具处理器、CLI 节点 | ✅ | ✅ 单测 + 真机 CLI（分页/搜索/标签/未知标签/非法页大小/开关关回退） |
| 子开关 `SkillListingPaging` 关→开二值 | `SkillsCommand`、`skill_list` | ✅ | ✅ 同输入对比：`/skills --page 2`、`/skills --tags`、CLI `skill_list` |
| 万级技能规模真机验证 | 隔离数据目录 10,000 技能 | ✅ | ✅ 10,018 技能：首屏 31 行 2.7KB / 5.3s；搜索/组合/词表有界 |
| 生成物与门禁 | 开关目录/环境变量/斜杠策略/工具策略/参考文档/文书 | ✅ | ✅ 全部门禁通过（见 §7） |

## 6. 真机验收记录

环境：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（Debug 全量构建产物）；隔离目录 `.xxx/accept-home`（19 技能，含 1 个无效 `broken-demo`）与 `.xxx/accept-scale`（Python 生成 10,000 个 `scale-00001..10000/SKILL.md`，标签轮转 `bulk/office/data/web/doc` + `scale`，每 500 个含 `excel` 描述，含 2 个 `offce` 拼写标签）。以下命令前缀统一为 `JCC_APP_DATA_FOLDER=<隔离目录> jcc.exe`。

### 6.1 万级规模（`accept-scale`，10018 个技能）

- `/skills`（默认页）：`exit=0 elapsed_ms=5278 lines=31 bytes=2757`
  - 输出：`[内置技能] (18)`、`[用户技能] (10000)`（仅列本页 2 条）→ 页脚 `第 1/501 页（共 10018 条，每页 20 条） · 下一页: /skills --page 2`
- `/skills --page 2`：`第 2/501 页 ... 上一页: /skills --page 1 · 下一页: /skills --page 3`，本页从 `scale-00003` 起。
- `/skills --page 9999`：仅 2 行，首行 `页码超出范围: 9999（共 501 页，共 10018 个技能，每页 20 条）`；次行 `有效页码: 1-501；使用 /skills --page 1 查看第一页`。
- `/skills --search excel`：`=== 搜索「excel」 (21) ===`，20 条/页，页脚 `第 1/2 页（共 21 条，每页 20 条） · 下一页: /skills --search "excel" --page 2`。
- `/skills --search 批量 excel`：AND 语义命中 20 条（内置 `/xlsx` 无「批量」被排除）。
- `/skills --tag office --search 批量 --page 2`：`=== 按标签筛选: office + 搜索「批量」 (2000) ===`，`第 2/100 页（共 2000 条，每页 20 条）`，页脚推荐命令保留 `--tag` 与 `--search "批量"`。
- `/skills --tags`：先输出 `⚠ 疑似重复标签（建议合并，保留使用次数多者）:` → `offce (2) → office：拼写相近（编辑距离 1）`；随后 `=== 技能标签 ===`，`scale (10000)：scale-00001、scale-00002、scale-00003、scale-00004、scale-00005… 等 10000 个`（每标签最多 5 个名字），`第 1/3 页（共 54 个标签，每页 20 条）`；`--tags --page 2` 正常翻页。
- `/skills --tags --search off`：命中 `office` 与 `offce` 两行，重复提示仍在列表前。
- CLI `jcc tool call tools skill_list --page 2`：`Available skills (10000) · 第 2/500 页（每页 20 条）:`，24 行，含 `下一页: 传 --page 3 --page_size 20` 与 `上一页`。
- CLI `jcc tool call tools skill_list --search excel`：`Available skills (20) · 第 1/1 页（每页 20 条）:`。
- CLI `jcc tool call tools skill_list --page_size 5 --page 2`：`第 2/2000 页（每页 5 条）`，从 `scale-00006` 起。

### 6.2 开关「关 → 开」同输入二值（`accept-home`）

| 输入 | 开（`JCC_SKILL_LISTING_PAGING=true`） | 关（`JCC_SKILL_LISTING_PAGING=false`） |
|---|---|---|
| `/skills --page 2` | `页码超出范围: 2（共 1 页，共 19 个技能，每页 20 条）`（越界报错置顶） | `未知操作: --page。用法: ...`（不识别分页参数） |
| `/skills --tags` | `office (6)：docx、html、office-routing、pdf、pptx… 等 6 个` + `第 1/3 页（共 52 个标签，每页 20 条）` | `office (6)：docx、html、office-routing、pdf、pptx、xlsx`（全量列名，不分页） |
| CLI `skill_list` | `Available skills (2) · 第 1/1 页（每页 20 条）:` | `Available skills (2):` + `[demo]` 旧分组格式 |

### 6.3 其他真机路径

- `/skills`（`accept-home`，19 技能单页）：完整 19 条 + 页脚仅 `搜索: ... · 按标签: ...`（不再对单页提示翻页）。
- `/skills --search docxx`：首段加载报错后 `没有找到匹配「docxx」的技能` + `你是不是要找: /docx`。
- `/skills --tag offic`：`未知标签: offic` + `你是不是要找: office`。
- `/skills --page-size 0`：首行 `每页条数必须是 1-200 的整数: 0。用法: /skills --page-size <条数>`。
- `/skills info good-demo`：标签、按标签查找提示、允许工具与预览正常；`JCC_SKILL_CATALOG=false /skills` 回退旧空态。
- CLI `skill_list --tag nope`：本地执行错误含 `未知标签: nope。可用标签: accept、demo` 与正确写法；CLI `--page-size 999` 被策略 `Policy.Parameter` 拦截（合法参数名为 `--page_size`，与 help 一致）。
- `broken-demo` 无效技能报错持续置顶显示（回归）。

## 7. 自动化验证

- 全量构建：`dotnet build build/sln/JoinCode.slnx -c Debug --no-restore` → **0 警告 0 错误**（03:08）。
- 测试：`Hands.Skills.Tests` 129/129；`Composition.Tests`（`SkillsCommandTest` + `SelectorPaginationTests` + `SelectorFilterTests`）58/58；`Brain.Prompts.Tests`（`SkillListingGuidanceTests`）7/7。
- 门禁：`Verify-FeatureFlagCatalog.py`（91 开关）、`Verify-EnvCatalog.py`（191 项）、`Verify-SlashCommandPolicies.py`（97 命令/103 参数）、`Verify-DocMetadata.py`（244 份文书、238 ADR）、`Verify-JccaRegulation.py`、`Verify-ToolParamNames.py`（36 项抽查）、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py`（13 组三处一致）、`Verify-ToolSurface.py`、`Verify-CliNodeInheritance.py`、`Verify-PromptYamlConsistency.py`（107 yml）、`Verify-ToolExecutionMiddlewareWiring.py` 全通过。
- 生成物：`scripts/generate_slash_cli_node.py` 刷新 slash `help.txt`；`scripts/migrate_mcp_tools_to_cli_nodes.py --scan modules --category tools` 刷新 tools `help.txt`/`node.yaml`；`--index-only` 刷新 `resources/tools/tool_catalog.yaml`；`Generate-CliToolPolicies.py` 同步 `policy_trust.yaml`；重建 `jcc_tool_tools.csproj`；`Gen-UserReferenceDocs.py` 刷新 `docs/reference/env-vars.md`。

## 8. 未验证路径及原因

- 交互选择器真实 TTY 下的 `n`/`p`/序号按键回放：本机 agent 会话无可用伪终端（`winpty` 报 `stdin is not a tty`，`pywinpty`/`pexpect` 未安装），仅以 `SelectorPaginationTests` 覆盖页数/切片/翻页键解析，并真机验证非交互分页分支；真实 TTY 未做人工键盘回放。
- MCP `skill_list` 通过真实 MCP 会话调用：无已配置 MCP 客户端，参数与返回由 `SkillListingGuidanceTests` 直接调用处理器验证。
- 系统提醒词表注入在真实模型会话中的表现：由 `SkillListingGuidanceTests` 直接调用 `ToolListingService.InjectSkillListingAsync` 验证注入/不重注/开关关闭。
- `SkillService.ReloadInternalAsync` 去重：代码审查与编译验证，未单列重载耗时基准。

## 9. 设计取舍

- 分页放在展示出口而非加载层：技能总数、加载集合仍需全量可见（搜索/建议依赖），但任何输出都只呈现一页；避免为分页改变 `SkillDefinition` 缓存语义。
- 分页与标签开关分离为 `SkillListingPaging`：让「分页/搜索」可独立关态回退与二值验收，不污染标签开关语义。
- 重复标签检测保持确定性、零模型：只提示不自动改文件，合并决策可 review、可 diff。
- CLI 节点 `skill_list` 参数遵循工具策略 canonical 名 `--page_size`（与 `help.txt` 一致），`/skills` 仍用 CLI 习惯 `--page-size`；CLI 节点技能目录遵循 `JCC_APP_DATA_FOLDER` 以便隔离验收。
- 页脚不再对单页结果提示「翻页」；多页时用「上一页/下一页」带完整筛选参数的可复制命令，避免误导用户翻到必然越界的页。
