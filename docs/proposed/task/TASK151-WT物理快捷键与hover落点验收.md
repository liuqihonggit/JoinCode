# TASK151 — WT 物理快捷键（kitty 键盘协议）与 hover 落点真机验收
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 目的：收口 TASK142 最后三项遗留 —— QuickOpen/GlobalSearch 的 WT 物理按键、hover 下划线的 WT 落点复核、
> 缺陷 B 决策；同时把 StreamingPreviewPolicy 的台账按 TASK153 收口。
> 全部结论以真实 Windows Terminal 窗口 + 真实 `jcc.exe` 进程运行为准（非单元测试替代）。

## 一、WT 物理按键不可达的根因（新发现）

- WT 缺省编码下 **ctrl+shift+字母 与 ctrl+字母 在终端层不可区分**（legacy 控制字符无 Shift 位）。
  即便解绑 WT 的 CommandPalette/Find，`ctrl+shift+p` 仍以 0x10 到达应用 = ctrl+p —— 物理快捷键依旧不可达。
- 应用此前**从未启用 kitty 键盘协议**（`KeyPressParser` 已支持 CSI-u 形态，但终端侧不启用就不发）。
- 修复：应用在 raw 模式进入后向终端 push kitty 协议 flags=1（消歧义）：
  - `KittyKeyboardProtocol.EnableDisambiguate = ESC[>1u`，退出 `ESC[<u`（正常退出 `ReplShell.WriteExit` + 崩溃兜底 `TerminalRestoreGuard` 附加序列双路对称）；
  - 仅 `WT_SESSION` 非空时启用（`KittyKeyboardProtocol.ShouldEnable` 纯函数，宿主取环境注入 Core）；
    其它终端保持旧编码零变化。
  - WT 启用协议后把 `ctrl+shift+p` 以 `ESC[112;6u` 上报，`KeyPressParser.BuildCodepointKey` 还原为
    `Char('p') + Ctrl + Shift`，命中 QuickOpen/GlobalSearch 触发键位。

## 二、真机验收方法（WT GUI 自动化重建）

原有 TASK142/153 的 `.xxx/tui-visual` 脚本已丢失，本轮重建（`.xxx/wt.ps1`）：

| 环节 | 做法 |
|------|------|
| 窗口定位 | `EnumWindows` 枚举 `CASCADIA_HOSTING_WINDOW_CLASS`，**启动前后差集**取新窗口（避免误抓用户其它 WT 窗口） |
| 读屏 | WT Preview 已不暴露 UIA TextPattern（`NO_DOCUMENT`）→ 改 `PrintWindow(PW_RENDERFULLCONTENT)` 截图 + WinRT OCR（zh-Hans，行级 bbox） |
| 按键 | `SendKeys`（ASCII/组合键）+ `SendInput` KEYEVENTF_UNICODE（中文直输；x64 INPUT 结构需显式 40 字节） |
| 鼠标 | `SetCursorPos` 悬停 + `mouse_event` 点击（WT 鼠标上报模式） |
| WT 键位 | 临时在 `settings.json` 增加 `{id: Terminal.CommandPalette, keys: ctrl+shift+p, unbound: true}` 与 `{id: Terminal.Find, keys: ctrl+shift+f, unbound: true}`，**验证后按原字节恢复** |

## 三、验收结果（全部 PASS）

| 项 | 结论 | 证据 |
|----|------|------|
| QuickOpen（物理 ctrl+shift+p） | ✅ | `.xxx/task151-wt/quickopen.ocr.txt`：对话框「快速打开」；过滤 `agents` 命中 `AGENTS.md` |
| GlobalSearch（物理 ctrl+shift+f） | ✅ | `globalsearch.ocr.txt`：对话框「全局搜索」；SendInput 直输「鼠标交互面真机验收」→ 结果含 TASK14x 文档 |
| hover 下划线落点（物理鼠标） | ✅ | `.xxx/task152-wt-hover/`：行 bbox=(19,145,301,16)，悬停点 (257,233)；`neutral→hover` 变化 1380 px、`hover→after` 恢复 1380 px、`neutral→after` 0 px（行带像素差分） |
| 崩溃/退出对称关闭 | ✅ | 单测 `TerminalRestoreGuardTests.Restore_WithExtraSequence_EmitsIt` + `KittyKeyboardProtocolTests`（6 例） |

缺陷 B 决策（TASK142 §三）：**接受为终端层限制** —— U+FFFD 在进入进程前的 stdin 字节里已存在，
应用层无法恢复；不切换 Win32 输入通道（全键位/鼠标/粘贴通道回归面过大）。台账已收口。

StreamingPreviewPolicy：TASK153 已真机放行 WT 逐字流式；本任务 ConPTY 双模复验（`task150-stream`）确认
无 `WT_SESSION` 侧门控行为正确（整段落定，无半成品帧）。

## 四、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `KittyKeyboardProtocol`（`ESC[>1u` / `ESC[<u`，WT_SESSION 纯函数门控） | `ReplShell.Run/WriteExit` + `TerminalRestoreGuard` 附加恢复序列 + host `Program` 装配 | ✅ | ✅ 真实 WT：物理 ctrl+shift+p/f 打开对话框并命中（OCR 证据） |
| `TerminalRestoreGuard(extraRestoreSequence)` | 崩溃/退出兜底路径 | ✅ | ✅ 单测 + 真机退出后 WT keybindings 恢复原字节 |
| WT GUI 自动化基建（`EnumWindows` 差集 / PrintWindow+OCR / SendInput Unicode/鼠标） | `.xxx/task151_wt_keys.py` / `.xxx/task152_wt_hover.py` | ✅ | ✅ 本轮全部 WT 取景由它产出 |

## 五、回归

| 套件 | 结果 |
|------|------|
| `NativeTui.Tests` | 3393/3393 通过（当时基线；TASK160/161 后当前稳定基线为 3395。新增 kitty 策略 6 + guard 附加序列 1） |
| `NativeTui.Host.Tests` | 186/186 通过 |
| `Verify-NoLockPrimitives.py` | 通过（28 文件 / 64 处存量，无新增锁） |
| `jcc` Debug 构建 | 0 警告 0 错误 |

<!-- 🤖 Auto Decision: 2026-11-30 -->
<!-- 决策: kitty 键盘协议仅在 WT_SESSION 非空时启用（而非全平台默认开启） -->
<!-- 原因: 目标缺陷只存在于 WT 折叠 ctrl+shift；其它终端保持旧编码可避免不必要的输入通道行为变更（开关面最小化），且策略以纯函数注入便于测试 -->
<!-- 替代方案: 全平台默认启用（回归面大）；继续依赖用户改 WT keybindings（不解决编码层歧义，物理键仍不可达） -->
<!-- 验证: 真实 WT 物理按键 QuickOpen/GlobalSearch 双对话框命中 + 3393 单测绿 ✅ -->

<!-- 🤖 Auto Decision: 2026-11-30 -->
<!-- 决策: WT 读屏放弃 UIA，改 PrintWindow 截图 + WinRT OCR（行级 bbox 供鼠标落点） -->
<!-- 原因: 当前 WT Preview 的 UIA 树不再暴露 Document/TextPattern（NO_DOCUMENT，含 STA 模式），OCR 是唯一可自动化的真实界面读取通道 -->
<!-- 替代方案: 重装/切换终端版本（改变用户环境，不可取）；纯像素断言无文本语义（无法验证内容命中） -->
<!-- 验证: QuickOpen/GlobalSearch 文本与 hover 行 bbox 全部由 OCR 产出 ✅ -->
