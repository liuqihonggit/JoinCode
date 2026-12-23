# TASK361 按 WorkBuddy 字数限制调整记忆预算并核对分层

- 状态：已完成（分层缺口另行列出）
- 日期：2026-12-24
- 范围：`modules/abstractions/abstractions_primitives_utils`、`modules/storage/vault/memdir`、`modules/cognition`、`modules/services/dream`、`modules/composition`、`modules/apps/cli`、`resources/*`、`docs/*`
- 设计依据：[ADR 0247](../adr/architecture/0247-meta-memory-fixed-budget-write-contract.md)（配套 [ADR 0248](../adr/architecture/0248-memory-wiring-unified-entry-and-switches.md)）

## 目标

用户反馈 2K 字节元记忆过少，要求按 WorkBuddy 的字数限制控制，并核对本仓是否已有 WorkBuddy 式记忆分层、如何做得更细腻。本轮把已闭环的项目常驻元记忆从 2048 UTF-8 字节改为 40,000 Unicode 字符，并把查询期相关记忆召回层的总字符预算从默认 1500 调整为 2500；同时明确未实现的全局记忆与 Dream 主题目录分层。

## WorkBuddy 预算与本仓映射

| WorkBuddy 记忆层 | WorkBuddy 预算 | 本仓现状 | 本轮处理 |
|---|---|---|---|
| 项目记忆索引与标题 | ≤ 约 40,000 字符；正文按需读 | `.jcc/MEMORY.md` 项目常驻元记忆每回合全文注入；无独立主题正文文件 | 默认上限改为 40,000 Unicode 字符（按项目记忆索引+标题预算），仍要求内容精炼 |
| 全局记忆条目 | 与 Dreaming 主题目录共享约 20,000 字符；较新启用条目优先，放不下的旧条目跳过但最新条目始终保留 | 未实现：`~/.jcc/memdir` 有条目存储与类型，但没有“全局启用条目”整层注入与共享预算 | 列为缺口，不再用 2K 冒充该层 |
| Dreaming 主题目录 | 约 2,500 字符；详细条目按需读取 | 未实现独立 topics/entries/indexes；`Dream` 直接整篇合并进 `.jcc/MEMORY.md` | 查询期相关记忆召回 `MemoryRecallMiddleware.MaxTotalChars` 默认 1500→2500 字符作为目录/摘要层过渡 |
| 项目主题正文按需读取 | 按索引命中后读取对应主题文件 | 未实现；memdir 仅有 `memory_scan` 摘要预览（240 字符） | 列为后续分层设计第一批 |

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MetaMemoryContract`：`MaxCharsParameterKey="MetaMemory.MaxChars"`、`GetMaxChars`、`CountChars`（Unicode 标量，emoji 记 1）、`TruncateToCharBudget` | 注入段 / 写工具 / 防御链 / Dream / 提取提示 | 字符口径唯一实现，移除 MaxBytes/CountBytes/TruncateToByteBudget | `MetaMemoryServiceTests` 3/3（含 emoji 字符数 5≠UTF-16 6≠UTF-8 16）；全仓编译 240 项目通过 |
| `MetaMemory.MaxChars` 默认 40000、`JCC_PARAM_META_MEMORY_MAX_CHARS`、`params-storage.yaml`、`env_catalog.yaml`、`params.md`、`env-vars.md` | 所有预算消费点与启动诊断 | 默认 40000 字符；读侧超限截断+告警，写侧超限拒绝不落盘 | 真机启动 `[META-MEMORY] master=True inject=True writeTool=True guard=True maxChars=40000`；`docs/reference` 重新生成 |
| `MemorySection` + `memory.yml`：`used_chars/max_chars/over_budget` 与 `meta_recording` 提示 | 每回合系统提示词动态段 `memory` | 注入标签与录制引导改为字符口径；仍位于 AGENTS.md 之后 | 真机 `jcc prompt --section memory`：夹具 `元记忆规则A🙂` → `used_chars="7" max_chars="40000" over_budget="false"`；`JCC_META_MEMORY=0` 回退旧 `<memory source="MEMORY.md">` 无预算头 |
| `MetaMemoryService`（`MaxChars/CharCount/PreviousCharCount`）、`MetaMemoryToolHandlers`、`WriteDefenseService`、`MemoryCommand` | `memory_meta_write`、`guard-meta-memory`、`/memory` | 写/拒/防绕过/命令文案统一字符口径 | 真机 `mcp_call memory_meta_write` 默认 6/40000 字符成功；参数覆盖 `JCC_PARAM_META_MEMORY_MAX_CHARS=6` 下 7 字符拒写 `EXIT=1`、文件未创建；`/memory` 显示 `元记忆（项目常驻，上限 40000 字符）` |
| 提取/Dream 提示词：`extract_memories.yml`、`ExtractMemoriesPromptTemplate`、`dream_consolidation.yml`、`ConsolidationPrompt`、`DreamMetaMemoryStore`、`RememberSkill` | `ExtractMemoriesCallback`、`/dream`、`remember` 技能 | 子代理/Dream 提示的占用与上限参数改为字符，超限消息为字符 | 真机 `mcp_call skill_execute remember` → `元记忆已写入：6/40000 字符（写入前 0 字符）`，下一回合注入 `used_chars="6" max_chars="40000"`；`ExtractMemoriesCallbackTests` 8/8、`DreamMetaMemoryStoreTests` + `DreamPluginTests` 13/13、`RememberSkillTests` 2/2 |
| 相关记忆召回层 `MemoryRecallMiddleware.MaxTotalChars` 默认 2500 | 查询期自动召回动态系统消息 | 总字符预算与 WorkBuddy Dreaming 主题目录 2,500 字符对齐；仍 top 5、单条 240 字符摘要 | `MemoryRecallMiddlewareTests` 12/12（新增默认值断言 2500） |
| 文档：ADR 0247/0248 同步字符口径与分层缺口 | 规范与后续开发 | 现行规则不再保留 2K 字节描述；历史 TASK359/360 保持当时记录 | 文档门禁与引用检查通过 |

## 真机二值验收表

原始输出保存在 `.xxx/memory-char-accept/logs/`；夹具在 `.xxx/memory-char-accept/`；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`。

| 行为 | 关闭/小预算侧 | 开启/默认侧 | 差异判据 |
|---|---|---|---|
| 元记忆开关（`JCC_META_MEMORY=0/1`，夹具 10 个汉字） | `EXIT=0`：`<memory source="MEMORY.md">一二三四五六七八九十</memory>`，`## 写记忆`，无预算属性 | `EXIT=0`：`<memory path=".jcc/MEMORY.md" used_chars="10" max_chars="40000" over_budget="false">`，`## 写元记忆`，`40000 字符` 指引 | 开关控制新/旧语义 |
| 默认字符口径（默认参数，夹具 `元记忆规则A🙂`） | —（旧实现按 UTF-8 为 20 字节） | `EXIT=0`：`used_chars="7" max_chars="40000" over_budget="false"` | Unicode 字符数 7，不是 20 字节/8 UTF-16 码元 |
| 读侧超限（`JCC_PARAM_META_MEMORY_MAX_CHARS=6`，夹具 10 汉字） | 默认 40000 不超限 | `EXIT=0`：`used_chars="10" max_chars="6" over_budget="true"`，正文截断为 `一二三四五六`，附 `实际 10 字符 > 上限 6 字符` 告警 | 读侧截断并显式告警 |
| 写侧预算内（`memory_meta_write {"content":"元记忆规则B"}`） | — | `EXIT=0`：`元记忆已写入：6/40000 字符（写入前 0 字符）`；文件内容 `元记忆规则B` | 默认 40,000 字符预算真机可写 |
| 写侧超限（`JCC_PARAM_META_MEMORY_MAX_CHARS=6`，提交 7 字符） | 默认 40000 下 7 字符可写（单测覆盖） | `EXIT=1`：`提交内容 7 字符，超过固定预算 6 字符（超出 1 字符）；未写入任何内容`；`.jcc/MEMORY.md` 不存在 | 写侧硬拒绝且不落盘 |
| `remember` 技能与下一回合注入 | — | `EXIT=0`：`元记忆已写入：6/40000 字符`；随后 `jcc prompt --section memory` 出现 `used_chars="6" max_chars="40000"` 与 `元记忆规则R` | 技能→写入→下一回合注入同路径闭环 |
| 启动诊断（`JCC_DEBUGLOG=1`，`jcc` + `/exit`） | — | `[META-MEMORY] ... maxChars=40000`；`[MEMORY-WIRING] ... postSamplingCallbacks=4` | 生产读取默认参数 |

## 验证记录

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目`（日志 `.xxx/logs/build/20261224-mem-chars-full.log`）。
- 单元测试：`MetaMemoryServiceTests` 3/3；`MemoryPromptGuidanceTests` 5/5；`ExtractMemoriesCallbackTests|MemoryRecallMiddlewareTests` 19/19 + `MemoryRecallMiddlewareTests` 12/12；`DreamMetaMemoryStoreTests|DreamPluginTests` 13/13；`RememberSkillTests|MemoryWiringFlagsTests` 3/3；`MemoryCommandTest` 54/54。
- 参数参考：`Sync-OrgReferenceDocs.py` 与 `Gen-UserReferenceDocs.py` 重新生成，`MetaMemory.MaxChars=40000`、`JCC_PARAM_META_MEMORY_MAX_CHARS` 已落 `docs/reference/params.md` / `env-vars.md`。
- 关闭→开启证据：`.xxx/memory-char-accept/logs/switch-off.txt`、`switch-on.txt`、`default-inject.txt`、`override-truncate.txt`、`write-ok.txt`、`write-over.txt`、`remember.txt`、`after-remember-inject.txt`、`memory-cmd.txt`、`startup-diag.txt`。

## 后续更细腻分层（未实现，另行排期）

1. **项目记忆索引 + 主题正文文件**：`.jcc/MEMORY.md` 只保留索引与一行摘要（≤ 40,000 字符），正文拆到 `.jcc/memory/topics/<topic>.md`；增加专用 `memory_topic_read` 按需读取，`ExtractMemories`/`Dream` 先更新主题文件再重建索引，写防御链同时保护主题目录。
2. **全局记忆层（20,000 字符）**：为 memdir 条目标记 `scope=global|project`、`enabled`、`updated_at`；每回合注入启用全局条目，按更新时间倒序填充，预算与 Dream 主题目录共享 20,000 字符，放不下的旧条目跳过，当轮最新条目始终保留（即使超长）。
3. **Dream 主题目录（2,500 字符）+ 按需条目读取**：独立于 `.jcc/MEMORY.md` 的 `topics/entries/indexes`，Dream 将候选先抽取到主题条目，再生成主题目录注入；查询期先看目录，命中后用 `memory_topic_read` 读详情，而不是把全文直接合并进项目元记忆。
4. **稳定的记忆快照**：同一会话内只有内容哈希变化、恢复会话或上下文压缩后才刷新动态记忆段，进一步降低重复注入成本；需要先完成前 1–3 项再评估。

## 已知限制

- 40,000 字符预算的默认超限写拒绝只在单元测试用 40,001 字符验证；Windows 命令行参数上限约 32,767 字符，真机通过参数覆盖到 6 字符验证同一拒绝分支，默认 40,000 通过启动诊断与注入头真机验证。
- 全局记忆 20,000 字符层与 Dream 主题目录 2,500 字符层尚未实现；当前 2,500 仅作为查询召回注入预算。