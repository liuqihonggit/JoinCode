# TASK410 — 忙时 Esc 双击确认打断

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241 第十三条 / 第二十五条（带开关的行为变更须关→开二值真机验收）；TASK064（Esc 打断闭环）/ TASK067 §4.3（此前按基准为单击直断）

## 1. 问题边界

忙时（回合进行中）按一次 Esc 会立即打断当前回合：长回合已生成的正文只剩部分、未完成的工具链被截停，而 Esc 又紧邻常用键，误触代价高、且中断不可逆。 TASK067 §4.3 曾为对齐基准 `useCancelRequest.ts` 把早期的「500ms 双击打断」改成「单击即断」，本次改为**忙时双击确认**并保留可关闭的回退档：

- 忙时且无排队输入：首按 Esc 不打断，只提示「再按一次 Esc 打断」；在双击窗口内再按一次才 `Interrupt()`。
- 忙时且有排队输入：维持原语义——Esc 仍优先把排队命令弹回输入框，并清空确认窗口（弹回后紧跟的 Esc 不得被误认成确认击）。
- 闲时：双击清输入 / 空输入双击停止后台蜂群等既有语义不变。
- 不涉及引擎与协议：打断仍走 `ReplShell._engine.Interrupt()`，仅 TUI 的按键判定加一层确认。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 开关与默认值 | `ReplShell.EscInterruptConfirm`（TuiParams int，默认 `1` 开；`JCC_TUI_PARAM_REPLSHELL_ESCINTERRUPTCONFIRM=0` 关，回到单击即断） | 带开关的行为变更走 `tui_params.yml` 的 `ReplShell.*` 参数族（`EscapeDoubleClickWindowMs` 等已在此）；默认开因为误中断长回合不可逆，关档作为可发版回退（fail-safe） |
| 确认窗口 | 复用 `ReplShell.EscapeDoubleClickWindowMs`（800ms），提示 TTL 同长 | 与闲时双击清输入同一节奏，用户已有双击直觉；不新增第二个时长参数 |
| 确认状态 | 新增 `ReplUiState.InterruptConfirmMs`，与 `LastEscapeMs` 分开记 | 忙时打断确认与闲时双击清输入语义不同；共用一个时间戳会在忙闲切换时串扰。队列弹回时清零 |
| 提示 | 高优先级通知「再按一次 Esc 打断」，TTL=800ms | 提示只活一个双击窗口，过期自然消失，不留下过时指引 |
| 与基准的偏离 | 有意偏离 `useCancelRequest.ts` 单击即断；默认档为双击确认 | 研究代理对照结论中「Esc 双击确认」是用户认可的防误触档；旧行为保留在 `EscInterruptConfirm=0` |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ReplShell.EscInterruptConfirm` + `tui_params.yml` 参数条目 | `LifecycleController.HandleEscape` 忙时分支 | ✅ | ✅ 真机关→开二值截图（§4）；`Busy_SingleEscape_OnlyHints`、`Busy_SingleEscape_ConfirmOff_Interrupts` |
| `ReplUiState.InterruptConfirmMs` 确认窗口状态 | `LifecycleController.HandleEscape` | ✅ | ✅ `Busy_DoubleEscape_InterruptsOnce`（双击恰好一次、第三击重走确认）、`Busy_TwoIsolatedEscapes_DoNotInterrupt`（超出窗口两击都不打断） |
| 队列弹回清零确认窗口 | `HandleEscape` 排队分支 | ✅ | ✅ `Busy_QueuedPopBack_ResetsInterruptConfirm`（首按提示 → 排队弹回 → 紧接 Esc 不得当确认击） |
| 提示通知（高优先级、TTL=窗口） | `_hostState.Notifications.Enqueue` | ✅ | ✅ 真机截图 `esc-conhost-on-after-single.png` 右下「再按一次 Esc 打断」；`esc-conhost-on-after-single-later.png` 提示已消失仍忙 |
| Vim 态分流适配 | `VimWiringTests`（INSERT 只切模式；NORMAL 落确认链） | ✅ | ✅ `VimOn_BusyEscape_InsertOnlySwitchesMode_ThenNormalDoubleInterrupts` |
| 旧契约用例同步 | `ExitSafetyTests` / `ReplShellTests` / `EscInterruptClosureTests` | ✅ | ✅ 更新 5 条并新增 3 条；rebase 后 `NativeTui.Tests` 全量 3554/3554 |
| 用户手册与参数参考 | `docs/manual.md`；`docs/reference/params.md`（`Sync-OrgReferenceDocs.py` 生成） | ✅ | ✅ 参数表新增 `ReplShell.EscInterruptConfirm`，TUI 参数 99 → 100 |

## 4. 真机验收记录（关→开二值）

环境：`tui_driver.py launch` 独立 **conhost** 控制台窗口（120×36）启动真实 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；`JCC_ENDPOINT=http://localhost:34567` 直连 `mock_llm.py rich` 场景，`MOCK_SLOW=30` 让回合在工具结果等待段保持忙（页脚 `esc 打断`、主区显示思考/查找中）；关→开两侧输入同一句 `summarize notes.txt after reading it`；截图在 `.xxx/shots/`。

取证通道说明：本会话中 `tui_driver.py` 的 CONIN$/CONOUT$ 通道 `AttachConsole` 报 `err=6`（不可用），按键改用 `SendInput` 对前台 conhost 窗口注入真实键盘事件（`wt_send.py`），输出用 gdigrab 对同一窗口截图。另以中文提示词在 Windows Terminal 窗口复核一遍（`esc-on-wt-*.png`），两侧结论一致。

| 阶段 | 关档（`JCC_TUI_PARAM_REPLSHELL_ESCINTERRUPTCONFIRM=0`） | 开档（默认 / `=1`） |
|---|---|---|
| 提交后忙态（同输入） | `esc-conhost-off-busy.png`：`✳ 思考中… (已思考 1s)` · 页脚 `全放行 已开启 … · esc 打断` | `esc-conhost-on-busy.png`：`✳ 查找中… (已思考 1s)` · 页脚 `全放行 已开启 … · esc 打断` |
| 忙时**单击** Esc | `esc-conhost-off-after-single.png`：立即出现 `已中断生成 - 以上为部分回答`，输入框恢复占位、页脚回到 `… · ← agents`（回合已结束） | `esc-conhost-on-after-single.png`：右下出现 `再按一次 Esc 打断`，主区仍 `✳ 查找中…`（`Read: notes.txt`）、页脚仍 `… · esc 打断`（未中断）；稍后 `esc-conhost-on-after-single-later.png`：提示已消失，仍 `✳ 查找中…`（未中断） |
| 忙时**双击** Esc（150ms 内两击） | —（单击已中断） | `esc-conhost-on-after-double.png`：出现 `已中断生成 - 以上为部分回答`，输入框恢复占位、页脚回到 `… · ← agents` |

原样屏幕文字摘录（关档单击后 / 开档单击后 / 开档双击后）：

```
关档单击：已中断生成 - 以上为部分回答
开档单击：再按一次 Esc 打断（右下角）          主区：✳ 查找中…  Read: notes.txt
开档双击：已中断生成 - 以上为部分回答
```

两类档的差异：同一忙态、同一按键次数（单击），关档立即结束回合并回到空闲页脚，开档只给提示且回合继续；开档在同一会话里再补一击（150ms 间隔）才结束回合。提示在 800ms 后自动消失，不让「再按一次」成为过时指引。

## 5. 验证记录

- `NativeTui.Tests` 全量 → `已通过! - 失败: 0，通过: 3554`（rebase 到 main `fb04e6bd0` 后；更新 5 条旧「单击即断」契约用例，新增 3 条确认链用例：`Busy_SingleEscape_ConfirmOff_Interrupts`、`Busy_DoubleEscape_InterruptsOnce`、`Busy_QueuedPopBack_ResetsInterruptConfirm`）。
- 全仓编译 242 个项目通过（`Build-AllDomains.ps1` Fast，rebase 后 01:53.32）；按改动域编译 `NativeTui.Core` + `NativeTui.Tests` 2 个项目通过。
- 参数参考同步：`Sync-OrgReferenceDocs.py` 重新生成 `docs/reference/params.md`（TUI 参数 99 → 100，新增 `ReplShell.EscInterruptConfirm` 行；rebase 冲突按新 base 重新生成，计数为开关 173 / TUI 100 / 参数 1224）。
- 门禁：本地全量 CI 门禁 54 项 53 通过，唯一红项 `Verify-NullForgivingBudget.py` 的 6 处均为新 base 已合并 TASK407 提交（#1225 / #1226 / #1228 / #1229）在未改动的测试文件里新增 `!` 而未同步基线，非本任务引入；`Verify-TaskNumbering.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-LineEndings.py` 均通过；`docs/README.md` 的 implemented task 计数同步为 266。

## 6. 未验证与说明

- **conhost 屏幕缓冲文本**：本会话 `AttachConsole` 不可用（err=6），无法像 TASK409 那样贴屏幕缓冲原样文本；本任务真机证据为窗口截图（gdigrab）与对截图的文字摘录，键鼠为 SendInput 真实按键注入。
- **提示的精确可见时长**：截图证实 800ms 窗口内提示可见、约数秒后复查已消失；未逐帧量化消失时刻（TTL 由通知队列按 800ms 到期）。
- **引擎侧**：`Interrupt()` 的取消/部分回答收尾逻辑未改，由既有 `EscInterruptClosureTests` 与 `ExitSafetyTests` 覆盖。
- 研究代理清单中的 #4 滚离底部提示、#3 粘贴占位、#6 按状态换 footer 内容不在本任务范围，留待后续。
- rebase 后说明：§4 真机截图取证于 rebase 前同一代码工作树构建；rebase 仅解决 `docs/reference/params.md` 计数冲突，9 个改动文件内容未变，rebase 后已重新全仓编译并跑通 `NativeTui.Tests` 3554/3554。

<!-- 🤖 Auto Decision: 忙时 Esc 打断改为双击确认且默认开启，保留 `ReplShell.EscInterruptConfirm=0` 回退档；原因: 中断长回合不可逆、单击误触代价高，而旧行为可由参数一键关闭；替代方案: 直接改死为双击无开关（否决，无法回退）；验证: conhost 关→开真机截图 + NativeTui.Tests 3554 全绿。 -->
<!-- 🤖 Auto Decision: 复用 800ms 的 EscapeDoubleClickWindowMs，并用独立的 ReplUiState.InterruptConfirmMs 记确认窗口；原因: 与闲时双击清输入同一节奏且不共用时间戳，避免忙闲切换与队列弹回串扰；替代方案: 新增第二个窗口时长参数（否决，多旋钮）；验证: Busy_QueuedPopBack_ResetsInterruptConfirm、Busy_TwoIsolatedEscapes_DoNotInterrupt。 -->
