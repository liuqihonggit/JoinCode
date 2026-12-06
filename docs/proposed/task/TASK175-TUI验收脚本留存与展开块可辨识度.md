# TASK175 — TUI 验收脚本留存与展开块可辨识度
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接：[TASK146](TASK146-鼠标交互面真机验收与工具输出保全文修复.md)（鼠标交互真机验收）、[TASK170](TASK170-P5-纵深防御验收基座与GIF录制.md)（纵深防御脚本基座）
> 目的：① 把真机 TUI 验收脚本纳入版本控制并登记用途；② 修复「ctrl+o 展开后内容在消息流里分不清」的可辨识度问题。

## 1. 为什么需要这一轮

ZCode 会话 `2b33c575` 停在「合成鼠标记录不会被 conhost 转成 VT 输入序列，鼠标要直接写 SGR」这一点。
接手后发现两类遗留：

- **验收工具缺口**：驱动器的 SGR 终点符错误（无按钮移动 b=35 发了 `m`，被解析成 Release），hover 永远不生效；
  能力组合验收把 D-ToT 前置检查的确定性短路（exit=0）误判成失败。
- **可辨识度缺口**：ctrl+o / 点击展开后，工具输出、CoT、错误正文与周围消息同为默认色，用户「真的分不清」。

产品侧的缺陷（round_gate 未进 base.yaml、引擎启动失败不可见、工具结果 64K 全文保留）已在既有提交中修复，本轮不改产品逻辑，
只做**验收工具留存**与**展开块视觉**。

## 2. 脚本留存清单

### 2.1 已提升到版本控制（`non_deliverables_tools/scripts/tui_acceptance/`）

| 脚本 | 用途 | 关键调用 | 产物 |
|---|---|---|---|
| `tui_driver.py` | 真机 TUI 驱动器：独立控制台启动 jcc，投递真实键鼠（键盘走 CONIN$ INPUT_RECORD，鼠标直写 SGR DEC 1006），截图/录屏/屏幕缓冲取证 | `launch --cols 0 --lines 0 --cwd DIR --env K=V -- <jcc args>`；`type/key/click/hover/wheel`（Ctrl 组合键走控制字符记录）；`shot out.png`；`record out.mkv SECS`；`attr ROW [W] [--raw]` 读行文本/下划线位；`bg ROW` 读背景索引；`px X Y` 采样像素（底色验证）；`place/kill` | `.xxx/tui/pid.txt`、`shots/*.png`、`*.mkv` |
| `mock_llm.py` | 确定性 Mock LLM 端点，给 TUI 喂固定工具往返；`MOCK_SLOW` 制造工具活动窗口供键鼠测试 | `MOCK_SLOW=6 python -I mock_llm.py 18150 rich`（场景：`rich` / `plain` / `diff`，diff 走 read→edit 产 structuredPatch） | `.xxx/tui/mock-requests.jsonl`、`mock-server.out` |
| `Test-TuiTranscriptDiff.ps1` | diff 分区真机验收（TASK179）：增行绿/删行红/上下文不着色/色相差 ≥60° | `pwsh -File Test-TuiTranscriptDiff.ps1 -Port 18260` | `.xxx/logs/acceptance/<run>/TUI-DIFF-*/` |

两者路径可移植：自动向上找 `.git` 定位工程根；`JCC_REPO` / `JCC_TUI_WORK` / `JCC_FFMPEG` 可覆盖。
原始工作副本仍在 `.xxx/tools/`（被 `.gitignore` 忽略），提升后的副本是交付基准。

### 2.2 纵深防御套件（已在版本控制，`non_deliverables_tools/scripts/acceptance/`）

`Run-Acceptance.ps1` 总入口 + `Invoke-ExeProbe.ps1` / `Test-{Lifecycle,SwitchEarlyExit,TimeRollback,MockStreams,FaultInjection,ResourceErrors,TuiBounds,CapabilityComposition}.ps1`
+ `attack_cli.py`（CLI 攻击面）+ `Record-RunGif.ps1`（FFmpeg gdigrab 录制）+ `Invoke-MockEndpoint.ps1` / `Acceptance.Common.ps1` 基座件。
详见 [TASK170](TASK170-P5-纵深防御验收基座与GIF录制.md) §2 脚本清单与 §7 验收结果。

### 2.3 一次性诊断脚本（保留在 `.xxx/tools/`，不提升）

`patch_driver*.py`、`ctrl_probe.py`、`console_dump.py`、`bench-gdigrab.ps1`、`dl_segments.py`、`findtitle.py`、`launch_exp.py`、
`winfix.py`、`winlist.py`、`clientrect.py`、`deskcheck.py` —— 均为定位单个问题时的临时探针（如窗口坐标标定、FFmpeg 抓帧测速）。
它们随 `.xxx/` 被 gitignore，但**物理留存**，需要复现时可直接读用；本轮不把它们列为交付件，避免版本库混入一次性工具。

## 3. 修复一：验收工具

### 3.1 SGR 鼠标终点符

`send_mouse()` 修复：`term = "m" if kind == "release" else "M"`。
无按钮移动 b=35 必须发 `M`；发 `m` 会被 `KeyPressParser.SgrMouseKind` 解析成 Release，hover 分派收不到 Move。

取证：`attr` 子命令读屏幕缓冲属性位——hover 前注入行 `underline_cells=0`，hover 后 `underline=0..57(58)`，且只命中该行。
这是不依赖截图时机的客观证据（截图会因慢速 mock 的时序错过活动窗口）。

### 3.2 能力组合 D-ToT 短路误判

`Test-CapabilityComposition.ps1`：`Invoke-CapabilityCase` 新增 `-AllowDtotPrecheckShortCircuit`。
D-ToT 前置检查命中「已有实现痕迹」时不会调用模型，exit=0 与「无凭据 exit=10」等价。
仅对显式声明该语义的 case（P4-CAPS-DEFAULT）放宽为 `ExpectedExitCodes = @(0) + @(10)`，
且要求 stdout 含 `[D-ToT 前置检查]` 证据，否则仍判 FAIL，防止把意外成功当绿灯。
修复后单独复验 10/10 PASS。

### 3.3 新增取证命令

`attr ROW`：读屏幕缓冲整视口，输出每行文本与下划线属性位（0x8000）。
`bg ROW`：读指定行背景色索引。二者共同构成本轮展开块验证的客观取证链。

## 4. 修复二：展开块可辨识度

### 4.1 设计判断

「分不清」只发生在**消息流内原地展开**：全屏转录视图里所有内容都是展开态，不存在混淆。
所以背景块加在消息内展开处，而非全屏转录。Diff 行已有红/绿满行背景，不叠加新底色。

### 4.2 改动

| 文件 | 改动 |
|---|---|
| `Theme.cs` | 新增 `ExpandedBlockBackground`（Dark `rgb(48,72,82)` 深青灰 / Light `rgb(222,240,244)` 浅青），与用户消息灰底、Bash 紫灰、Memory 蓝灰均不同；两套主题都补齐 |
| `MessageRenderer.cs` | 新增 `ExpandedBlockFill`（满行铺底，与 `RenderUser` 灰底同构）+ 四个展开态渲染函数：`RenderExpandedToolResult` / `RenderExpandedToolOutputLine` / `RenderExpandedToolErrorLine` / `RenderExpandedThinkingContent`；CoT 行内段样式叠背景，保留 dim + bold/italic/code 语义 |
| `MessageItems.cs`、`MarkdownMessageItem.cs` | 工具输出 / 错误正文 / CoT 的展开分支改调展开态函数；折叠态调用保持不变（零背景） |

### 4.3 真机取证（不靠单测挡箭牌）

- 屏幕缓冲：展开后工具结果行 9–13 背景索引全为 **11**（青灰），块外行 14 为 **0**（默认黑底）。
- 截图：`.xxx/tui/shots/bg-02-expanded.png` —— `⎿ 1 hello from notes` 到 `</system-reminder>` 呈现整块青灰底，
  与上方黑色对话区、下方黑色状态区对比鲜明。
- 回归测试：`ExpandedBlock_CollapsedNoBackground_ExpandedEveryRowHasDistinctBackground` 断言折叠态无背景、
  展开态每行铺满且与既有块底色互不相同；5 个原 CoT 测试的期望样式同步叠加背景（语义仍在：dim/bold/code 保留）。

## 5. 验收结果

| 项 | 结果 | 证据 |
|---|---|---|
| 完整纵深防御套件 | PASS=67 FAIL=1 SKIP=2；FAIL 项修复后单独复验 **10/10 PASS** | `.xxx/logs/acceptance/20261205-195630/summary.md`、`20261205-200424-*` |
| `NativeTui.Tests` | **3408/3408**（含新增展开块回归测试） | `dotnet test native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj` |
| 构建 | 工程 `-Fast` 全量重建 0 警告 0 错误 | `build/build.ps1 -Fast -NoShutdown -SkipTests` |
| 真机 hover | 屏幕缓冲下划线属性位 0 → 58 | `.xxx/tui/shots/final-*.png` + `attr` 输出 |
| 真机点击展开详情屏 | 打开系统提示词全文第二屏，`q` 退出 | `final-07-click5s.png` |
| 真机展开块背景 | 块内 bg=11 / 块外 bg=0 | `bg-02-expanded.png` + `bg` 输出 |
| GIF | FFmpeg gdigrab 80 帧 / 8s，从启动首帧开始 | `.xxx/records/20261205-200052-run.gif` |

SKIP 两项为 D1/D2a（本机无 LLM 凭据、端点覆盖未生效），属环境限制，非产品缺陷。

## 6. 与 Claude Code 对齐的说明

本机 Claude Code `2.1.332`（`node_modules/@anthropic-ai/claude-code/bin/claude.exe`，385MB 打包二进制），
`claude auth status` 返回 `loggedIn: false`，且历史会话无终端渲染快照，因此**无法真机对照其展开块配色**。
本轮采取的可信替代：

1. 工程 `Theme.cs` 注释明确「语义色键全量对齐基准 `utils/theme.ts` darkTheme/lightTheme（75 键）」，新增键沿用同一命名/取值口径；
2. 展开块布局与既有 `RenderUser` 满行灰底、`RenderChangedDiffLine` 满行背景同构（对齐基准 `MessageResponse.tsx` / color-diff）；
3. 选色避开已有三种块底色，保证「一眼可辨」这个用户诉求，而非追逐无法验证的像素一致。

若后续 Claude Code 可登录，可用 `tui_driver.py shot` 对同一场景双侧取帧，再做逐像素对齐。

## 7. 交付与未决

- 已交付：两个提升后的脚本、展开块实现、回归测试、真机证据、本登记文档。
- 工作区改动：`Test-CapabilityComposition.ps1`、Theme/MessageRenderer/MessageItems/MarkdownMessageItem（产品代码）、
  两个测试文件、两个提升脚本、本文档。**未提交、未 push**，等用户决定。
- 未决：D1/D2a 是否换有凭据环境补验。
