# 0268. UTC 唯一日历口径与日期双标注

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：环境中同时存在三种日历口径——环境节日期行取本地日期、每日日志按 UTC 分桶、记忆时效的日期标签取 UTC 而天数按经过 24 小时计；跨本地午夜（如 UTC+08:00 的 00:51）时模型看到的“今天”与日志文件所在日期互相矛盾，日志写入位置只能靠猜，同一记忆也会出现“记录于某日、距今 0 天”的标签与天数自相矛盾。
> 触发条件：修改环境节日期行、每日日志文件命名与提示词、记忆时效天数计算，或新增任何按“日”分桶/比较/展示的日历日期逻辑时适用。
> 有效期：2027-12-31（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0251](0251-memory-time-ledger-and-freshness-notice.md)

- 状态：accepted（2027-01-01）
- 日期：2027-01-01
- 决策者：项目负责人

## 1. 决策

### D1 UTC 是唯一日历口径

- 一切持久化、比较、排序、分桶的“日”一律取 UTC 日历日：每日日志文件名 `daily-logs/{yyyy-MM-dd}.json`、记忆时效“记录于 yyyy-MM-dd”、时效天数差，均以 UTC 日切（00:00Z）为唯一边界。
- 时刻本身仍存 UTC 时间戳（`DateTime` UTC），不存本地墙钟。
- 理由：日期标签不依赖读取方时区；UTC 无夏令时，一天恒为 24 小时，按日聚合、配额与连续天数不漂移。

### D2 模型可见日期必须同源并双标注

- 环境节日期行同时给出 UTC 日期与本地日期及其 UTC 偏移，例如：`当前日期(UTC): 2026-12-31 | 本地日期(UTC+08:00): 2027-01-01`。
- 偏移由同一时钟的 `GetLocalNow() - GetUtcNow()` 推出，禁止直接读 `TimeZoneInfo.Local` 猜测；测试注入 FakeClock 即可复现任意时区与跨日时刻。
- 每日日志提示词标题标注 UTC：`## 今日日志 ({yyyy-MM-dd} UTC)`；条目时间 `HH:mm:ss` 同为 UTC。
- 模型决定写入分桶只引用 UTC 日期；本地日期仅用于与用户对话时对齐用户的日历日感受。

### D3 单次操作只取一次时钟

- `AssistantDailyLogService.AppendEntryAsync` 一次追加只取一次 `GetUtcNow()`，条目时间戳与分桶日期共用该值，消除跨日分裂。
- 记忆时效天数与“记录于”日期共用同一 UTC 日历日差口径：`days = max(0, UTC日期(now) - UTC日期(mtime))`，不再混用“经过 24 小时向下取整”。

### D4 开关、参数与启动诊断

| 开关 | 父级 | 环境变量 | 默认 | fail_safe | 语义 |
|---|---|---|---|---|---|
| `UtcDateLedger` | — | `JCC_UTC_DATE_LEDGER` | `true` | `true` | 总开关；关闭回退改造前口径 |
| `UtcDateLineDual` | `UtcDateLedger` | `JCC_UTC_DATE_LINE_DUAL` | `true` | `true` | 环境节日期行 UTC+本地双标注；关闭回退 `当前日期: {本地日期}` |
| `UtcDailyLogAnchor` | `UtcDateLedger` | `JCC_UTC_DAILY_LOG_ANCHOR` | `true` | `true` | 每日日志单次取时钟且标题标注 UTC；关闭回退双读时钟与无标记标题 |
| `UtcFreshnessCalendarDays` | `UtcDateLedger` | `JCC_UTC_FRESHNESS_CALENDAR_DAYS` | `true` | `true` | 记忆时效天数按 UTC 日历日差；关闭回退经过 24 小时向下取整 |

启动诊断追加 `[UTC-DATE-LEDGER] master=... dateLineDual=... dailyLogAnchor=... freshnessCalendarDays=...`。

### D5 验收与门禁

- 关→开二值：`UtcDateLedger` 关闭与开启各执行一次同一输入（FakeClock 固定在 2027-01-01 00:51:00 +08:00，即 2026-12-31 16:51:00 UTC），留存两段原样输出与逐行差异；三个子开关分别覆盖各自的消费点。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`。

## 2. 替代方案与否决理由

- 全部改用本地日期：同一份记忆在不同时区读到不同日期，跨机不一致且受夏令时影响，否决。
- 只统一存储不改注入：模型看到的“今天”与日志分桶仍可能不一致，跨日写入仍靠猜，否决。
- 日期行同时列出多个时区日期：没有唯一写入口径，模型仍要在多个日期里挑一个，否决。
- 在日志条目里额外持久化写入者本地偏移：当前消费方（日志分桶、时效天数）不需要回推本地日，多存字段无消费点，见 D1 理由，暂不引入。
