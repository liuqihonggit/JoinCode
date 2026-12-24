# 0251. 记忆时效统一提示（mtime 口径）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：ADR 0249 的项目记忆索引与主题文件不在 `MemoryFreshnessNote.IsMemoryFile` 覆盖范围内，每回合注入与查询期自动召回均未接入时效提示；既有提示为英文且仅说"可能过时"，未明示"记忆只是线索，不是现状和法律；陈旧记忆可能影响当前工作"，AI 可能把历史结论当作现行规则执行。
> 触发条件：实现或修改元记忆索引/主题、memdir、用户记忆与规则文件的读取注入、文件读取工具输出、查询期自动召回、`MemoryFreshness` 开关族与 `MemoryFreshness.MinAgeDays` 参数时适用。
> 有效期：2027-12-24（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0247](0247-meta-memory-fixed-budget-write-contract.md) · [ADR 0248](0248-memory-wiring-unified-entry-and-switches.md) · [ADR 0249](0249-project-memory-index-topic-layers.md)

- 状态：accepted（2026-12-25）
- 日期：2026-12-25
- 决策者：项目负责人

## 1. 决策

### D1 时间来源：记忆文件 mtime（写入即刷新）

- 时间真相为记忆文件的最后写入时间（mtime，UTC 毫秒）；任何写入口（元记忆写入、主题写入、文件写入工具）保存文件后即自然刷新，无需额外时间账本或登记步骤。
- 分钟级精度足够支撑"这份记忆已过多少天"的感知目标；已知边界为**文件粒度**（同一文件内追加新条目会刷新整份文件的 mtime）与**跨机复制/同步可能重置 mtime**。接受该边界，因为提示的目标是让 AI 把记忆当线索并核验现状，而非提供审计级写入时间证明。

### D2 天数计算与统一提示词

- 天数复用 `MemoryFreshnessNote.MemoryAgeDays`，按 mtime 与当前 UTC 时间之差向下取整，未来时间夹为 0。
- 提示阈值由参数 `MemoryFreshness.MinAgeDays`（默认 1，即 `days > 1` 才提示）控制，沿用 ≤1 天视为新鲜、不反复抖动的既有口径。
- 统一中文提示词（`MemoryFreshnessNote` 为唯一文案来源，注入链与文件读取链共用；`memory.yml` 的 `when_to_access` / `trusting_recall` 同步强化定性约束）：

```
<system-reminder>[记忆时效提醒] 这份记忆记录于 {{mtime_date}}，距今已过 {{age_days}} 天。记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。请以当前代码、配置、git 记录与实测为准核验后再据此行动，并按需更新或归档该记忆。</system-reminder>
```

### D3 全部记忆读取路径统一接入

- `MemoryFreshnessNote.IsMemoryFile` 扩展覆盖：项目 `.jcc/MEMORY.md`、`.jcc/memory/**`、`.jcc/rules/**`、用户 `~/.jcc/memories/**`、`~/.jcc/rules/**`、`~/.jcc/memdir/**`。
- 文件读取工具：读取命中记忆路径时按 mtime 计算天数并附 D2 提示。
- 每回合注入：`MemorySection` 加载索引或扁平元记忆时按对应文件 mtime 计算天数，在记忆块后附 D2 提示；主题正文按需读取时走文件读取工具同一链路。
- 查询期自动召回：`MemoryRecallMiddleware.Format` 把 `MemoryFreshnessNote.RecallNoticeText()`（"历史检索线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作"）并入召回块表头行，受同一开关族控制，不新增行且表头计入 `MaxTotalChars` 预算。召回条目来自内存索引、无可靠单条写入时间，故只给定性提醒，不逐条标天数。

### D4 开关、参数与启动诊断

| 开关 | 父级 | 环境变量 | 默认 | fail_safe | 语义 |
|---|---|---|---|---|---|
| `MemoryFreshness` | — | `JCC_MEMORY_FRESHNESS` | `true` | `true` | 总开关；关闭回退改造前无时效提示语义 |
| `MemoryFreshnessPromptNotice` | `MemoryFreshness` | `JCC_MEMORY_FRESHNESS_PROMPT_NOTICE` | `true` | `true` | 启用统一中文提示；关闭回退既有英文提示 |

参数 `MemoryFreshness.MinAgeDays`（int，默认 `1`，环境变量 `JCC_PARAM_MEMORY_FRESHNESS_MIN_AGE_DAYS`，登记于 `params-storage.yaml`）。启动诊断追加 `[MEMORY-FRESHNESS] master=... promptNotice=... minAgeDays=...`。

### D5 验收

- 关→开二值真机对比：`MemoryFreshness`、`MemoryFreshnessPromptNotice` 各执行一次同一输入关闭→开启，覆盖每回合注入、文件读取与自动召回链路；证据记入 TASK363。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`。

## 2. 替代方案与否决理由

- 独立 JSON 时间账本 `timestamps.json` +「首次登记为准」：需三处写入口登记、两个子开关与损坏回退逻辑；且钉死首次写入时间会让**已实质重写的记忆继续顶着旧日期报陈旧**，制造误报，与"感知现状"的目标相悖。用户诉求是写入自动更新时间并让 AI 感知天数，mtime 已满足，否决。
- 在每篇主题 frontmatter 单独写 `recorded_at`：索引与扁平元记忆无 frontmatter，且需逐文件解析，无法统一覆盖 memdir 与用户规则，否决。
- 只改提示词文案不改覆盖面：ADR 0249 新增的 `.jcc/memory/**` 与每回合注入链仍无时效提示，否决。
