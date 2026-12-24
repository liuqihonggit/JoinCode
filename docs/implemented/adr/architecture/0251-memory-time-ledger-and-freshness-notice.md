# 0251. 记忆时间账本与统一时效提示

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：记忆时效提示依赖文件 mtime，复制、同步或触碰会重置时间，导致"这份记忆已过多少天"不可信；ADR 0249 的项目记忆索引与主题文件、查询期自动召回均未接入时效提示；既有提示为英文且未明示"记忆只是线索，不是现状和法律；陈旧记忆可能影响当前工作"，AI 可能把历史结论当作现行规则执行。
> 触发条件：实现或修改元记忆索引/主题、memdir、用户记忆与规则文件的读取注入、文件读取工具输出、查询期自动召回、记忆写入时间记录、`MemoryFreshness` 开关族与 `MemoryFreshness.MinAgeDays` 参数时适用。
> 有效期：2027-12-24（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0247](0247-meta-memory-fixed-budget-write-contract.md) · [ADR 0248](0248-memory-wiring-unified-entry-and-switches.md) · [ADR 0249](0249-project-memory-index-topic-layers.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 JSON 时间账本：唯一写入时间真相

- 唯一契约：`MemoryTimestampLedger`（位于 `modules/abstractions/memory/memdir/`），账本文件为 `{cwd}/{AppDataFolder}/memory/timestamps.json`，UTF-8 无 BOM 原子写，归 `guard-meta-memory` 写入防御链保护范围。
- 结构：

```json
{
  "schema_version": 1,
  "updated_at": "2026-12-24T15:55:08Z",
  "entries": [
    { "path": ".jcc/memory/MEMORY.md", "recorded_at": "2026-11-20T10:00:00Z", "kind": "index" },
    { "path": ".jcc/memory/foo.md", "recorded_at": "2026-11-20T10:00:00Z", "kind": "topic" }
  ]
}
```

- `path` 为相对工作目录的规范化路径（Windows 忽略大小写比较），`recorded_at` 为 UTC ISO-8601；`kind` 取 `index` / `topic` / `meta` / `user` / `memdir`，仅用于归类，不参与天数计算。
- **首次登记为准**：同一 `path` 已有条目时不覆盖 `recorded_at`，防止无实质变更的触碰把陈旧记忆洗白；仅显式 `force` 才允许刷新（当前无生产调用方）。
- 账本缺失、损坏或解析失败时按 fail-soft 回退文件 mtime 并记录诊断，不阻断读取；`MemoryTopicFiles` 与 `MetaMemoryService` 写入成功后、通用文件工具命中记忆路径写入成功后，均调用幂等登记。

### D2 天数计算与统一提示词

- 天数复用 `MemoryFreshnessNote.MemoryAgeDays`，按 `recorded_at`（或回退 mtime）与当前 UTC 时间之差向下取整，未来时间夹为 0。
- 提示阈值由参数 `MemoryFreshness.MinAgeDays`（默认 1，即 `days > 1` 才提示）控制，沿用 ≤1 天视为新鲜、不反复抖动的既有口径。
- 统一中文提示词（`MemoryFreshnessNote` 为唯一文案来源，三条读取链共用；`memory.yml` 既有 `when_to_access` / `trusting_recall` 保留）：

```
<system-reminder>[记忆时效提醒] 这份记忆记录于 {{recorded_date}}，距今已过 {{age_days}} 天。记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。请以当前代码、配置、git 记录与实测为准核验后再据此行动，并按需更新或归档该记忆。</system-reminder>
```

### D3 全部记忆读取路径统一接入

- `MemoryFreshnessNote.IsMemoryFile` 扩展覆盖：项目 `.jcc/MEMORY.md`、`.jcc/memory/**/*.md`、`.jcc/rules/**`、用户 `~/.jcc/memories/**`、`~/.jcc/rules/**`、`~/.jcc/memdir/**`；账本本身不视为记忆正文。
- 文件读取工具：读取命中记忆路径时，先查 JSON 账本取 `recorded_at`，再计算天数并附 D2 提示。
- 每回合注入：`MemorySection` 加载索引或扁平元记忆时查账本计算天数，在 `<memory_index>` / `<memory>` 块后附 D2 提示；主题正文按需读取时走文件读取工具同一链路。
- 查询期自动召回：`MemoryRecallMiddleware` 对能按 `Source` 匹配账本的命中条目标注 `[已过 XX 天]`，不新增提示行以守住召回预算；"历史线索、非现状和法律"的定性约束常驻 `memory.yml` 的 `when_to_access` / `trusting_recall`，覆盖全部读取路径。天数来自稳定 JSON 而非 mtime，消除 TASK127 §4 记录的抖动根因。

### D4 多级开关、参数与启动诊断

| 开关 | 父级 | 环境变量 | 默认 | fail_safe | 语义 |
|---|---|---|---|---|---|
| `MemoryFreshness` | — | `JCC_MEMORY_FRESHNESS` | `true` | `true` | 总开关；关闭保持改造前提示语义与 mtime 口径 |
| `MemoryFreshnessJsonLedger` | `MemoryFreshness` | `JCC_MEMORY_FRESHNESS_JSON_LEDGER` | `true` | `true` | 启用 JSON 账本读写；关闭只读 mtime |
| `MemoryFreshnessPromptNotice` | `MemoryFreshness` | `JCC_MEMORY_FRESHNESS_PROMPT_NOTICE` | `true` | `true` | 启用统一中文提示；关闭回退既有英文提示 |

参数 `MemoryFreshness.MinAgeDays`（int，默认 `1`，环境变量 `JCC_PARAM_MEMORY_FRESHNESS_MIN_AGE_DAYS`，登记于 `params-storage.yaml`）。启动诊断追加 `[MEMORY-FRESHNESS] master=... jsonLedger=... promptNotice=... minAgeDays=...`。

### D5 验收

- 关→开二值真机对比：`MemoryFreshness`、`MemoryFreshnessJsonLedger`、`MemoryFreshnessPromptNotice` 各执行一次同一输入关闭→开启，覆盖每回合注入与文件读取两条链路；证据记入 TASK363。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`。

## 2. 替代方案与否决理由

- 沿用文件 mtime：复制、同步或元数据触碰即失真，且无法表达"记忆写下于何时"，不采纳。
- 在每篇主题 frontmatter 单独写 `recorded_at`：索引与扁平元记忆无 frontmatter，且需要逐文件解析，无法统一覆盖 memdir 与用户规则；改为集中 JSON 账本，一次查询覆盖全部记忆路径。
- 每次编辑都刷新 `recorded_at`：会让频繁维护的陈旧结论始终显示"今天"，掩盖陈旧风险；改为首次登记为准。
- 只改提示词文案不改时间来源：仍无法回答"已过多少天"，不采纳。
