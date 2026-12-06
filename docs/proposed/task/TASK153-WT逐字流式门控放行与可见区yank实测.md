# TASK153 — WT 逐字流式门控放行与 cursor-up 视口 yank 真机实测
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 目的：验证 Windows Terminal（WT）是否与 conhost 一样存在 cursor-up 视口 yank；以 400 行真实流式回复观察可见区，确认无 yank 后放行 WT 逐字流式，同时保留 conhost 禁用保护。
> 关联：TASK142（GIF 动画取证与「待决策」项）、TASK069 #13（`StreamingPreviewPolicy` 初始门控）。

## 一、实验方法（真实终端，非 mock 断言）

| 环节 | 做法 |
|------|------|
| 终端 | 独立 `wt.exe` 新窗口，`WT_SESSION` 由终端注入（实测非空）；窗口移到离屏 `-2000,100`，用 `PrintWindow(PW_RENDERFULLCONTENT=2)` 抓客户区，不依赖置顶/可见 |
| 流式源 | OpenAI MockServer（9911）默认回复 400 行 `ROW001…ROW400`，按空格分片、每片 20ms、服务端逐片 flush |
| 临时代码 | 仅把 `StreamingPreviewPolicy` 从「Windows 一律禁」临时改成「WT_SESSION 非空放行」，其余不动；验证后按正式改动提交 |
| 观察通道 | UIA `TextPattern.GetVisibleRanges()` 每 0.4s 采样当前可见区，提取 `ROWnnn` 首/末行；同时录 8fps GIF + 10fps 原尺寸 PNG 序列 |
| 判据 | 若发生 yank，可见区首行会从当前滚动位置**跳回 `ROW001`/scrollback 顶部**（末行仍可能继续增长）；正常跟随底部则首/末行同步递增，最后停在 `ROW379..ROW400` |

脚本（均在 `.xxx/tui-visual/`）：`wt-run-yank2.ps1`、`read-visible.ps1`、`record-gif.ps1`、`record-png.ps1`、`wt-send.ps1`。

## 二、实测结果（两轮独立会话）

### 轮次 1：400 行 / 18s 采样（`visible_yank_stream.json`）

| 采样时刻 | 可见首行 | 可见末行 | 可见行数 |
|---------|---------|---------|---------|
| T+3.61s | ROW001 | ROW014 | 14 |
| T+4.64s | ROW027 | ROW048 | 22 |
| T+6.18s | ROW075 | ROW096 | 22 |
| T+9.76s | ROW191 | ROW212 | 22 |
| T+13.32s | ROW305 | ROW326 | 22 |
| T+15.87s | ROW377 | ROW400 | 24 |
| T+17.90s | ROW377 | ROW400 | 24（已 idle） |

### 轮次 2：干净会话复验（`visible_yank2_stream.json` / `visible_yank2_after.json`）

| 采样时刻 | 可见首行 | 可见末行 | 可见行数 |
|---------|---------|---------|---------|
| T+4.16s | ROW001 | ROW013 | 13 |
| T+5.00s | ROW020 | ROW041 | 22 |
| T+8.28s | ROW124 | ROW145 | 22 |
| T+11.55s | ROW230 | ROW251 | 22 |
| T+15.63s | ROW360 | ROW381 | 22 |
| 完成后 | ROW379 | ROW400 | 22 + idle footer |

**结论**：两轮全程首/末行同步递增，没有任何采样出现首行跳回 `ROW001` 或视口整体上移；流结束停在末尾。**WT 不存在 conhost 的 cursor-up yank**。

## 三、动画与重绘复核

- 录制 `wt-stream-yank.gif`（8fps / 16s / scale 0.7 / 11,042,287 bytes）与 `pngseq-stream2`（10fps / 161 帧 / 1113×627）。
- 底部裁切条 `stream2-bottom-grid.png`（帧 30/50/70/90/110/130，y490..627）显示输入框上/下边框、`esc 打断` footer 位置逐帧一致；变化只在 spinner 行（`❋ Newspapering…` 字形/阶段文本）。
- `pngseq-diff.ps1` 差分显示流式期变化集中在正文区与 spinner 行；底部区域的差分计数包含 WT 滚动条滑块，但输入框边框、prompt、`esc 打断` 页脚的位置逐帧一致，未见整块位移。
- 帧 `f070.png`（正文 ROW086..107 + spinner）与 `f150.png`（正文 ROW342..363 + spinner）确认视口持续跟随底部，输入框始终固定在窗口底部。

## 四、代码改动

`native_tui/src/NativeTui.Core/bridge/StreamingPreviewPolicy.cs`：

```csharp
// 旧：Windows 或 WT_SESSION 一律禁
!reducedMotion && !isWindows && string.IsNullOrEmpty(wtSession);

// 新：仅 Windows conhost（无 WT_SESSION）禁；WT 放行
!reducedMotion && (!isWindows || !string.IsNullOrEmpty(wtSession));
```

`native_tui/src/NativeTui.Core/repl/ReplShell.cs` 注释同步：Windows conhost 禁、WT 按 `WT_SESSION` 放行。

**与基准的差异**：`ink/terminal.ts:177` 把 `win32 || WT_SESSION` 都判为 yank bug；本项目保持 conhost 保护，但以真机证据对 WT 例外放行。差异不是实现漂移，而是基准假设在 WT 上不成立，且已由两轮可见区采样证伪。

## 五、测试

- 红：`StreamingPreviewPolicyTests` 先按新契约断言 `isWindows:true, wtSession:"abc"` → `true`；旧实现 2 例失败（`Expected True / Actual False`）。
- 绿：改策略后 7/7 通过。
- 回归：`NativeTui.Tests` 3385/3385；`NativeTui.Host.Tests` 186/186。

## 六、验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `StreamingPreviewPolicy.ShouldAllowStreaming`（WT_SESSION 放行、conhost 仍禁） | `ReplShell` 构造 `ReplBridgeDriver.allowStreamingText` | ✅ | ✅ 真实 `jcc.exe` + WT 两轮 400 行流式，UIA 可见区全程跟随底部无 yank（`visible_yank_stream.json` / `visible_yank2_stream.json`） |
| `StreamingPreviewPolicyTests` 新契约（7 例） | CI 单元测试 | ✅ | ✅ 红 2 失败 → 绿 7/7 |
| GIF / PNG 动画取证 | TASK142 视觉验收链路 | ✅ | ✅ `wt-stream-yank.gif`（8fps）、`pngseq-stream2`（161 帧原尺寸）与底部条带 |
| conhost 保护不回退 | `StreamingPreviewPolicy` 对无 `WT_SESSION` 的 Windows 仍返回 false | ✅ | ✅ 单测 `isWindows:true, wtSession:null → false` |

## 七、证据文件

- `D:\project\w4\.xxx\logs\tui-visual\wt-stream-yank.gif` — 干净会话 400 行流式动画（8fps / 16s / 11.0MB）
- `D:\project\w4\.xxx\logs\tui-visual\yank-stream.gif` — 第一轮含启动调试行（8fps / 18s）
- `D:\project\w4\.xxx\logs\tui-visual\pngseq-stream2\f000.png…f160.png` — 原尺寸帧（1113×627）
- `D:\project\w4\.xxx\logs\tui-visual\stream2-bottom-grid.png` — 输入框/footer 底部条带（6 帧）
- `D:\project\w4\.xxx\logs\tui-visual\visible_yank_stream.json` — 轮次 1 可见区采样
- `D:\project\w4\.xxx\logs\tui-visual\visible_yank2_stream.json` / `visible_yank2_after.json` — 轮次 2 流式期/完成后采样
- `D:\project\w4\.xxx\logs\tui-visual\yank-frames\frame-090/100/130.png` — 首轮关键整帧

<!-- 🤖 Auto Decision: 2026-11-29 -->
<!-- 决策: WT_SESSION 非空即放行逐字流式，conhost（无 WT_SESSION）继续禁用 -->
<!-- 原因: 两轮真机 400 行流式，UIA 可见区首/末行同步递增到 ROW400，无 cursor-up 视口 yank；基准 terminal.ts 的 win32||WT_SESSION 假设在 WT 上不成立 -->
<!-- 替代方案: 继续一律禁用（丢失 WT 动画体验）；仅按 isWindows 放行（会把 conhost yank bug 放回来） -->
<!-- 验证: 策略红→绿 7/7 + NativeTui.Tests 3385/3385 + Host 186/186 + WT 真机 GIF/可见区采样 ✅ -->
