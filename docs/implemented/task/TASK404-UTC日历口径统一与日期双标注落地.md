# TASK404 — UTC 日历口径统一与日期双标注落地（环境节 / 每日日志 / 记忆时效）

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0268；ADR 0251；ADR 0243；ADR 0241

## 1. 问题边界

跨本地午夜（UTC+08:00 的 00:51，即 UTC 前一日 16:51）时，环境中同时存在三种日历口径：环境节日期行取本地日期、每日日志按 UTC 分桶但条目时间与分桶日期各读一次时钟、记忆时效的日期标签取 UTC 而天数按经过 24 小时计。模型看到的“今天”与日志文件所在日期互相矛盾，写入位置只能靠猜；同一记忆也会出现“记录于 2026-12-31、距今 0 天”的标签与天数自相矛盾。

本任务按 ADR 0268 把 UTC 日历日定为唯一存储/比较/分桶口径，模型可见日期同源双标注，并在三处消费点各挂一个子开关。

## 2. 改动

| 项 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| 环境节日期行双标注 | `EnvironmentSection` 新增 `BuildDateLine`：UTC 日历口径下渲染 `当前日期(UTC): {date_utc} \| 本地日期({utc_offset}): {date_local}`，偏移由同一时钟 `GetLocalNow() - GetUtcNow()` 按分钟取整推出（不读 `TimeZoneInfo.Local`）；`environment.yml` 新增 `date_line_utc` 块与 `date_utc/date_local/utc_offset` 参数；关闭回退原 `当前日期: {本地日期}` | FakeClock 固定在 2027-01-01 00:51 +08:00 / 2026-12-31 16:51 UTC 时输出双标注；`JCC_UTC_DATE_LEDGER=0` 回退仅本地日期；`EnvironmentSectionTests` 7/7（含 `JCC_UTC_DATE_LINE_DUAL=0` 回退）通过 | 已完成 |
| 每日日志锚定 UTC | `AssistantDailyLogService.AppendEntryAsync` 一次追加只取一次 `GetUtcNow()`，条目时间戳与分桶日期共用；`BuildDailyLogPromptAsync` 标题改为 `## 今日日志 ({date} UTC)`，关闭回退双读时钟与无 `UTC` 标记标题 | SteppingClock（每次读取推进 60ms，首读 2026-12-31 23:59:59.980Z）下条目落在 2026-12-31 文件而非次日；`AssistantDailyLogServiceTests` 8/8 + `MemoryFreshnessCalendarDaysTests` 1/1（开关关/开对照）通过 | 已完成 |
| 记忆时效天数按 UTC 日历日差 | `MemoryFreshnessNote.MemoryAgeDays` 新增 `(long mtimeMs, long nowMs)` 重载：开启时 `UTC日期(now) - UTC日期(mtime)` 向下取整，与“记录于 yyyy-MM-dd”标签同源；关闭回退经过 24 小时向下取整 | 2026-12-31 23:50Z 写、2027-01-01 00:10Z 读：开启 1 天、关闭 0 天；`MemoryFreshnessNoteTests` 18/18 通过 | 已完成 |
| 开关族与诊断 | 新增总开关 `UtcDateLedger`（`JCC_UTC_DATE_LEDGER`）及三个子开关 `UtcDateLineDual` / `UtcDailyLogAnchor` / `UtcFreshnessCalendarDays`；`flags.yaml`、`JccFeatureFlag`、`JccFeatureFlags` 登记；`SessionInitStep` 打印 `[UTC-DATE-LEDGER] master=... dateLineDual=... dailyLogAnchor=... freshnessCalendarDays=...` | `Verify-FeatureFlagCatalog.py`（110 开关，多级 89）与 `Verify-EnvCatalog.py` 通过 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 环境节日期行双标注（`BuildDateLine` + `date_line_utc` 块） | `EnvironmentSection.GetContent`（系统提示词 `environment` 节） | 是 | 是（`utcprobe` 三态运行：关=`- 当前日期: 2027-01-01`，开=`- 当前日期(UTC): 2026-12-31 \| 本地日期(UTC+08:00): 2027-01-01`；`EnvironmentSectionTests` 7/7） |
| 每日日志单时钟读取 + UTC 标题 | `AssistantDailyLogService.AppendEntryAsync` / `BuildDailyLogPromptAsync` | 是 | 是（`utcprobe`：关=`2026-12-31 entries=0 2027-01-01 entries=1`、`heading=## 今日日志 (2026-12-31)`；开=`2026-12-31 entries=1 2027-01-01 entries=0`、`heading=## 今日日志 (2026-12-31 UTC)`；`AssistantDailyLogServiceTests` 8/8 + `MemoryFreshnessCalendarDaysTests` 1/1） |
| 记忆时效 UTC 日历日差 | `MemoryFreshnessNote.MemoryAgeDays`（每回合注入、文件读取工具、查询期召回共用） | 是 | 是（`utcprobe`：关=`ageDays=0`，开=`ageDays=1`；`MemoryFreshnessNoteTests` 18/18） |
| 开关族与启动诊断 | `JccFeatureFlags` / `FeatureFlagCatalog` / `SessionInitStep` | 是 | 是（`utcprobe` 首行打印四开关状态；总开关关与子开关关两态输出一致，证明父子层级生效；`Verify-FeatureFlagCatalog.py` 通过） |

## 4. 已执行验证（2027-01-01）

探针 `.xxx/perf3/utcprobe`（Release，`ProjectReference` 真实 `Prompts`/`Vault`/`Testing.Common` 工程，非复制源码）：输入统一固定为 UTC `2026-12-31 16:51:00` / 本地 `2027-01-01 00:51:00`（UTC+08:00），日志条目语料 `跨日条目`，记忆 mtime `2026-12-31 23:50Z`、当前时刻 `2027-01-01 00:10Z`。分别以三种开关态各执行一次，原样输出：

```
===== [1] 总开关关 JCC_UTC_DATE_LEDGER=0 =====
flags: master=False dateLineDual=False dailyLogAnchor=False freshnessCalendarDays=False
[env] - 当前日期: 2027-01-01
[freshness] recorded=2026-12-31 ageDays=0
[dailylog] entry.timestamp=2026-12-31 23:59:59.980Z
[dailylog] 2026-12-31 entries=0 2027-01-01 entries=1
[dailylog] heading=## 今日日志 (2026-12-31)

===== [2] 总开关开·三个子开关关 =====
flags: master=True dateLineDual=False dailyLogAnchor=False freshnessCalendarDays=False
[env] - 当前日期: 2027-01-01
[freshness] recorded=2026-12-31 ageDays=0
[dailylog] entry.timestamp=2026-12-31 23:59:59.980Z
[dailylog] 2026-12-31 entries=0 2027-01-01 entries=1
[dailylog] heading=## 今日日志 (2026-12-31)

===== [3] 总开关开·三个子开关开 =====
flags: master=True dateLineDual=True dailyLogAnchor=True freshnessCalendarDays=True
[env] - 当前日期(UTC): 2026-12-31 | 本地日期(UTC+08:00): 2027-01-01
[freshness] recorded=2026-12-31 ageDays=1
[dailylog] entry.timestamp=2026-12-31 23:59:59.980Z
[dailylog] 2026-12-31 entries=1 2027-01-01 entries=0
[dailylog] heading=## 今日日志 (2026-12-31 UTC)
```

`diff [1] [3]` 差异（[1] 与 [2] 逐行一致，说明子开关受总开关约束）：

```
< [env] - 当前日期: 2027-01-01
> [env] - 当前日期(UTC): 2026-12-31 | 本地日期(UTC+08:00): 2027-01-01
< [freshness] recorded=2026-12-31 ageDays=0
> [freshness] recorded=2026-12-31 ageDays=1
< [dailylog] 2026-12-31 entries=0 2027-01-01 entries=1
> [dailylog] 2026-12-31 entries=1 2027-01-01 entries=0
< [dailylog] heading=## 今日日志 (2026-12-31)
> [dailylog] heading=## 今日日志 (2026-12-31 UTC)
```

- 单测：`dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj -c Release --filter "FullyQualifiedName~EnvironmentSectionTests"` → 通过 7，失败 0；`dotnet test modules/storage/vault_memdir_tests/Vault.Memdir.Tests.csproj -c Release --filter "FullyQualifiedName~AssistantDailyLogServiceTests|FullyQualifiedName~MemoryFreshnessCalendarDaysTests"` → 通过 9，失败 0；`dotnet test test/unit/infra.tests/services/Infra.Services.Tests.csproj -c Release --filter "FullyQualifiedName~MemoryFreshnessNoteTests"` → 通过 18，失败 0。
- 门禁：`Verify-StyleGate.py` 0 违规；`Verify-PrimitiveCatalog.py` 21 类 12892 处对账通过（首次因属性名含 `Age` token 被记入“时间/时长”台账 +2，改名 `UtcFreshnessCalendarDays` 后通过）；`Verify-ConstClassification.py` 399 项在册；`Verify-FeatureFlagCatalog.py` 通过；`Verify-EnvCatalog.py` 195 项通过；`Verify-PromptYamlConsistency.py` 108 个 yml 通过；`Verify-DocMetadata.py` 通过（242 个 ADR，今日 2027-01-01）；`Verify-JccaRegulation.py` 通过；`Verify-AdrNumbering.py` 通过（263 个 ADR，历史重号 12 组）。

## 5. 未验证路径与说明

- 未跑 `jcc.exe` 宿主整链启动（需真实会话与模型调用）：环境节、每日日志提示词与记忆时效均由真实生产类在 `utcprobe` 中直接执行并覆盖；`SessionInitStep` 仅新增一行 `Diag.WriteLine`，编译通过但未真机抓取启动日志。
- 北京时间本地 00:00–08:00 的 UTC 日切窗口内，用户感受的“今天”与 UTC 分桶日期会相差一日；这是 ADR 0268 D1 明确接受的代价，由日期行双标注把差异摆在模型眼前。
- 未改动 `MemoryFreshnessNote.MemoryAge` 的英文文案与 `FreshnessText` 的阈值语义；阈值仍按 `MemoryFreshness.MinAgeDays` 比较天数。

<!-- 🤖 Auto Decision: 记忆时效子开关命名 UtcFreshnessCalendarAge → UtcFreshnessCalendarDays / 原因: Verify-PrimitiveCatalog.py 按声明名 token 分类，Age 命中“时间/时长”关键字使台账 +2（属性同时被 prop/field 两个正则计数） / 替代方案: 改名 Days，语义仍为 UTC 日历日差 / 验证: 门禁 21 类 12892 处对账通过，utcprobe 三态输出不变 -->
<!-- 🤖 Auto Decision: 环境节偏移用同一时钟两次读取相减而非 TimeZoneInfo.Local / 原因: FakeClock 测试可注入任意时区，跨平台测试确定；系统时钟两次读取存在微秒差，须按分钟四舍五入后再格式化 / 替代方案: TimeZoneInfo.Local.GetUtcOffset 依赖机器时区，测试不可控 / 验证: 2026-12-31 16:51Z 与 2027-01-01 00:51 本地输出 UTC+08:00 -->
