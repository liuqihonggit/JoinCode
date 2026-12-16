# TASK293 真实用户走查第四十四批 — 定时目标引号解析与缺参下一步提示

- 起点：`w2 = c8c1fd6de`（TASK291 / TASK292 / TASK290 均已合并）。
- 方式：真实 `jcc.exe -p` 在隔离 `JCC_APP_DATA_FOLDER` 下继续走查剩余命令与参数边界，覆盖新增同步的 CLI 构建。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：真实路径复现，参数引导必须与真实可用操作一致。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/goal --cron '*/5 * * * *' 检查构建` | 用户按自然习惯给含空格的 Cron 表达式加引号时，报错「无效的 Cron 表达式: '*/5 * * * *'」，把引号当成表达式内容；斜杠命令不经过 shell，引号会原样进入参数 | P1 合法输入被拒，修 |
| 2 | `/workflows status` / `/workflows run`（缺工作流名或 ID） | 只回一行用法，不提示用 `/workflows list` 查看已加载工作流；用户不知道下一步去哪找名称 | P2 引导断裂，修 |
| 3 | `/skills info`（缺技能名） | 只回一行用法，不提示用 `/skills` 查看全部可用技能；与未知技能分支已有引导不一致 | P2 引导断裂，修 |
| 4 | `/falv --judge`（无数据） | 只输出空标题 `=== 裁决结果 ===`，没有任何数据说明，用户不知道是渲染失败还是暂无内容 | P2 空态不可辨，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `GoalCommand.TryParseCronArgs` 直接按空格切分 rest，未剥掉表达式外层单/双引号，导致 `'*/5 * * * *'` 被拆成带引号的五段 | 解析前先剥掉首个引号段外层引号再拼接后续描述；保留未加引号的 5 段形态；引号未闭合时不崩溃并按不完整处理 | `GoalCommandTest.Execute_CronGoal_RegistersCronTask` 改为带单引号表达式验证注册结果 `*/5 * * * *`；`ParseGoalArgs_ParsesCronConstraintsAndBudget` 增加单引号、双引号两行用例 |
| `/workflows status`、`/workflows run` 缺参分支只打印用法 | 缺参时追加 `HostWorkflowsListHint`（使用 `/workflows list` 查看已加载的工作流） | `WorkflowsCommandTest.Execute_Status_WithoutId_ShowsUsage` 增加提示断言；真实命令输出确认两处都带下一句引导 |
| `/skills info` 缺参分支只打印用法 | 缺参时追加「使用 /skills 查看全部可用技能」 | `SkillsCommandTest.Execute_Info_WithoutName_ShowsUsage` 增加提示断言 |
| `/falv --judge` 无数据时只标题 | `FalvCommand.ShowVerdicts` 汇总四类结果数量为 0 时输出「(暂无裁决数据，可先通过 /falv <假定内容> 添加后运行 /falv --judge)」 | 新增 `FalvCommandTest.Execute_Judge_EmptyData_ShowsExplicitEmptyHint` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 引号 Cron 表达式解析 | `GoalCommand.TryParseCronArgs` | 是 | 是：真实 `jcc -p "/goal --cron '*/5 * * * *' 检查构建"` 输出 `定时目标已注册` / `Cron: */5 * * * *` / `目标: 检查构建` 及任务 ID，不再报非法表达式 |
| 工作流缺参下一步提示 | `WorkflowsCommand` | 是 | 是：真实 `/workflows status` 输出用法与 `使用 /workflows list 查看已加载的工作流`；`/workflows run` 同样带提示 |
| 技能详情缺参下一步提示 | `SkillsCommand.ShowSkillInfo` | 是 | 是：真实 `/skills info` 输出用法与 `使用 /skills 查看全部可用技能` |
| 裁决空态说明 | `FalvCommand.ShowVerdicts` | 是 | 是：真实 `/falv --judge` 输出 `=== 裁决结果 ===` 与 `(暂无裁决数据，可先通过 /falv <假定内容> 添加后运行 /falv --judge)` |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误。
- 测试：Composition.Tests **1543/1543** 全部通过（覆盖 GoalCommandTest / WorkflowsCommandTest / SkillsCommandTest / FalvCommandTest 及全部命令测试）。
- 真机路径：真实 `jcc.exe -p` 在隔离数据目录验证 `/goal --cron` 引号表达式、`/workflows status`、`/workflows run`、`/skills info`、`/falv --judge`。
- 门禁：`Verify-TaskNumbering.py`、`Verify-SlashCommandPolicies.py`、`git diff --check` 通过。

## 5. 残余

1. `/goal --cron` 仅引用符号与 CronTaskStore 校验，未在真实调度器中等待到期执行；后续可补定时任务触发路径验收。