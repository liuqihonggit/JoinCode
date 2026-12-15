# TASK281 真实用户走查第三十八批 — TUI 登录、帮助与中断体验统一

- 起点：`w2 = d79c3dbdd`（= origin/main = origin/w2，#1053/#1054 已合入）。
- 方式：真实 `jcc.exe` 原生 TUI（ConPTY，隔离 `JCC_APP_DATA_FOLDER`）走查后一次性修复本批全部 P0/P1 问题，再用同一探针复验。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/login` 选择供应商 | 命令输出在命令结束前被捕获，对话框只显示「请输入供应商序号 (1-7…)」，选项列表在登录成功后补打印，用户盲选 | P0 交互阻塞，修 |
| 2 | `/login` 登录成功 | 同屏同时出现「Hub 与 jcc 共用同一份登录凭据，凭据即时生效」与「当前会话供应商是 hub…本次会话不会使用」；Hub 凭据探测刷新最多等模型目录 10s，期间状态栏仍显示「未登录 · 未配置凭据」 | P0/P1 状态矛盾，修 |
| 3 | `/help` | 裸 `/help` 打印 80 个命令，TUI 贴底后首屏只有尾部「任务/连接/社交/法律/其他」，常用命令不可见 | P1 发现性，修 |
| 4 | Ctrl+C 打断生成 | 保留半截回答但无任何中断标记；等待动画混入英文随机动词与 `(thinking)`；对话框标题/取消提示为英文 | P1/P2 状态不明确/中英混杂，修 |
| 5 | 登录交互期间渲染（真机复验暴露） | 引擎线程 `BeginCommandPrompt` 直接向滚动区插项，与主循环渲染并发导致 `ScrollBox.Render` `IndexOutOfRangeException`（`.xxx/ux38/data_ux39_main/runtime/jcc_error.log`） | P0 崩溃，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| TUI 命令输出整段重定向到 `StringWriter`，交互等待期间不发送；`CommandDialogItem` 原仅单行消息 | `LoginCommand.PickProviderName` 将供应商列表、默认值与输入提示合并进多行 `Prompt` 消息；`CommandDialogItem` 按换行拆行渲染并扩展 `MeasureHeight`（单行高度不变）；标题中文化为「命令」 | `LoginCommandTest.Execute_EmptyArgs_PromptMessageIncludesProviderChoicesBeforeSelection`；`CommandDialogTests.PromptDialog_MultilineMessage_ExpandsHeightAndRendersAllLines` |
| `ApplyLoginToActiveSession` 未识别 Hub 共享凭据会话；`RefreshHubSessionAsync` 等模型目录轮询完成后才刷新 `session_info` | 新增 `IsHubProvider`（Vendor/Protocol），Hub 会话登录完成不再输出“本次会话不会使用”警告；`EngineSession.RefreshHubSessionAsync` 在凭据态/提示变化时立即 `RefreshSessionInfo()`，模型目录继续后台轮询 | `LoginCommandTest.Execute_HubMode_WritesSharedAuthFileInsteadOfRefusing` 增加反向断言；真机登录后状态栏与 `/status` 复验 |
| 裸 `/help` 永远展示全量分类列表 | 默认改为 12 条按使用顺序排列的紧凑常用命令总览（命令名+描述，底部提示 `/help all` 与 `/help <命令>`）；`/help all` 保留完整分类 `TabPanel`，`/help <命令>` 保持富帮助 | `HelpCommandTest` 拆分为默认总览 + `/help all` 用例；刷新 `docs/reference/slash-commands.md` 与 `modules/tools/cli_nodes/groups/slash/help.txt` |
| 中断只定格 partial 输出无终态标记；Spinner 英文随机动词与 `thinking`；UI 取消提示英文 | `ReplBridgeDriver.EndTurn` 在打断且有部分正文时追加 `SystemNoticeItem("已中断生成 — 以上为部分回答")`；`SpinnerVerbs` 新增中文表 `ChineseAll/SampleChinese` 供默认等待态使用（保留英文基准表）；`ThinkingText` 输出「思考中 / 已思考 Ns」；对话框/权限 Esc 提示统一「Esc 取消」 | `ReplBridgeDriverTests.Apply_TurnInterrupted_WithPartialAnswer_AddsInterruptedNotice`；更新 `SpinnerItemTests`、`SpinnerVerbFallbackTests`、`PermissionDialogTests`、`PermissionRequestItemFormTests`；`ScrollBoxTests` 新增渲染期插项快照回归 |
| `ScrollBox` 渲染时按实时 `_items.Count` 遍历但 `heights` 为一次测量数组，后台线程插项即越界 | 新增无锁快照容器 `SnapshotList<T>`（不可变数组副本 + CAS 发布，无锁原语）：`ScrollBox` 改用该容器，`Render` 单次读取自洽数组快照再测量/遍历；`AddMessage` 改原子 `InsertBeforeLast`；`RemoveDialogItem` 改原子 `RemoveFirstOfType`（JCC4008 门禁通过） | `ScrollBoxTests.Render_ItemAddsAnotherItemDuringRender_UsesSnapshotWithoutIndexOutOfRange` + 真机 `/login` 双交互不再崩溃 |
| TASK279 遗留：`SlashCommandSourceTests` 仍断言 `/config` 旧枚举顺序 | 更新生成目录断言为 `list,get,set,remove`（与引擎真值/TASK279 生命周期顺序一致） | `NativeTui.Host.Tests` 194/194 通过 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 多行命令对话框 | `LoginCommand.PickProviderName` → `CommandDialogItem` | 是 | 是：`.xxx/ux38/logs/ux39_main.txt` `/login` 段同屏显示 `1. openai（内置端点）`…`7. zhipu（内置端点）` 与输入行；回车后切 API Key 提示，填 Key 后登录成功 |
| Hub 登录即生效与状态同步 | `LoginCommand.ApplyLoginToActiveSession`、`EngineSession.RefreshHubSessionAsync` | 是 | 是：登录成功只输出「Hub 与 jcc 共用同一份登录凭据，凭据即时生效」，无“本次会话不会使用”；4s 内状态栏清除「未登录 · 未配置凭据」，`/status` 显示 `API密钥: 由本机 Hub 管理（客户端不可见）` |
| 常用命令一屏总览 | `HelpCommand.ShowOverview` / `ShowAllCommandsAsync` | 是 | 是：真机 `/help` 在 45 行终端完整显示 12 条常用命令与 `/help all` / `/help <命令>` 提示；`/help all` 仍输出完整 80 命令分类列表 |
| 中断终态与中文等待态 | `ReplBridgeDriver.EndTurn`、`SpinnerVerbs`、`SpinnerItem`、`MessageRenderer` | 是 | 是：本地 SSE 真实流式提问后 Ctrl+C，界面显示「● 正在分析」+「已中断生成 — 以上为部分回答」，等待阶段显示「琢磨中… (思考中)」等中文文案（`.xxx/ux38/logs/ux39_chat.txt`） |
| 滚动区无锁快照容器 | `SnapshotList<T>`、`ScrollBox`、`UiStateController.AddMessage`、`ReplShell.RemoveDialogItem` | 是 | 是：真机 `/login` 连续两次对话框交互无崩溃；`ScrollBoxTests` 回归 + 219 条定向测试通过；`Verify-NoLockPrimitives.py` JCC4008 通过（28 文件 64 处存量，零新增） |

## 4. 统一验证

- 真机证据：`.xxx/ux38/logs/ux39_main.txt`（帮助/登录/状态）、`.xxx/ux38/logs/ux39_chat.txt`（真实 SSE 流式回答/Ctrl+C 打断/退出），探针 `.xxx/ux38/probe_ux39.py`。
- 定向测试：`dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj --filter "ScrollBoxTests|CommandDialogTests|Spinner|PermissionDialogTests|PermissionRequestItemFormTests|ReplBridgeDriverTests"` → **219/219** 通过。
- 全量测试：Composition.Tests **1520/1520**、NativeTui.Tests **3471/3471**、NativeTui.Host.Tests **194/194** 通过。
- 编译：`JoinCode.csproj` 0 警告 0 错误；`Build-AllDomains.ps1 -Mode Fast` 239 工程通过。
- 门禁：`Verify-TaskNumbering.py`、`Verify-SlashCommandPolicies.py`、`Verify-ExplicitOrder.py`、`Verify-NoLockPrimitives.py`、`Gen-UserReferenceDocs.py --check` 通过。
- CI 修复：PR #1057 静态门禁 JCC4008 曾报 `ScrollBox.cs` 新增 10 处锁原语；已改为无锁快照容器 `SnapshotList<T>`（CAS 发布不可变数组），重跑锁门禁通过。

## 5. 残余

1. 真实外部模型凭据不可用，对话验证使用本地 SSE mock 端点；真实有效 Key 的 Hub 上游校验路径待有凭据环境确认。
2. `/help all` 在 45 行终端仍贴底显示尾部（用户已显式请求全量列表），后续可考虑分页/搜索增强。
3. 英文“Yes/No”选项与快捷键帮助面板（`? 查看快捷键`）未在本批统一改中文，留待后续走查评估。