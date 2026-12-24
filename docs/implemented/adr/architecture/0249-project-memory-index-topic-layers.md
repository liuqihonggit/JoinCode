# 0249. 项目记忆索引与主题分层：Claude Code 主线叠加 WorkBuddy 预算优化

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：ADR 0248 为修复接线把 ExtractMemories 与注入都收敛成单一 `.jcc/MEMORY.md` 扁平全文，导致项目原本仿 Claude Code 的 `.jcc/memory/MEMORY.md` 索引 + 主题文件结构被废弃；每回合注入 40,000 字符全文挤占上下文，Dream 也只能整篇覆盖索引，无法按主题细粒度维护。
> 触发条件：实现或修改项目常驻元记忆的路径契约、索引/主题文件写入工具、每回合注入、ExtractMemories 提取、Dream 整合落盘、`remember` 技能、`/memory` 展示或 `guard-meta-memory` 写入防御时适用。
> 有效期：2027-12-24（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0247](0247-meta-memory-fixed-budget-write-contract.md) · [ADR 0248](0248-memory-wiring-unified-entry-and-switches.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 目录布局：沿用 Claude Code 的索引 + 顶格主题文件

- 项目记忆目录唯一为 `{cwd}/{AppDataFolder}/memory/`（默认 `.jcc/memory/`），与历史 `ExtractMemoriesCallback.GetMemoryDirectory()` 和 `MemoryDirectory` 配置一致，不另造第二棵 `.jcc/memory/topics/` 目录。
- **索引**：`.jcc/memory/MEMORY.md`，一行一条 `- [标题](slug.md) - 一行摘要`；每回合只注入索引，不注入主题正文；位于系统提示词 `memory` 动态段（在 `project_rules`/AGENTS.md 之后）。
- **主题正文**：`.jcc/memory/<slug>.md`，带 frontmatter（`name`/`description`/`type`/`modified`），按需由 LLM 用标准文件读取工具打开。
- **归档**：`.jcc/memory/archive/<slug>.<UTC时间戳>.md`，由 `memory_topic_archive` 移动（禁用删除）。
- **旧扁平文件兼容**：`.jcc/MEMORY.md`（ADR 0247 遗留路径）只读兜底——索引不存在时注入显示旧扁平正文并提示迁移；第一次主题写入时把旧扁平正文迁入 `.jcc/memory/legacy-core.md` 并重建索引，旧文件保留不删。

### D2 预算：WorkBuddy 优化层叠加在 Claude Code 索引上

- **硬上限** `MetaMemory.MaxChars`（默认 40,000 Unicode 字符）作用于索引全文：写入主题后重建索引，索引超限则整次写入拒绝且不落盘，返回超出字符数并提示精简索引/归档主题。
- **软提醒**（不阻断写入、注入时告警）：索引超过 `MetaMemory.SoftMaxLines`（默认 200 行）或 `MetaMemory.SoftMaxBytes`（默认 25,600 UTF-8 字节）时，注入附带精简提示；读侧超过 40,000 字符仍截断并告警。
- 全局 20,000 字符层与 Dream 主题目录 2,500 字符层作为后续优化层，不在本 ADR 一期范围。

### D3 写入口与各消费点

- 新增唯一主题写入口 `memory_topic_write(slug, title, summary, content, type?)` 与归档入口 `memory_topic_archive(slug)`；主题写入后原子重建索引（索引超限整体失败，主题也不落盘）。
- `memory_meta_write` 仅在主题开关关闭时可用；开关开启时调用会被拒绝并引导到 `memory_topic_write`，防止写入不被注入的旧扁平文件。
- `remember` 技能（主题开关开启）要求 `slug/title/summary/content`，调用 `memory_topic_write`。
- `ExtractMemoriesCallback`（主题开关开启）允许 `memory_topic_write` + `memory_topic_archive`，提示词携带当前索引与主题清单。
- Dream（主题开关开启）读取索引 + 主题正文作为输入，整合输出保存为 `dream-digest.md` 并重建索引，不再覆盖索引；索引超限同样拒绝并标记任务失败。
- 写入防御链 `guard-meta-memory` 同时拦截 `.jcc/memory/MEMORY.md`、`.jcc/memory/**/*.md`、`archive/**` 与遗留 `.jcc/MEMORY.md`。
- `/memory` 列表展示“元记忆索引（项目常驻，上限 40000 字符）”与 `.jcc/memory/` 目录，并保留自动记忆目录。

### D4 开关与回退

总开关 `MetaMemory`（默认 `true`，fail_safe `true`）下新增子开关 `MetaMemoryTopicLayers`（`JCC_META_MEMORY_TOPIC_LAYERS`，默认 `true`，fail_safe `true`）：

| 状态 | 语义 |
|---|---|
| 开（默认） | 索引 + 主题分层，所有入口写 `.jcc/memory/`，注入索引 |
| 关 | 完整回退 ADR 0247/0248 的扁平 `.jcc/MEMORY.md` 行为（`memory_meta_write`、单段注入、ExtractMemories 扁平、Dream 整篇覆盖），用于关闭→开启二值验收 |

### D5 验收

- 必须全仓编译、单测与门禁通过，并做 `MetaMemoryTopicLayers=关闭 → 开启` 同一输入真机对比：索引注入与提示词、主题写入/索引重建、超限拒写不落盘、200 行/25KB 软提醒、`remember`、`ExtractMemories` 回调构建、Dream 落盘（LLM 不可用限制另行注明）、`/memory`、`guard-meta-memory` 防绕过。证据写入 TASK360 与 `.xxx/memory-topic-accept/logs/`。

## 2. 替代方案与否决理由

- 另建 `.jcc/memory/topics/` 子目录：与历史 Claude Code 式 `ExtractMemories` 的顶格 `.jcc/memory/*.md` 布局冲突，会形成两套主题目录；沿用顶格主题文件即可。
- 继续单文件扁平全文注入：实现简单但每回合挤占 40k 上下文，且 Dream 只能整篇覆盖，无法做到索引分层与按需读取。
- 索引自动拆分/自动删除旧条目：会静默丢失用户记忆；改为超限硬拒绝并把精简决定交给调用方/LLM。