# TASK363 记忆时效统一提示落地

- 状态：已完成
- 日期：2026-12-25
- 范围：`modules/abstractions`、`modules/cognition`、`modules/apps/cli`、`resources/*`、`test/unit/infra.tests`、`docs/*`
- 设计依据：[ADR 0251](../adr/architecture/0251-memory-time-ledger-and-freshness-notice.md)

## 目标

以记忆文件 mtime（写入即自动刷新）为时间来源，统一所有记忆读取路径的天数计算与中文时效提示，明确「记忆只是线索，不是现状和法律；陈旧记忆可能影响当前工作」，并通过开关关→开二值真机验收。不引入独立时间账本与专用登记工具。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MemoryFreshnessNote` 统一文案与 `IsMemoryFile` 覆盖扩展（项目 `.jcc/MEMORY.md`、`.jcc/memory/**`、`.jcc/rules/**`，用户 `~/.jcc/memories/**`、`rules/**`、`memdir/**`） | `MemorySection` / `FileToolHandlers.Read` / `MemoryRecallMiddleware` | ✅ `FreshnessText` / `FreshnessNote` / `RecallNoticeText` 单一文案来源；按 mtime 算 `MemoryAgeDays`，`MinAgeDays` 默认 1（`days > 1` 才提示） | ✅ `MemoryFreshnessNoteTests` 17/17；真机注入链与读链关→开见下表 |
| `MemoryFreshness` 总开关 + `MemoryFreshnessPromptNotice` 子开关 + `MemoryFreshness.MinAgeDays` 参数 + 启动诊断 | `flags.yaml` / `params-storage.yaml` / `JccFeatureFlag` / `JccFeatureFlags` / `SessionInitStep` | ✅ 父子门控；启动输出 `[MEMORY-FRESHNESS] master=... promptNotice=... minAgeDays=...`；原 `MemoryFreshnessJsonLedger` 已撤销 | ✅ 真机 `echo "/exit" \| JCC_DEBUGLOG=1 jcc` 关 `master=False promptNotice=False minAgeDays=1`，开 `master=True promptNotice=True minAgeDays=1`；`Verify-FeatureFlagCatalog.py` 全过 |
| 每回合注入与文件读取按 mtime 附天数 + 中文提醒 | `MemorySection.BuildFreshnessNote` / `FileToolHandlers.Read.BuildReadResponseText` | ✅ 索引与主题正文用同一 `FreshnessNote(mtimeMs)` 口径；写入口保存文件即刷新 mtime，无额外登记步骤 | ✅ 真机 `prompt --section memory` 与 `mcp_call read` 关→开差异见下表 |
| 查询期自动召回定性提醒并入表头行 | `MemoryRecallMiddleware.Format` / `MemoryFreshnessNote.RecallNoticeText` | ✅ 不新增行、表头计入 `MaxTotalChars` 预算；关闭总开关时不附带 | ✅ `MemoryRecallMiddlewareTests` 13/13（含 `Format_RespectsCountAndCharBudget` 行数≤6 与 `Format_AppendsRecallFreshnessNotice`） |
| `memory.yml` 定性约束强化 | `when_to_access` / `trusting_recall` | ✅ 明示"记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作"与「已过 XX 天」核验要求 | ✅ `Verify-PromptYamlConsistency.py` 全过 |

## 真机二值验收表（关 → 开）

夹具：`.xxx/memory-freshness-accept/`（`.jcc/memory/MEMORY.md` 索引 + `topic.md` 主题，mtime 设为 `2026-11-25T00:00:00Z`，账本文件已移出夹具）；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`；原样输出保存在 `.xxx/memory-freshness-accept/logs-v2/`。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `MemoryFreshness` 总开关 — 每回合注入（`prompt --section memory`） | `JCC_MEMORY_FRESHNESS=0`：`logs-v2/inject-master-off.txt` 仅输出索引 `- [旧架构决定](topic.md) - 30 天前定下的缓存策略`，无时效提示 | `=1`：`logs-v2/inject-master-on.txt` 紧随索引出现 `<system-reminder>[记忆时效提醒] 这份记忆记录于 2026-11-25，距今已过 29 天。记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。请以当前代码、配置、git 记录与实测为准核验后再据此行动，并按需更新或归档该记忆。</system-reminder>` | 无提示 → mtime 天数 + 线索非现状和法律提示 |
| `MemoryFreshness` 总开关 — 文件读取（`mcp_call read topic.md`） | `logs-v2/read-master-off.txt`：无 `<system-reminder>` 时效块 | `logs-v2/read-master-on.txt`：含上列完整中文提醒 | 两链同文案、同天数 |
| `MemoryFreshnessPromptNotice` 中文提示词（`mcp_call read topic.md`） | `=0`：`logs-v2/read-notice-off.txt` 输出旧英文 `This memory is 29 days old. Memories are point-in-time observations, not live state ...` | `=1`：`logs-v2/read-notice-on.txt` 输出统一中文提醒 | 英文回退 → 中文新文案 |
| 写入即刷新时间（`memory_topic_write` 写入 `auto-refresh-check.md` 后读取） | `logs-v2/read-after-topic-write.txt`：刚写入（mtime=今天）无提醒，只有正文 | `logs-v2/read-after-aged.txt`：仅把同一文件 mtime 调为 `2026-11-25`，出现「已过 29 天」完整中文提醒 | 证明时间随写入自然刷新、天数来自 mtime、无需专用时间工具 |
| 启动诊断（`echo "/exit" \| JCC_DEBUGLOG=1 jcc`） | `JCC_MEMORY_FRESHNESS=0`：`[MEMORY-FRESHNESS] master=False promptNotice=False minAgeDays=1` | `=1`：`[MEMORY-FRESHNESS] master=True promptNotice=True minAgeDays=1` | 开关状态与参数可见 |

## 验证记录

- 全仓主解决方案编译：`dotnet build build/sln/JoinCode.slnx --nologo -v:m` → `已成功生成。0 个警告 0 个错误`。
- 单元测试：`Infra.Services.Tests --filter MemoryFreshnessNoteTests` 17/17；`Brain.Prompts.Tests` 252/252；`Brain.Context.Tests --filter MemoryRecallMiddlewareTests` 13/13。
- 静态门禁（均 exit 0）：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-ConstClassification.py`、`Verify-PromptYamlConsistency.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Sync-CatalogDocs.py --check`、`Sync-OrgReferenceDocs.py --check`（已刷新 `params.md` / `modules.md` 等 5 份参考页）。
- 受限与未验证路径：Windows PowerShell 5.1 下 `Build-AllDomains.ps1` 使用了 .NET 8+ 的 `[IO.Path]::GetRelativePath` 导致临时 slnx 生成失败；改用主解决方案 `build/sln/JoinCode.slnx` 完成等价生产编译，相关测试项目由 `dotnet test` 全部编译运行通过。真实 LLM 端到端会话未执行（时效提示在 `jcc prompt --section memory` 与 `mcp_call read` 真机链已验证，召回块提示由 `Brain.Context.Tests` 覆盖）。

<!-- 🤖 Auto Decision: 撤销首次登记为准的 JSON 时间账本（MemoryTimestampLedger.cs 与对应单测归档至 .xxx/），时间来源回归记忆文件 mtime——写入自然刷新、无专用登记工具，避免实质重写后仍顶旧日期制造误报；保留并硬化三条读取链的统一中文提示「已过 XX 天；线索非现状和法律；陈旧记忆可能影响当前工作」与 IsMemoryFile 覆盖扩面；召回定性提醒并入表头行不新增行，守住既有行数与 2500 字符预算。验证：JoinCode.slnx 0 警告 0 错误，单测 17/17 + 252/252 + 13/13，10 项静态门禁全过，两组开关关→开与写入刷新 mtime 的真机二值证据在 .xxx/memory-freshness-accept/logs-v2/。 -->
