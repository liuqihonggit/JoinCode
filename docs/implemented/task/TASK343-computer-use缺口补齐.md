# TASK343 — Computer Use 缺口补齐（对齐主流动作集）
<!-- TASK-STATUS
status: completed
evidence:
updated: 2026-12-22
-->

- 状态：已完成（B1—B5 全部真机二值验收通过；Claude 17 成员全量对齐）
- 日期：2026-12-22
- 目标：以主流 computer use 动作集为参照系，补齐 jcc 桌面操作能力的真实缺口；每条缺口经真机「关闭→开启」二值验收，不新增重复实现。

## 背景：为什么是"补齐"而非"从零实现"

用户诉求是实现 computer use（AI 操作电脑界面）。核查发现 jcc **已具备**该能力且经过真机验收（ADR 0032、TASK139）：

- 规范层：`IDesktopInputService` / `Win32DesktopInputService`（SendInput）+ `DesktopInputToolHandlers`（`[McpTool]`）。
- CLI 层：`modules/tools/cli_nodes/groups/media`（`MediaCommands.cs` + `MediaNative.cs`），`tool_catalog.yaml` media 组 60 工具。
- 视觉层：四叉树（`quadtree_*`）、`detect_ui_elements`、`desktop_zoom`、`show_desktop_overlay` 等。
- 进程/窗口层：`start_process` / `list_processes` / `focus_window` / `move_window` / `close_window`。
- 验收证据：TASK139 用 jcc 自带工具反向操作 `jcc.exe`，修 4 项真机缺陷，跨域回归 6197/6197 全绿。

因此本任务**不重复造轮子**，只补经差集确认的真实缺口。

## 参照系与差集（网络取证 2026-12-22）

参照系取三家公开动作集：Anthropic `computer_toolset_20260801`（17 成员）、OpenAI CUA `ComputerAction`（9 动作）、微软 UFO² / Windows 365 for Agents MCP（桌面族）。

| 动作类别 | Claude | OpenAI | 微软 | jcc 现状 | 判定 |
|---|---|---|---|---|---|
| 截图 / 区域放大 | screenshot/zoom | screenshot | take_screenshot/zoom_region | screenshot/desktop_zoom/quadtree_zoom | 齐 |
| 单击/双击/三击/右键/中键 | left/right/middle/double/triple_click | click(button)/double_click | click(clickCount) | mouse_click(action=含 triple_click) + [McpTool triple_click] | 齐（B5 补齐三击） |
| 移动/拖拽/按下松开 | mouse_move/left_click_drag/down/up | move/drag | move_mouse/drag_mouse | mouse_move/mouse_drag/drag_with_hover/multi_click | 齐 |
| 等待 | wait | wait | wait | wait_for_idle（智能等待） | 齐 |
| 光标位置 | cursor_position | — | get_cursor_position | look_at_cursor | 齐 |
| 窗口/进程/启动 | 扩展工具集 | — | list_windows/activate_window | focus_window/move_window/close_window/list_windows/list_processes/start_process/kill_process | 齐（超出核心集） |
| **滚轮** | scroll(方向+量) | scroll(scroll_x/scroll_y) | wheel_mouse_input | **无**（两条链均无 MOUSEEVENTF_WHEEL） | **缺** |
| **长按** | hold_key(duration) | — | — | **无** | **缺** |
| **按键重复** | key(repeat) | — | — | key_press 无 repeat | **缺** |
| **剪贴板读写** | 扩展集 read/write_clipboard | — | 桌面族含 clipboard | IClipboardService 已实现但**未暴露工具** | **缺** |

结论：真实缺口 5 项 —— scroll、hold_key、key repeat、通用剪贴板工具、triple_click。前四项由 B1—B3 补齐，triple_click 由 B5 补齐。网络取证二次核对（Claude computer_toolset_20260801 完整 17 成员、OpenAI ComputerAction 9 动作）确认：triple_click 是 Claude 独立成员且无次数参数，multi_click 无法精确替代，故纳入补齐；至此 17/17 全量对齐。

## 架构约束（不可绕过）

jcc 桌面输入存在**两套平行实现**，两者都要补，保持行为一致；本次**不合并重构**（独立议题，风险过大）：

1. 规范层：`MouseAction` 枚举 + `IDesktopInputService` + `Win32DesktopInputService` + `NativeConstants` + `DesktopInputToolHandlers`。
2. CLI 层：`MediaCommands.cs` + `MediaNative.cs` + `node.yaml` + `help.txt` + `tool_catalog.yaml`。

所有新行为走 `JccFeatureFlag` 开关（ADR 0213 / JCC-A 第十三条），默认值与环境变量登记到 `flags.yaml`；时长/增量阈值登记到 `params-*.yaml`，禁止硬编码。

实操注意：全解决方案增量编译可能不重建 `jcc-tool-media.exe`（help.txt/policy 是内嵌资源），导致"计数已更新但工具不识别"。每次改 media CLI 后必须显式 `dotnet build modules/tools/cli_nodes/groups/media/jcc_tool_media.csproj`，再刷 trust、重建宿主。B5 借此发现并修复了 B2 遗留的 `HoldKeyAsync` async 返回 `Task.FromResult(2)` 编译错误（此前一直被增量编译掩盖）。

## 分批方案（条例第四十三条）

| 批次 | 内容 | 退出判据 |
|---|---|---|
| B1 | scroll（规范层 + CLI 层 + 注册 + 开关 + 关键测试） | 编译 0 错；真机滚动方向/增量正确；关→开二值证据 |
| B2 | hold_key + key repeat | 编译 0 错；真机时长/次数正确；二值证据 |
| B3 | 剪贴板读写工具（复用 IClipboardService） | 编译 0 错；真机写入→读回一致；二值证据 + 安全策略确认 |
| B4 | 全量编译 + 关键点测试 + 真机汇总 + 提交 | 全绿；四列表"已验收"列填实；w3 分支提交 |
| B5 | triple_click 三击（双链 + 独立工具 + action 参数 + 注册 + 回退可观察） | 编译 0 错；真机 ON=成功/OFF=拒绝；回退路径可观察；17/17 对齐 |

前批通过再进下一批。

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| scroll：MouseAction.Wheel + NativeConstants.WHEEL + IDesktopInputService.ScrollAsync + MediaCommands.scroll | DesktopInputToolHandlers / media CLI | ✅ | ✅ 真机 ON=成功/OFF=已关闭，.xxx/cu-scroll-accept/ |
| hold_key + key repeat：接口与双链实现 | key_press / hold_key 工具 | ✅ | ✅ 真机 hold ON=成功/OFF=已关闭；repeat ON=x3/OFF=x1，.xxx/cu-hold-accept/ |
| clipboard_read/write：包装既有 IClipboardService | ClipboardToolHandlers（MCP host） | ✅ | ✅ 真机写入→读回一致；关闭侧拒绝且不污染，.xxx/cu-clip-accept/ |
| triple_click：MouseAction.TripleClick + ExtraClickCount + CLI MouseAct.TripleClick + 双链独立工具 | DesktopInputToolHandlers / media CLI | ✅ | ✅ 真机独立工具 ON=成功/OFF=拒绝(rc=1)；action 路径 OFF 显示"已回退"，.xxx/cu-triple-accept/ |
| 开关登记与二值证据 | flags.yaml + JccFeatureFlags + JccFeatureFlag | ✅ | ✅ ComputerUseExtended 四组二值证据齐全 |

手动 exe 验收规范：ADR 0080。二值开关验收：JCC-A 第十三条 / ADR 0243。
