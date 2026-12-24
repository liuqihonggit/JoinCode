# TASK363 记忆时间账本与统一时效提示落地

- 状态：已完成
- 日期：2026-12-24
- 范围：`modules/abstractions`、`modules/cognition`、`modules/apps/cli`、`resources/*`、`test/unit/infra.tests`、`docs/*`
- 设计依据：[ADR 0251](../adr/architecture/0251-memory-time-ledger-and-freshness-notice.md)

## 目标

把记忆写入时间从文件 mtime 升级为显式 JSON 账本，统一所有记忆读取路径的天数计算与中文时效提示，明确「记忆只是线索，不是现状和法律；陈旧记忆可能影响当前工作」，并通过多级开关关→开二值真机验收。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MemoryTimestampLedger`（`{schemaVersion, updatedAt, entries[{path, recordedAt, kind}]}` → `.jcc/memory/timestamps.json`，首次登记为准，损坏回退 mtime，AOT 源生成 JSON） | 元记忆注入、文件读取、自动召回、写入登记 | ✅ `modules/abstractions/memory/memdir/MemoryTimestampLedger.cs`；`TryRecordAsync` 幂等且只登记记忆路径 | ✅ `MemoryTimestampLedgerTests` 2/2（首次登记为准、JSON 结构、损坏回退）；真机读链账本关→开差异见下表 |
| `MemoryFreshness` 总开关 + `MemoryFreshnessJsonLedger` / `MemoryFreshnessPromptNotice` 子开关 + `MemoryFreshness.MinAgeDays`（默认 1）参数 + 启动诊断 | `flags.yaml` / `params-storage.yaml` / `JccFeatureFlag` / `JccFeatureFlags` / `SessionInitStep` | ✅ 多级父子门控；启动输出 `[MEMORY-FRESHNESS] master=... jsonLedger=... promptNotice=... minAgeDays=...` | ✅ 真机 `echo "/exit" \| JCC_DEBUGLOG=1 jcc`：关 `master=False jsonLedger=False promptNotice=False minAgeDays=1`，开 `master=True jsonLedger=True promptNotice=True minAgeDays=1`；`Verify-FeatureFlagCatalog.py` 54 开关/1184 参数通过 |
| 统一中文时效提示（已过 XX 天、线索非现状和法律、陈旧可能影响当前工作；`MemoryFreshnessNote` 唯一文案来源）+ `memory.yml` 定性约束 | `MemorySection` / `FileToolHandlers.Read` / `MemoryRecallMiddleware` / `when_to_access` / `trusting_recall` | ✅ 三条读取链统一按 `recorded_at` 算天数；召回按账本标注 `[已过 XX 天]` 且不新增行守住 2500 字符预算 | ✅ `MemoryFreshnessNoteTests` 10/10、`MemoryRecallMiddlewareTests` 13/13、`Brain.Prompts.Tests` 252/252；真机注入链与读链关→开见下表 |
| 写入口登记（主题/索引、扁平元记忆、通用文件工具）与 `IsMemoryFile` 覆盖扩展（项目 `.jcc/MEMORY.md`、`.jcc/memory/**`、`.jcc/rules/**`、用户 `~/.jcc/memories/**`、`rules/**`、`memdir/**`，排除账本本身） | `MemoryTopicFiles` / `MetaMemoryService` / `FileToolHandlers.Write` / `MemoryFreshnessNote` | ✅ 首次登记为准，非记忆路径与账本文件自动跳过 | ✅ `IsMemoryFile_ProjectMetaAndTopic_ReturnsTrue`、`IsMemoryFile_TimestampLedger_ReturnsFalse`；全仓主解决方案编译 0 警告 0 错误 |

## 真机二值验收表（关 → 开）

夹具：`.xxx/memory-freshness-accept/`（`.jcc/memory/MEMORY.md` 索引 + `topic.md` 主题，文件 mtime 为验收当日；`timestamps.json` 记 `recordedAt=2026-11-25T00:00:00Z`）；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`；原样输出保存在 `.xxx/memory-freshness-accept/logs/`。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `MemoryFreshness` 总开关 — 每回合注入（`prompt --section memory`） | `JCC_MEMORY_FRESHNESS=0`：仅输出索引 `- [旧架构决定](topic.md) - 30 天前定下的缓存策略`，无时效提示 | `JCC_MEMORY_FRESHNESS=1`：紧随索引出现 `<system-reminder>[记忆时效提醒] 这份记忆记录于 2026-11-25，距今已过 29 天。记忆只是当时写下的线索，不是现状，也不是法律或规范；陈旧记忆可能影响当前工作。请以当前代码、配置、git 记录与实测为准核验后再据此行动，并按需更新或归档该记忆。</system-reminder>` | 无提示 → 天数 + 线索非现状和法律提示 |
| `MemoryFreshness` 总开关 — 文件读取（`mcp_call read`） | `logs/read-master-off.txt`：无 `<system-reminder>` 时效块 | `logs/read-master-on.txt`：含上列完整中文提醒 | 两链同文案 |
| `MemoryFreshnessJsonLedger` JSON 账本（`mcp_call read topic.md`，mtime=今天） | `JCC_MEMORY_FRESHNESS_JSON_LEDGER=0`：`logs/read-ledger-off.txt` 无提醒（按 mtime 算 0 天） | `=1`：`logs/read-ledger-on.txt` 提示「已过 29 天」（按账本 `recordedAt`） | 直接证明时间来自 JSON 而非易失真的 mtime |
| `MemoryFreshnessPromptNotice` 中文提示词（`mcp_call read topic.md`） | `=0`：`logs/read-notice-off.txt` 输出旧英文 `This memory is 29 days old. Memories are point-in-time observations, not live state ...` | `=1`：`logs/read-notice-on.txt` 输出统一中文提醒 | 英文回退 → 中文新文案 |

## 验证记录

- 全仓主解决方案编译：`dotnet build build/sln/JoinCode.slnx --nologo -v:m` → `已成功生成。0 个警告 0 个错误`（用时 02:25.16）。
- 单元测试：`Infra.Services.Tests --filter "MemoryFreshnessNoteTests|MemoryTimestampLedgerTests"` 20/20；`Brain.Prompts.Tests` 252/252；`Brain.Context.Tests --filter MemoryRecallMiddlewareTests` 13/13（含新增账本天数标注）。
- 静态门禁（均 exit 0）：`Verify-FeatureFlagCatalog.py`（54 开关/多级 33/6 阈值/1184 参数）、`Verify-EnvCatalog.py`（168 项）、`Verify-ConstClassification.py`（362 项在册）、`Verify-PromptYamlConsistency.py`（102 yml）、`Verify-DocMetadata.py`（227 文书/225 ADR 索引）、`Verify-JccaRegulation.py`（11 章 43 条/172 项目归层/零新增洋葱违规/生产零锁/18 状态机）、`Verify-AdrNumbering.py`（246 ADR）、`Verify-TaskNumbering.py`（356 TASK）、`Sync-CatalogDocs.py --check`、`Sync-OrgReferenceDocs.py --check`（已刷新 `params.md` / `modules.md` 等 5 份参考页）。
- 受限与未验证路径：Windows PowerShell 5.1 下 `Build-AllDomains.ps1` 使用了 .NET 8+ 的 `[IO.Path]::GetRelativePath` 导致临时 slnx 生成失败；改用主解决方案 `build/sln/JoinCode.slnx` 完成 240 项目等价生产编译，相关测试项目由 `dotnet test` 全部编译运行通过。真实 LLM 端到端会话未执行（时效提示在 `jcc prompt --section memory` 与 `mcp_call read` 真机链已验证，且动态系统消息装配由 `Brain.Prompts.Tests` 覆盖）。

<!-- 🤖 Auto Decision: 记忆时间以集中 JSON 账本 `.jcc/memory/timestamps.json` 为唯一真相且首次登记为准（替代易失真的 mtime，防止触碰洗白陈旧记忆）；统一中文提示词收敛在 MemoryFreshnessNote 单一来源，MemorySection/FileToolHandlers.Read/MemoryRecallMiddleware 三条读取链共用；召回层只做条内天数标注不新增提示行以守住 2500 字符预算；配置契约/参数门槛默认 1（days>1 才提示）。验证：JoinCode.slnx 0 警告 0 错误，Infra.Services.Tests 20/20、Brain.Prompts.Tests 252/252、MemoryRecallMiddlewareTests 13/13，11 项静态门禁全过，三组开关关→开真机二值证据在 .xxx/memory-freshness-accept/logs/。 -->
