# TASK411 — 滚离底部提示与页脚状态化

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241 第十三条 / 第二十五条（UI 变更须真机截图验收）；TASK410 §6 遗留研究清单 #3 / #4 / #6；main 的 FIX025（空值门禁测试命中清理）rebase 冲突

## 1. 问题边界

- **#4 滚离底部提示旧实现有实质缺陷**：`ReplView.RenderChrome` 在 `Footer.Notification` 为空时临时塞 `Notification="↑ 已向上滚动 · PgDn 回底"`，但 footer 高度仍按原 `Footer` 测量（未含新增行），导致提示行落到 frame 外被裁掉；且 `PgDn 回底` 文案不实——`PgDn` 原本映射输入光标行尾，`KeybindingContext.Scroll` 里的 `ScrollPageUp / ScrollPageDown / ScrollTop / ScrollBottom` 从未分派。
- **#6 footer 按状态换内容**：旧 footer 已支持忙时 `esc 打断`、Modal 隐藏提示、AgentsHint、Mode 提示等，但缺少 Bash 输入模式状态；本次同时把滚离底部提示并入左侧状态槽，实现「按状态换内容」。
- **#3 粘贴占位（核实结论：无需改动）**：`native_tui/src/NativeTui.Core/repl/input/PastedContentTracker.cs` 已支持 >800 字符或 >2 行折叠为 `[Pasted text #N +M lines]`、超 10000 字符截断为 `[...Truncated text #N +M lines...]`、提交展开原文、历史快照恢复；`InputController.HandlePaste` 已分桶图片 `[Image #N]` 与文本；`InputPastedContentTrackerTests`、`ImagePasteWiringTests` 等已有覆盖。
- **与 main 的 FIX025 冲突**：main `147bfb65f`（FIX025）已清理同批 6 个测试文件的 null-forgiving 命中；本任务 rebase 到该提交时，5 个冲突测试文件、`SlashArgCompletionTests.cs`、`non_deliverables_tools/null_gate/null-forgiving-baseline.txt` 全部取 main/FIX025 版本，不再重复修改；`InterruptHookManagerTests.cs` 两侧改动一致自动合并。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 滚离提示位置 | `FooterState.ScrollHint` 占用 footer 左侧状态槽，Auto 模式下替代 `? 查看快捷键`；不新增 footer 行 | 新增行会改变 footer 高度，`ScrollBox` 重算 maxScroll 触发 positional-follow 重新钉底，破坏滚动/浏览；左侧槽保持高度恒定，同时满足 #6「按状态换内容」 |
| 滚离提示文案 | `ReplView.ScrollAwayHint = "↑ 已向上滚动 · Ctrl+End 回底"`，由 `ReplView.DisplayFooter()` 在 `!Messages.Sticky && Messages.MaxScroll > 0` 时挂载 | 提示动作必须真实可执行；Ctrl+End 走 ScrollBottom 键位并真正回底 |
| footer 高度一致性 | `MeasureContentHeight` / `TailHeightOf` / `InputCursorPos` / `RenderChrome` 统一使用 `DisplayFooter()`；`RenderChrome` 先算 effective footer 再测 footerHeight 再渲染（compact 仍用 Footer 单行） | 修复旧实现按原 Footer 测高导致提示行被 frame 裁掉的缺陷，保证视口高度稳定 |
| 滚动键接线 | `InputController.MatchMainScrollAction` 读取 `KeybindingContext.Scroll` 的 `ScrollPageUp / ScrollPageDown / ScrollTop / ScrollBottom`；`TryHandleScrollKey` 在模态路由之后分派；PageUp/PageDown 步长 `Math.Max(1, Rows - 8)`，ScrollTop `ScrollMain(-1_000_000)`，ScrollBottom `ScrollMainToBottom()` | 让已有 Scroll 键位真正可用，替代不实的 PgDn 回底提示 |
| 旧键位基准兼容 | inline 实时视图（`Inline && !InlineBrowse`）不消费 PageUp/PageDown，仍走输入行首/行尾旧映射；进入 InlineBrowse 或全屏视口才翻页；`HandlePreDispatchKey` 中 inline 浏览态「任意键退出」对滚动键例外 | 保留既有 `PageUpHome_PageDownEnd_MapLineBoundaries` 基准契约，同时浏览态可连续翻看 |
| 回底状态收尾 | `UiStateController.ScrollMainToBottom()`：InlineBrowse 时 `ExitInlineBrowse()`，否则 `Messages.ScrollToBottom()` 并清 `InlineBrowsePendingWheel`；`ReplShell.Ui.cs` 暴露 `internal void ScrollMainToBottom()` 委托 | 回底同时退出浏览态并清理滚轮悬置标志，避免下一帧状态残留 |
| Bash 模式页脚 | `FooterState.InputMode`（默认 Prompt）随 `UiStateController.SetInputMode` 与 `RenderController.UpdateRenderAnimations` 同步；Auto+Bash 显示 `! bash 模式 · Enter 执行 · Esc 返回`，VimMode 非空时仅显示 `! bash 模式`，ModalDialogActive 隐藏；非 Auto 的 suffix 优先级为 ScrollHint > `! bash 模式` > `esc 打断` > AgentsHint | footer 按输入模式/浏览态/模态态切换内容，且不增加行数 |
| 与 main FIX025 的 rebase 冲突 | 测试冲突文件（`ShellSandboxPolicyTest`、`RewindCommandTest`、`HookFailureBlockingTests`、`NativeJsonContextTests`、`SlashArgCompletionTests`）与 `null-forgiving-baseline.txt` 取 main `147bfb65f` 版本；`docs/README.md` 合并为 `task 267 / fix 22` | 避免与已合并的 FIX025 重复修改同一批命中；FIX025 用 FluentAssertions `Should().NotBeNull()` / xunit `Assert.NotNull` 白名单写法修复且门禁通过，本任务只保留 NativeTui 功能与文档变更 |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `FooterState.InputMode` / `ScrollHint` 状态字段 | `FooterBar` 左侧状态槽渲染 | ✅ | ✅ `FooterBarDynamicTests` 新增 4 条（`ScrollHint_ReplacesShortcutHint_NoExtraRow`、`BashMode_ReplacesAutoShortcutHint`、`BashMode_WithPermissionMode_ShowsBashSuffix`、`BashMode_ModalDialogActive_HidesBashHint`）；真机截图 `st-auto-idle.png`、`st-bash-footer.png`、`st-auto-restored.png` |
| `ReplView.ScrollAwayHint` 与 `DisplayFooter()` 统一测高/渲染 | `ReplView` 测量、光标定位、chrome 渲染 | ✅ | ✅ `ReplViewTests.ScrollAway_ShowsHintRow_AndRestoresLayoutAtBottom`、`ScrollAway_ShortContent_NoHint`；真机截图 `st-scroll-away.png` |
| Scroll 上下文键位接线 `MatchMainScrollAction` / `TryHandleScrollKey` | `InputController.HandleKeyPress`、`HandlePreDispatchKey` | ✅ | ✅ `MouseWiringTests.PageUpPageDown_ViewportMode_ScrollMainByPage`、`InlineBrowse_ScrollKeysStayInBrowse_CtrlEndReturnsBottom`；既有 `PageUpHome_PageDownEnd_MapLineBoundaries` 保持通过 |
| `ScrollMainToBottom()` 回底与退出 inline 浏览态 | `UiStateController` / `ReplShell.Ui.cs` / 输入控制器 | ✅ | ✅ 单测 `InlineBrowse_ScrollKeysStayInBrowse_CtrlEndReturnsBottom`；真机截图 `st-scroll-bottom.png`（Ctrl+End 后恢复底部 `? 查看快捷键` 与费用行） |
| `SetInputMode` / `UpdateRenderAnimations` 同步页脚 InputMode | `UiStateController`、`RenderController` | ✅ | ✅ Bash 真机截图 `st-bash-footer.png`、Esc 恢复 `st-auto-restored.png` |
| #3 粘贴占位核实 | `PastedContentTracker`、`InputController.HandlePaste` | ✅（无需改动） | ✅ 既有 `InputPastedContentTrackerTests`、`ImagePasteWiringTests` 全量通过；本轮未改相关代码 |
| FIX025 冲突消解与门禁复验 | 5 个冲突测试文件 + `SlashArgCompletionTests.cs` + 基线取 main 版本；`docs/README.md` 计数合并 | ✅ | ✅ `Verify-NullForgivingBudget.py` 通过（生产 0 处；测试存量 857 处 / 225 文件，基线一致，与 main FIX025 一致）；全量 54 项门禁与 NativeTui.Tests 复跑通过（见 §5） |
| 文档计数同步 | `docs/README.md` implemented task 266 → 267，保留 main 的 fix 22 | ✅ | ✅ `Verify-DocMetadata.py`、`Verify-TaskNumbering.py` 与全量门禁 54/54 通过 |

## 4. 真机验收记录

环境：`C:\Users\54076\AppData\Local\Temp\jcc-tui-accept`（含 `notes.txt`），`python -I .xxx\tui_accept.py launch st JCC_PERMISSION_MODE=auto` 启动独立 **conhost** 窗口（120×36）的真实 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；`mock_llm.py 34567 rich` 场景（`MOCK_SLOW=0`）直连本地 mock。按键通过 `.xxx/wt_send.py` 发送真实 SendInput 键盘事件（本轮新增 `ctrl+p`、`ctrl+end`、`ctrl+v`），截图用 `.xxx/tui_accept.py shot` 抓同一窗口（gdigrab）。截图证据位于 `.xxx/shots/`：

| 场景 | 操作 | 截图与观察结果 |
|---|---|---|
| 标准模式空闲 | 启动后 | `st-auto-idle.png`：输入框占位 `❯ 输入消息…`，footer 左侧 `? 查看快捷键` |
| Bash 输入模式 | 键入 `!` | `st-bash-footer.png`：输入边框变 `!`，footer 左侧变为 `! bash 模式 · Enter 执行 · Esc 返回` |
| 退出 Bash 模式 | 空输入按 Esc | `st-auto-restored.png`：输入框恢复 `❯ 输入消息…`，footer 恢复 `? 查看快捷键` |
| 内容溢出可滚 | 提交 `hello`，等待 mock rich 回复完成 | `st-reply1-done.png`：表格/代码块/工具项完整渲染且溢出，footer 左侧 `? 查看快捷键`、右下 `费用 $0.1000` |
| 滚离底部提示 | Ctrl+P 两次向上滚动 | `st-scroll-away.png`：内容上翻，footer 左侧显示 `↑ 已向上滚动 · Ctrl+End 回底` |
| Ctrl+End 回底 | 按 Ctrl+End | `st-scroll-bottom.png`：回到消息底部，footer 恢复 `? 查看快捷键`，右下费用行保持 |

关键屏幕文字摘录：

```
标准空闲：? 查看快捷键
Bash 模式：! bash 模式 · Enter 执行 · Esc 返回
滚离底部：↑ 已向上滚动 · Ctrl+End 回底
回底之后：? 查看快捷键                    费用 $0.1000
```

## 5. 验证记录

- `NativeTui.Tests` 全量 → 通过 3562/3562（新增 8 条：ReplViewTests 2、FooterBarDynamicTests 4、MouseWiringTests 2）；rebase 后复跑日志 `.xxx/logs/test-tui-rebased.log`（首次 rebase 后全量运行有 2 条既有 1 秒超时用例 `RawStdinPumpTests.Dispose_QueuedCommand_CompletesWaiter`、`AskQuestionTests.Shell_CancellationToken_CancelsPending` 因调度偶发失败，单跑与全量复跑均通过）。
- rebase 后 `Build-AllDomains.ps1 -Changed` 通过 2 个项目（NativeTui.Core + NativeTui.Tests）用时 3.66s，日志 `.xxx/logs/build/20270101-210549-changed.log`；rebase 前全仓编译 242 个项目通过（01:11.98），日志 `.xxx/logs/build-tui-status-full.log`、`.xxx/logs/build/20270101-205640-full.log`。
- 存量门禁 `Verify-NullForgivingBudget.py` 由 main 的 FIX025 修复并合并；rebase 冲突全部取 main 版本后复跑通过：「生产代码 0 处；测试代码存量 857 处 / 225 个文件（基线一致）」。
- 本地全量 CI 门禁并行 54 项 54 通过 / 0 红 / 0 超时（`gates_parallel.py`，12 并发，日志 `.xxx/logs/gates-parallel.log`），含 `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`。
- `docs/README.md` implemented task 计数同步为 267。

## 6. 未验证与说明

- **conhost 屏幕缓冲文本**：本环境 `tui_accept.py show` 依赖的 `AttachConsole` 仍不可用，真机证据为 gdigrab 窗口截图 + 对截图的文字摘录；按键为 SendInput 真实键盘注入。
- **#3 粘贴占位真机触发**：本轮未改粘贴实现，仅做源码与既有单测核实；Windows conhost 下 SendInput Ctrl+V 未触发应用内 bracketed paste 通道（截图 `st-paste-placeholder.png` 输入框仍为空，故不作为证据），粘贴占位验收以既有 `InputPastedContentTrackerTests` / `ImagePasteWiringTests` 全量通过为准。
- **`gates_parallel.py`**：为本地临时辅助脚本（`.xxx/` 不入库），按用户要求并行 12 路拉满 CPU；相对串行版仅调整并发与单门禁超时 30s→90s（避免并发争用误杀），门禁脚本本身未改动。
- Auto Decision 记录：

<!-- 🤖 Auto Decision: 滚离提示放入 footer 左侧状态槽 ScrollHint 替代快捷键提示，不新增 footer 行；原因: 新增行改变 footer 高度会触发 ScrollBox positional-follow 重新钉底，破坏滚动/浏览；替代方案: 在 footer 右侧另加一行（否决，导致滚动测试失败及视口高度变化）；验证: ReplViewTests 2 条 + FooterBarDynamicTests 4 条 + 真机 st-scroll-away.png / st-scroll-bottom.png。 -->
<!-- 🤖 Auto Decision: Scroll 键位在 inline 实时视图豁免 PageUp/PageDown，仅 InlineBrowse 或全屏视口消费；原因: 保留既有 PageUp 到行首 / PageDown 到行尾的基准契约，同时让浏览态可连续滚动；替代方案: 无条件改 PageUp/PageDown 为翻页（否决，破坏 ReplShellWiringInputTests 基准用例）；验证: MouseWiringTests 2 条 + PageUpHome_PageDownEnd_MapLineBoundaries 通过。 -->
<!-- 🤖 Auto Decision: rebase 到 main 的 FIX025 提交时，6 个重叠测试文件与基线取 main 版本，文档计数合并为 task 267 / fix 22；原因: FIX025 已用门禁白名单写法修复同批 null-forgiving 命中，重复保留本分支旧改法只会制造冲突与基线回归；替代方案: 保留本分支更激进的 Assert.NotNull 改动（否决，同批命中已被上游解决且会改动基线 847/224 与 main 857/225 不一致）；验证: Verify-NullForgivingBudget.py 857/225 通过 + 全量门禁 54/54 + NativeTui.Tests 3562/3562。 -->
