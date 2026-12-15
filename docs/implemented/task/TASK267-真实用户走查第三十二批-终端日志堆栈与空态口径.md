# TASK267 真实用户走查第三十二批 — 终端日志堆栈与空态口径

- 起点：`w2 = 8eda00ffe`（#1039 合并后，`w2 == origin/main`）。
- 编号说明：原拟 TASK266；rebase 到 `465042812`（#1040）后主干已把第三十一批台账定为 TASK266 → 本台账改为 TASK267，第三十一批重复改名作废（与主干内容完全一致）。
- 背景：第三十一批 #1039 合并期间设备断线，当时做在 `/model` 上的半成品改动被冲掉；本批把上一轮走查发现的漏洞（无 git 时 `/worktree` 把原始异常堆栈打到屏幕）与丢失的修改一起补上。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | PATH 去掉 git 后 `jcc -p "/worktree"` | 屏幕打出 6 行：`fail: …GitCommandRunner` / 消息 / Win32Exception + 3 行 `   at …` 堆栈 | P1 终端日志泄漏堆栈，修 |
| 2 | 同上，空列表文案 | 统一显示「没有找到任何 worktree」，把「不在 Git 仓库」与「git 不可用」说成同一件事 | P2 空态不诚实，修 |
| 3 | Hub 模式无可用模型 `/model` | 提示「运行 /status 查看 API 密钥状态，或 /vendor 切换供应商后重试」— Hub 模式下 `/vendor` 不生效 | P2 指向死路，修 |
| 4 | `docs/implemented/task/TASK237-…第三十一批…` | 与 #1038 重编号后的 `TASK237-真实用户走查第三批` 撞号，`Verify-TaskNumbering.py` 报 FAIL | P1 门禁红；主干 #1040 已把第三十一批定为 TASK266，本批 rebase 时保留主干版、改名作废，本批台账取 TASK267 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `-p` 非交互路径 `Cli.TerminalHelper.GetConsoleActor()` 为 null → `CliSessionFactory` 传 `loggerProvider = null` → `EngineApplicationBuilder.BuildHost` 回退到 `AddConsole(simple)`，simple formatter 无条件打印异常堆栈 | `ConsoleActorLoggerProvider` 改为委托 `Action<string>` 写行；`CliSessionFactory` 无 Actor 时传 `new ConsoleActorLoggerProvider(ConsoleActorLoggerProvider.WriteToStderr)` 而非 null（沿用同一格式：只打消息+异常类型，堆栈仅 `JCC_DEBUGLOG=1` 时出现） | `ConsoleActorLoggerProviderTests`：`Log_ErrorWithException_HidesStackFramesFromTerminal`、`Log_BelowMinLevel_IsDropped` |
| `ListWorktreesAsync` 空列表只认「没有找到任何 worktree」 | `worktrees.Count == 0` 时用 `GitWorkspaceResolver.FindGitRootAsync(cwd)`（纯文件系统向上找 `.git`，不依赖 git 进程）区分：无根 → 「当前目录不在 Git 仓库内（cwd），没有 worktree 可列」；有根 → 「没有拿到 worktree 列表（root）— git 可能不可用，确认 git 在 PATH 中（/doctor 可检查环境）」 | `WorktreeCommandTests`：`Execute_List_WhenNotInGitRepo_SaysNotInRepo`、`Execute_List_InsideRepoButEmpty_PointsToGitAvailability` |
| `WriteEmptyModelsHint()` 不区分供应商，Hub 语境仍叫用户 `/vendor` | `WriteEmptyModelsHint(string provider)`：`provider == hub` 时输出「Hub 没有下发可用模型 — 运行 /doctor 查看 Hub 与凭据状态（Hub 模式下 /vendor 不生效）」；非 Hub 保持原文案 | `ModelCommandTest.Execute_NoArgs_HubModeEmptyModels_PointsToDoctorNotVendor` |
| 第三十一批台账编号与重编号后的 TASK237 撞号 | 本批曾改名 TASK265；rebase 到 `465042812` 后主干已是 `TASK266-…第三十一批`（内容逐字一致），采用主干版，本批台账改 TASK267 | `Verify-TaskNumbering.py`：`[OK]`，260 份任务文档编号唯一 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `ConsoleActorLoggerProvider(Action<string>, LogLevel)` + `WriteToStderr` | `CliSessionFactory` 无 Actor 路径 | 是 | 真机：无 git `/worktree` 从 6 行（含 3 行 `   at …`）降为 3 行日志 + 标题 + 一行建议，`.xxx/ux32/logs/worktree_before_nogit.txt` vs `worktree_after2_nogit.txt` |
| 空态区分「不在 Git 仓库」/「git 可能不可用」 | `/worktree`（`list` / `ls` / 无子命令）空列表分支 | 是 | 真机：无 git → `没有拿到 worktree 列表（D:\project\JoinCode）— git 可能不可用…（/doctor 可检查环境）`；有 git 列表仍为 5 个 worktree（`worktree_after_git.txt`） |
| Hub 空模型提示指向 `/doctor` | `/model` 无可用模型分支（两个调用点） | 是 | 单测：`ModelCommandTest` 24/24 通过 |
| 台账编号 TASK267（冲突解决：保留主干 TASK266-第三十一批） | `docs/implemented/task` | 是 | 门禁 `Verify-TaskNumbering.py` `[OK]`（260 份） |

## 4. 统一验证

- 分域编译：`JoinCode.csproj`、`Composition.Tests.csproj` 0 警告 0 错误。
- 定向测试：`ModelCommandTest` 24/24；`WorktreeCommandTests + ConsoleActorLoggerProviderTests` 25/25。
- 真机证据：`.xxx/ux32/logs/worktree_before_nogit.txt`（改前 6 行含堆栈）、`worktree_after2_nogit.txt`（改后）、`worktree_after_git.txt`（有 git 正常列表）。
- 门禁：`Verify-TaskNumbering.py` `[OK]`；其余门禁随 PR CI 复核。

## 5. 残余

1. 无 git 时 `/worktree create demo-branch` 仍先打 4 条 `fail: GitCommandRunner` 再报创建失败（日志噪音，文案本身正确）— 未处理。
2. Hub 模式下 `--vendor` / `-m` 是否改硬失败、Auto 模式是否放行 `delete_path` 真删除 — 均需产品拍板（前批遗留）。