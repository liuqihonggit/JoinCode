# FIX018. 桌面坐标 DPI 虚拟化与光标落点无校验

- 状态：completed
- 日期：2026-12-22
- 关联：TASK342（computer use 补齐）；ADR 0032（Win32 P/Invoke）

## 现象

用户反馈鼠标点击"不太准确"，怀疑屏幕像素与系统缩放存在差异。既有实现中：

- `SetCursorPos` 的返回值（BOOL）被当作成功判据，但落点是否等于目标从未核对；
- jcc 宿主与 `jcc-tool-media.exe` 均未声明 DPI 感知，处于 DPI-unaware 状态；
- 真机验收只看工具自报"成功"，没有对光标落点独立取证。

## 根因

1. **DPI 虚拟化错位**：DPI-unaware 进程在非 96 DPI 缩放下，`GetSystemMetrics(SM_CXSCREEN)` / `GetCursorPos` / `SetCursorPos` / `BitBlt` 全部走虚拟化逻辑坐标。150% 屏上 `GetSystemMetrics` 报 1280×720（逻辑），而物理屏是 1920×1080——截图坐标与 UI 元素物理坐标存在 1.5 倍错位。
2. **静默偏移**：`SetCursorPos` 在坐标越界、`ClipCursor` 限制或朝虚拟化坐标系写入时，可能"调用成功但落点不同于目标"，旧实现不核对就继续点击，且工具仍输出"成功"。
3. **无诊断工具**：没有输出屏幕指标/DPI 感知级别/四角回读的探针，坐标系问题只能靠猜。

## 修复

- **DPI 感知统一物理像素**：新增 `DpiAwareness.Enable()`（`SetProcessDpiAwarenessContext(PerMonitorV2)` → `SetProcessDpiAwareness(PerMonitor)` → `SetProcessDPIAware()` 三级降级；`User32NativeMethods` 承载 P/Invoke）。jcc 入口（`Program.Main` 首行）与 media CLI 入口调用。此后 `GetSystemMetrics`/`GetCursorPos`/`SetCursorPos`/`BitBlt` 同用物理像素。
- **光标落点回读校验**：`Win32DesktopInputService.MoveCursorVerified`——`SetCursorPos` 后 `GetCursorPos` 回读，与目标比对；不符返回 `CoordinateMismatch(target=(x,y),actual=(ax,ay))`。覆盖 `MoveToAsync` / `ClickAsync` / `DragAsync`（起点） / `ScrollAsync`。CLI 层 `MediaCommands.MoveCursorChecked` 同构，覆盖 `mouse_click` / `mouse_move` / `mouse_drag` / `scroll` / `right_click_menu` / `drag_with_hover` / `multi_click`。
- **开关**：`JccFeatureFlag.CoordinateVerify`（`JCC_COORDINATE_VERIFY`，默认 `true`），`parent: ComputerUseExtended`（子开关仅父开启时生效，JCC-A 第十三条多级）；关闭跳过回读校验（保留旧行为，供二值验收）。
- **探针工具**：`cursor_probe`（MCP，`ComputerUseExtended` 门控）——输出屏幕/虚拟屏/DPI 感知/系统 DPI，四角+中心移动回读（`BuildProbePoints`），还原光标；`withScreenshot=true` 返回带十字标记的截图（`MarkCursorOnPng`）用于目视确认落点。
- **纯逻辑可测**：`IsCoordinateMatch` / `FormatCoordinateMismatch` / `BuildProbePoints` 单测覆盖（不依赖真实桌面）。

## 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `DpiAwareness.Enable()` + P/Invoke | jcc `Program.Main`、media CLI `Program.Main` | 是 | 是：真机 `cursor_probe` 报 `DPI 感知: PerMonitor`（此前全仓无 DPI 声明，为 Unaware） |
| `MoveCursorVerified` 回读校验 | `Win32DesktopInputService` 的 Move/Click/Drag/Scroll | 是 | 是：越界 (3000,3000) 真机返回 `CoordinateMismatch(target=(3000,3000),actual=(1919,1079))`；正常 (500,500) 成功 |
| `JccFeatureFlag.CoordinateVerify` 开关 | `MoveCursorVerified` / CLI `MoveCursorChecked` | 是 | 是：ON=失败报 CoordinateMismatch / OFF=成功（旧行为），真机二值留存 `.xxx/cu-coord-accept/` |
| `cursor_probe` 工具（四角+中心回读） | `DesktopInputToolHandlers`（MCP host） | 是 | 是：真机 `屏幕: 1920x1080；虚拟屏: 1920x1080 @(0,0)；探针: 5/5 一致`；OFF 被拒 |
| `MarkCursorOnPng` 截图标记 | `cursor_probe(withScreenshot=true)` | 是 | 是：移到 (960,540) 后截图可见红色十字圆环落在屏幕中心 |
| 单测：`IsCoordinateMatch` / `FormatCoordinateMismatch` / `BuildProbePoints` | Hands.Tests | 是 | 是：Hands.Tests 全绿（57/57 该过滤集，全量 389+） |

## 验证记录

```text
# 坐标探针（真机）
屏幕: 1920x1080；虚拟屏: 1920x1080 @(0,0)
DPI 感知: PerMonitor；系统 DPI: 96
探针: 5/5 一致
还原光标: (960,540)

# 回读校验二值（真机，越界坐标制造落点偏差）
ON : 移动到 (3000,3000): CoordinateMismatch(target=(3000,3000),actual=(1919,1079))
OFF: 移动到 (3000,3000): 成功

# cursor_probe 开关二值
ON : 正常返回探针文本 + 截图
OFF: isError:true "cursor_probe 已关闭（JCC_COMPUTER_USE_EXTENDED=false）"
```

## 局限与边界

- 本机为 1920×1080、AppliedDPI=96（100% 缩放），无法复现 125%/150% 的 DPI 虚拟化错位；本次通过"声明 PerMonitorV2 使坐标统一物理像素"从根上消除该类错位，100% 缩放下无差异属预期。
- 落点回读不消除**并发位移**（人工在点击瞬间移动鼠标）：若发生，会以 CoordinateMismatch 显式失败而不是静默点偏。
- 截图里的十字是回读坐标的渲染标记，不是系统光标本身。
- 场景最新路径 `desktop_look`/`desktop_zoom` 走四叉树象限，不按像素坐标点选；未在本修复范围改动。
