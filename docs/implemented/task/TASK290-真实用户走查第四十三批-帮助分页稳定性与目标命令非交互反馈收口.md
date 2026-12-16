# TASK290 真实用户走查第四十三批 — 帮助分页稳定性与目标命令非交互反馈收口

- 起点：`w2 = 1bbdd901d`（TASK289 / PR #1063 已合并）。
- 方式：真实 `jcc.exe -p` 在隔离 `JCC_APP_DATA_FOLDER` 下继续走查剩余命令，重点检查跨进程命令列表、参数错误路径与长生命周期命令在一次性进程中的行为。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：真实路径复现，反馈必须与真实结果一致。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/help all 1` ~ `/help all 4`（跨进程逐页查看） | 各页命令顺序每次启动随机漂移，4 页合计 80 条里只有 75 个唯一命令：`/commit`、`/code-index`、`/config` 等重复出现，另有命令在翻页中漏掉 | P1 命令发现不可复现，修 |
| 2 | `/goal` / `/goal 优化性能`（非交互一次性运行） | 输出「GoalSpec 收集模式…LLM 将逐个询问」与「/goal 已启动 状态: 运行中」，但进程随即退出；下一条新进程执行 `/goal status` 报「当前没有活跃目标」，属于假成功 | P0 误导用户目标已运行，修 |
| 3 | `/goal --bad`（拼错/未知选项） | 不报选项错误，反而把 `--bad` 当目标提示启动后台目标，进程退出时刷出 `ObjectDisposedException` / `MetadataMiddleware` / `TranscriptMiddleware` 警告栈 | P1 错误输入触发启动与退出噪音，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `HelpCommand.CategorizeCommands` 直接沿用注册表枚举顺序，而命令注册顺序在进程间不稳定，导致分页切片漂移 | 分类内按命令名 `OrdinalIgnoreCase` 排序后再分组切片，使各页内容跨进程稳定且不重复/不遗漏 | 新增 `HelpCommandTest.Execute_All_SortsCommandsByNameWithinCategoryForStablePaging`：以相反注册顺序构造两个注册表，输出必须完全一致且 `/exit` < `/help` < `/version` |
| `GoalCommand` 启动 GoalSpec 收集前未确认是否存在交互式会话；一次性进程退出后目标无法持续运行 | `StartGoalSpecCollectionAsync` 与 `StartGoalSpecCollectionViaRegistryAsync` 在 `context.Prompt is null` 时输出「当前没有交互式会话，无法持续运行自主目标，未启动 GoalSpec 收集」与交互式终端指引，不再启动后台目标；只读 `status/list/show` 与 `pause/resume/reset/clear` 仍可执行 | 新增 `GoalCommandTest.Execute_EmptyArgs_NoInteractiveChannel_DoesNotStartGoalAndGuides`、`Execute_GoalViaRegistry_NoInteractiveChannel_DoesNotStart`；测试 Arrange 默认提供交互式 `Prompt` / `ReadPassword` 回调，贴近真实交互宿主 |
| `ParsePositionIndependentOptions` 把任何未识别 token 都拼进目标文本，`--bad` 被吞成目标描述 | 以 `--` 开头的未识别选项返回 `未知选项: --bad（支持 --constraint 与 --budget；定时目标用 --cron 前缀）` 并拒绝启动 | 新增 `GoalCommandTest.ParseGoalArgs_UnknownDoubleDashOption_ReportsError`、`Execute_UnknownOption_DoesNotStartGoal` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 帮助分类内确定性排序 | `HelpCommand.CategorizeCommands` | 是 | 是：真实 `jcc -p "/help all 1"` ~ `4` 跨 4 个独立进程抓取，合计 80 条且唯一命令 80 条，无重复/漏项 |
| 非交互目标启动门 | `GoalCommand` 两条启动路径 | 是 | 是：真实 `jcc -p "/goal"` 与 `jcc -p "/goal 优化性能"` 均输出 `当前没有交互式会话，无法持续运行自主目标，未启动 GoalSpec 收集` / `请在交互式终端运行 /goal；已有目标可用 /goal status 查看`，不再出现 `/goal 已启动` |
| 未知双横线选项拒绝 | `GoalCommand.ParseGoalArgs` | 是 | 是：真实 `jcc -p "/goal --bad"` 输出 `未知选项: --bad（支持 --constraint 与 --budget；定时目标用 --cron 前缀）` 与用法，无后台启动与退出警告栈 |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误。
- 测试：GoalCommandTest + HelpCommandTest **76/76**；Composition.Tests **1540/1540** 全量通过。
- 真机路径：真实 `jcc.exe -p` 在隔离数据目录验证 `/help all` 1~4 页、`/goal`、`/goal 优化性能`、`/goal --bad`。
- 门禁：`Verify-TaskNumbering.py`、`Verify-SlashCommandPolicies.py`、`git diff --check` 通过。

## 5. 残余

1. `/goal --cron` 定时目标注册仍允许在非交互命令中执行（依赖持久化 CronTaskStore），下一批可补真实定时任务路径验收。
2. `/workflows status`、`/skills info` 无参数时仅回用法，未列出可用名称提示；影响较小，留待后续走查。