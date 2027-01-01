# TASK414 — 首屏布局收口：LOGO 置顶 / 配置提示迁页脚 / 启动行折行

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条 / 第二十五条（UI 变更须真机截图验收）；NASA 规则 JCC9504（行为变更说明）

## 1. 问题边界

用户真机反馈（Windows Terminal）：
1. 不喜欢 jcc 对话时 LOGO 最上面「有个东西」——启动说明/报错类信息应换到更合适的位置。
2. 自查 WT 使用缺陷并修复。
3. 用 WT 实机观察本机 Claude Code 2.1.332 / Kimi Code 2.12.0 的首屏美感，作为 jcc 视觉改进依据。

实查结果：
- **LOGO 上方两行说明**来自 `modules/apps/native_tui_host/Program.cs` 的 `BuildStartupLines()`：默认紧凑档把 `ConfigSurfaceCatalog.BuildStartupSummary()` 的 `配置: …/settings.yml · auth.yml — /config list 看生效值，/config check 自检` 与固定行 `配置地图与扩展目录说明：/config guide` 追加进启动行；`LifecycleController.SeedContent()` 先种启动行、后种 `BannerItem`，于是两行说明压在 JCC 字标与信息列上方（`引擎启动中…`、`[diag] …` 诊断行同列）。
- **WT 可见缺陷：超宽截断**。`StartupLineItem` 固定高度 1、`Screen.WriteText(..., frame.Right)` 单行右缘硬裁——WT 120 列下首行被切在 `/config chec`（`st413wt-launch.png`），`/config check 自检` 尾部永久不可见；`JCC_DEBUGLOG=1` 的开关诊断行更长，同样被裁。
- **参考产品布局（WT 实机截图）**：
  - Claude Code 2.1.332（`claude-launch-pw.png`）：左上小像素橙标 + 三行 `Claude Code v2.1.332` / `Opus 5.5 · API Usage Billing` / 工作目录；字标上方零内容；未登录、更新提示等告警放输入框下方右侧（红/绿）。
  - Kimi Code 2.12.0（`kimi-launch3.png`）：顶部蓝色欢迎卡片（头像 + `Welcome to Kimi Code!` + Directory/Session/Model/Version），公告/状态行在卡片**下方**；右下状态栏放提示语与 context%。
  - 规律：品牌区贴顶、**字标上方零说明行**；常规提示/告警放主区下方或页脚右侧，而不是压在品牌前面。
- **其余 WT 路径未发现新缺陷**：TASK413 已验证的 OSC 11 主题跟随（深/浅 profile）、`/find`、`/reload-tui`、`/plugin reload` 本轮无回归；本轮 WT 复验默认首屏与 `rich` 回合均正常。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 首屏顺序 | `LifecycleController.SeedContent` 先种 `BannerItem`，再种 `StartupLines` | 字标成为消息列表首项，启动状态/诊断行改列字标下方；直接回应用户「LOGO 最上面有东西」 |
| 默认配置入口位置 | 从对话启动行移出，经 `ReplShellOptions.FooterHint` 投影到 `FooterState.Notification`（右下 dim 常驻短提示）：`配置 /config · 配置地图 /config guide`（唯一来源 `ConfigSurfaceCatalog.BuildStartupFooterHint()`） | 对齐 Kimi 右下提示 / Claude 页脚告警的位置：不占对话区、不压字标，入口仍常驻可发现 |
| 完整配置摘要 | 保留 `JCC_TUI_VERBOSE_STARTUP=1`：在字标**下方**展开 `BuildStartupSummary()` 完整 4 行；默认档不打印 | 配置导航（DSG070）能力不丢，仅把默认首屏还给品牌与对话；verbose 模式同时不显示 footer 短提示（避免重复） |
| 超宽启动行 | `StartupLineItem` 按显示列宽用 `PermissionTextWrap.Wrap` 折行，`MeasureHeight = max(1, 行数)`，Render 逐行同语义色绘制 | 修复 WT 120 列右缘硬裁（`/config chec`）；CJK 按双宽、ASCII 词边界折行，诊断行 Warning 色不丢 |
| banner 上留白 | 保留 `TopMargin=1`（`JCC_NO_BANNER_MARGIN=1` 可关），语义改为字标与终端顶缘的呼吸行 | 对齐 Kimi 欢迎卡片上留白；不再承担「与上方启动行隔开」职责，仅更新注释 |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `LifecycleController.SeedContent` banner 先于启动行 | `ReplShell.SeedContent()` | ✅ | ✅ `StartupLayoutTests.SeedContent_BannerIsFirstItem_StartupLinesFollowBelow`、`Render_StartupStatusLine_AppearsBelowLogo_NoTextAboveBanner` |
| `ReplShellOptions.FooterHint` → `ReplHostState.FooterHint` → `FooterState.Notification` | `LifecycleController.SeedContent` 种子 footer | ✅ | ✅ `SeedContent_FooterHint_ProjectsToFooterNotification`、`SeedContent_WithoutFooterHint_LeavesFooterNotificationNull`、`Render_FooterHint_ShowsBelowBannerInFooterArea`；WT `st414wt-launch.png` / `st414wt-chat.png` |
| `ConfigSurfaceCatalog.BuildStartupFooterHint()` | `Program.CreateConfiguredShellAsync`（默认档 FooterHint） | ✅ | ✅ `StartupLinesTests.BuildStartupFooterHint_PointsToConfigCommands` |
| `Program.BuildStartupLines(bool verboseStartup)`（internal 可测） | `RunInteractiveAsync` 传入 `TuiDisplayFlags.StartupSummaryVerbose` | ✅ | ✅ `StartupLinesTests` 2 条（默认仅引擎状态行不含 `/config`；verbose 顺序 = 引擎行 + 4 行摘要）；WT `st414wt-verbose.png` |
| `StartupLineItem` 折行渲染 | `MessageItems.cs` | ✅ | ✅ `StartupLineRenderTests` 既有 3 条 + `StartupLine_LongText_WrapsWithoutTruncation`、`StartupLine_DiagnosticWrapped_AllRowsUseWarningStyle`、`StartupLine_EmptyText_MeasuresOneRow` |
| `TuiDisplayFlags.StartupSummaryVerbose` 注释同步 | `TuiDisplayFlags.cs` | ✅ | ✅ 默认档与 verbose 真机截图二值对照 |
| 文档计数 | `docs/README.md` task 269 → 270 | ✅ | ✅ `Verify-DocMetadata.py --check-index` |

## 4. 真机验收（Windows Terminal）

环境：Windows Terminal Preview（Campbell 深色 profile），120×36；`python non_deliverables_tools\scripts\tui_acceptance\mock_llm.py 34567 rich`；`python .xxx\tui_accept.py launch <tag> --wt` 启动真实 `jcc.exe`（工作目录 `.xxx/tui`，状态目录 `%TEMP%\jcc-tui-accept\state`）；用 `.xxx\win_capture.py` 按窗口标题 PrintWindow 抓单窗口（避免桌面并发窗口遮挡）。

| 场景 | 截图 | 观察 |
|---|---|---|
| 默认启动 | `.xxx/shots/st414wt-launch.png` | 字标上方零说明行（顶部仅留白呼吸行）；三行信息列正常；输入框下 footer 行 1 `⏵⏵ 全放行 已开启（shift+tab 切换） · ← agents`，行 2 右下 dim `配置 /config · 配置地图 /config guide`——与 Kimi 右下提示同位置；无 `/config chec` 硬裁 |
| 真实回合（`hello`，`rich` mock） | `.xxx/shots/st414wt-chat.png` | 回合进行中（`Read` 工具、`esc 打断`）与完成后 footer 提示仍常驻右下；内容超过视口后正常滚动，无布局回归 |
| 详细档 `JCC_TUI_VERBOSE_STARTUP=1` | `.xxx/shots/st414wt-verbose.png` | 字标仍在最顶；4 行配置摘要列在字标**下方**；第 1 行超宽按词折成两行并完整显示 `/config check 自检`（修复前被裁成 `/config chec`）；footer 不再重复短提示 |

## 5. 验证记录

- `NativeTui.Tests` 全量 → **3615/3615 通过**（基线 3607 + 新增 `StartupLayoutTests` 8 条），日志 `.xxx\logs\test-414-nativetui.log`。
- `NativeTui.Host.Tests` 全量 → **205/205 通过**（基线 202 + 新增 `StartupLinesTests` 3 条），日志 `.xxx\logs\test-414-host-tests.log`。
- `dotnet build modules\apps\cli\JoinCode.csproj -c Debug` → 0 警告 0 错误。
- 文档计数：`docs/README.md` implemented task 269 → 270（`Verify-DocMetadata.py --check-index` 通过）。
- 本地全量 CI 门禁并行 54 项 → **54 通过 / 0 红 / 0 超时**（首轮 `.xxx\logs\gates-parallel-414-1.log`，文档落定后终验复跑 `.xxx\logs\gates-parallel-414-2.log`），含 `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-LineEndings.py`、`Verify-StyleGate.py`、`Verify-NullForgivingBudget.py`（生产 0 / 测试存量与基线一致）。

## 6. 未验证与说明

- **WT 浅色 profile 未重复截图**：本轮只改布局顺序、页脚静态提示与文本折行，未改配色/主题探测链；footer 提示沿用既有 dim 样式，浅色可读性由 TASK413 `st413wtl-*.png` 的 dim 行（原顶部配置说明）同色同字号佐证。
- **WT 窄宽（<80 列）下的 footer 提示**：静态右上对齐写法沿用 `FooterBar` 既有 `RenderRightAligned`；提示 30 列，宽屏（验收 120 列）完整显示，窄屏行为与既有 footer 右列通知一致，未单独窄窗口截图。
- **`JCC_DEBUGLOG=1` 诊断行 WT 实拍**：折行与 Warning 分色由 `StartupLineRenderTests` + `StartupLine_DiagnosticWrapped_AllRowsUseWarningStyle` 锁定；其位置随启动行统一移到字标下方。
- **启动失败错误流未新增改动**：`ErrorMessageItem` 原本就在 banner 下方的对话流内（`ReplBridgeDriver` AddMessage），本轮仅保证 banner 之前不再有启动说明行。

<!-- 🤖 Auto Decision: 默认档把配置入口从对话启动行迁到 footer 右下常驻短提示（FooterState.Notification 静态槽，由 ReplShellOptions.FooterHint 注入），而不是继续保留在字标下方两行；原因: 用户明确反感首屏品牌上方有说明文字，参考 Claude Code / Kimi Code 均把常规提示/告警放页脚或主区下方；配置入口仍常驻可发现且不占对话区，完整 4 行摘要保留在 JCC_TUI_VERBOSE_STARTUP=1；替代方案: 仅交换顺序把两行配置说明放到字标正下方（否决，首屏仍显嘈杂且与参考差异大）；验证: StartupLinesTests 2 条 + StartupLayoutTests footer 3 条 + WT 默认/verbose 二值截图。 -->
<!-- 🤖 Auto Decision: StartupLineItem 改为按显示列宽折行而不是截断加省略号；原因: 配置路径/自检命令是不可省略的说明信息，省略号会让尾部命令永久不可见；折行后完整可达且高度随宽度自适应；替代方案: 保持单行硬裁（否决，即本次要修的 WT 缺陷）；验证: StartupLayoutTests 折行/样式/空行 3 条 + WT verbose 截图（st414wt-verbose.png）。 -->
