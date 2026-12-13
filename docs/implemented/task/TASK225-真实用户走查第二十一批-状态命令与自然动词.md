# TASK225 真实用户走查第二十一批 — 状态命令误启动与自然动词

- 起点：`w2 = d221bcbcb`（第二十批 PR #1013 已合并，工作区干净）。
- 方式：按用户要求一次性扫 15 项，集中修复与补测试，最后统一编译、跑相关测试并真机复验。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮扫到的 15 个候选

| # | 输入 | 现象 | 判定 |
|---|------|------|------|
| 1 | `/goal status` | 没有进入状态查询，直接启动 GoalSpec 收集模式，创建 `goal_0001` | P1 误启动，修 |
| 2 | `/goal list` | 同上，把 `list` 当作初始提示启动目标 | P1 误启动，修 |
| 3 | `/goal status extra` | 同上，把 `status extra` 当作初始提示 | P1 参数边界，修 |
| 4 | `/goal resume`（registry 路径） | 运行中的目标也回执「已恢复」，实际没有暂停状态可恢复 | P2 假成功，修 |
| 5 | `/goal pause`（registry 路径） | 已暂停的目标重复回执「已暂停」 | P3 假成功，修 |
| 6 | `/model list` | 被当作模型 ID，输出「未知模型: list」 | P2 自然写法缺失，修 |
| 7 | `/model set` | 被当作模型 ID，输出「未知模型: set」；`set <id>` 同样不识别 | P2 自然动词缺失，修 |
| 8 | `/vendor set` | 被当作供应商名，输出「未知供应商: set」 | P2 自然动词缺失，修 |
| 9 | `/vendor list extra` | 输出「未知供应商: list extra」，没有用法提示 | P3 子命令吞参，修 |
| 10 | `/tag list extra` | 输出「未知操作: list extra」 | P3 子命令吞参，修 |
| 11 | `/room help extra` | 静默忽略 `extra`，继续打印整页帮助 | P3 参数边界，修 |
| 12 | `/login status` | 没有登录状态查询入口，`status` 被当作供应商名 | P2，暂缓：需先定义认证状态数据源与展示口径 |
| 13 | `/fast extra`、`/assistant status extra`、`/proactive status extra` | 先报未知参数，随后仍展示状态 | 既有「警告 + 保留上下文」模式，未改 |
| 14 | `/checkpoint list` | 报未知参数，用法指向 `/rewind` | 别名指向规范命令；检查点暂无 list 能力，未改 |
| 15 | `/sandbox` 报错 | 文案指向 `/sandbox-toggle` | 别名指向规范名，保留 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `/goal` 两个 switch 都没有 `status/list`，落到 default 启动收集 | 引擎与 registry 路径都增加只读分支；`status/list` 先 Rehydrate 再展示，不再调用 `StartAsync` | `Execute_StatusArg_ShowsStatusWithoutStartingGoal`、`Execute_StatusArg_NoGoal_DoesNotStartCollection`、`Execute_RegistryStatus_NoGoals_DoesNotStartCollection` |
| registry 的 resume 只看「有没有活跃目标」 | 先看是否存在 `Paused` 目标，否则报「没有暂停中的目标」并展示列表 | `Execute_RegistryResume_WhenRunning_DoesNotClaimResumed` |
| registry 的 pause 不区分已暂停 | 全部已暂停时只报状态，不重复调用 `PauseAsync` | 代码守卫；沿用现有 pause 测试 |
| `/model` 只识别 info/default | 增加 `list` 映射到选择器；增加 `set <id>` 动词，缺参/多参分别报用法 | `Execute_ListArg_ShowsSamePickerAsNoArgs`、`Execute_SetVerb_SwitchesLikeBareModelId` |
| `/vendor` 只识别裸名称/list | 增加 `set <provider>`；`list/ls` 带多余参数时先报用法 | `Execute_SetVerb_SwitchesLikeBareProvider`、`Execute_ListExtraArg_ShowsUsageInsteadOfUnknownVendor` |
| `/tag` 用整串匹配 list | 改用 `TryTakeSubCommand("list")`，rest 非空拒绝 | `Execute_ListExtraArg_RejectsInsteadOfTreatingAsUnknownOperation` |
| `/room help` 直接打印 | 入口先 `RejectExtraArgs`，非法参数不打印整页帮助 | `Help_WithExtraArgs_RejectsInsteadOfSilentlyIgnoring` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `GoalCommand` 增加 `status/list` 只读分支与 pause/resume 状态守卫 | `/goal`、help、slash 参考页 | 是 | 真机 `/goal status` → `当前没有活跃目标`；`/goal list` 同；`/goal status extra` → `未知参数: extra。用法: /goal status`；`/goal resume` → `当前没有进行中的目标，无法恢复` |
| `ModelCommand` 增加 list/set | `/model`、help、slash 参考页 | 是 | 真机 `/model list` 进入模型列表；`/model set` → `用法: /model set <model-id>`；`/model set no-such-model` → `未知模型: no-such-model` |
| `VendorCommand` 增加 set 与 list 守卫 | `/vendor`、help、slash 参考页 | 是 | 真机 `/vendor list extra` → `用法: /vendor list`；`/vendor set` → `用法: /vendor set <provider>`；`/vendor set deepseek` 正常切换 |
| `TagCommand` 拆分 list 子命令 | `/tag`、help | 是 | 真机 `/tag list extra` → `用法: /tag list` |
| `RoomCommand` help 参数守卫 | `/room help` | 是 | 真机 `/room help extra` → `多余参数: extra` + `用法: /room help` |

## 4. 统一验证

- 统一编译：`dotnet build modules/apps/cli/JoinCode.csproj -m:1 -v:q --nologo` → **0 警告 0 错误**。
- 相关测试：`dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "GoalCommandTest|TagCommandTest|ModelCommandTest|VendorCommandTest|RoomCommandTest"` → **120/120 通过**。
- 全量 Composition 首轮：1450 通过、3 失败；其中 2 条是本轮元数据断言未同步（已修正），另 1 条 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 是本机常驻 Hub 返回失效凭据提示导致的环境相关失败，与本轮改动无关。
- 文档门禁：
  - `python scripts/generate_slash_cli_node.py` → 97 命令。
  - `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` → 97 命令 / 35 CLI 参数 / 159 环境变量。
  - `python non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py` → 97 命令 / 100 参数通过。

## 5. 提交拆分

1. `/goal status/list` 只读查询，不再误启动目标。
2. `/goal` registry pause/resume 状态守卫。
3. `/model list` 别名。
4. `/model set` 动词。
5. `/vendor list extra` 参数守卫。
6. `/vendor set` 动词。
7. `/tag list extra` 参数守卫。
8. `/room help extra` 参数守卫。
9. 刷新 help/node 与 slash 参考页。
10. 本台账。
11. 同步 Host 侧模型参数提示断言。
12. 修正台账测试计数。

## 6. 残余

- `/login status` 需要先确定认证状态来源（auth 文件 / TokenStorage / Hub），本批不猜实现。
- `/checkpoint list` 没有对应功能；只有未来增加检查点枚举时才应支持，不能为通过命令而假造列表。
- 本批不在本地跑全量，PR CI 跑全量。
