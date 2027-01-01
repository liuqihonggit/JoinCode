# TASK419 — 超多 TUI 优化：主题库扩展 / 状态栏对齐 / 宽屏居中对话列 / 问答标签与审批提示

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条 / 第二十五条（UI 变更须真机截图验收）；NASA 规则 JCC9504（新增行为走开关、常量/原始类型门禁）

## 1. 问题边界

- **用户要求**：做一轮「超多 TUI 优化」，用蜂群并行研究并照抄优秀终端 UI 设计（主题、状态栏、宽屏布局、问答/审批面板等）；蜂群不得执行编译，由主代理统一编译、测试、真机二值验收、补齐遗漏并提交 PR。
- **调研来源**：
  - Kimi Code CLI changelog（`https://www.kimi.com/code/docs/kimi-code-cli/changelog.html`）：多问题问答 Tab 导航/已答-当前-待答状态、数字快捷键提示、用户消息摘要（本轮仅纳入问答 Tab，摘要未实装并移除预留参数，见决策）。
  - Codex CLI TUI 更新：状态栏对齐（left/center/right/spread）、`tui.max_conversation_width` 宽屏对话列限宽居中。
  - 配色参考：Catppuccin / Tokyo Night / Nord / Rosé Pine / Gruvbox。
- **改造前缺口**：
  - `ThemeSelection` 已登记 `dark-daltonized`/`light-daltonized`/`dark-ansi`/`light-ansi`，但 `Resolve` 命中时全部回退 Dark，等于四套色板未落地；缺现代配色主题。
  - 自定义状态栏仅支持整体右对齐；`/statusline` 只有 on/off/format，无对齐控制。
  - 超宽终端（例如 150/160 列）对话列铺满全宽，阅读行宽过长；缺 `max_conversation_width` 限宽居中。
  - 多问题问答弹窗无题号标签栏、无左右切题；审批弹窗提示缺「数字键/方向键/Enter」且上下文提示在窄屏会被挤出。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 主题库补齐 | 落地 4 套旧占位色板（daltonized 用 Okabe-Ito 色盲友好色相；ansi 用 ANSI 16 色 `FromAnsi256(0..15)` 语义映射） | 消除「名字可选但全部回退 Dark」的假主题 |
| 新增自适应主题 | 新增 5 套：`catppuccin`(Mocha/Latte)、`tokyo-night`(Night/Day)、`nord`(Polar Night/Snow Storm)、`rose-pine`(Main/Dawn)、`gruvbox`(Dark/Light)，`/theme` 可选名 7→12 | 对齐社区高认可配色；按终端深浅/时段自动选亮暗变体，亮变体显式设 `CanvasBackground` |
| 主题双通道 | `ThemeKind` 新增 5 个 `[EnumValue]` 与中英文标签；`ConfigKeyRegistry` theme Options、`ThemeSelection.Names`、`/theme` 参数同步 12 名 | 配置枚举补全、引擎校验、TUI 解析三方一致 |
| 状态栏对齐 | 新增设置键 `statusline.align`（默认 `right`=旧行为；Options `left/center/right/spread`）；`/statusline align <...>` 查询/设置/非法值拒绝不写配置；`StatusLineRowLayout.Layout` 纯函数处理 Left/Center/Right/Spread，Spread 按 `\|` 分段并用 `RuneWidth` 计算宽字符，余数摊前几个间隔；总宽超帧或单段时降级紧凑拼接（单空格放不下则去空格，仍越界由渲染层右对齐裁剪） | 默认值保旧行为；布局算法独立可测，避免状态栏与 footer 右列耦合 |
| 状态栏接线 | `Program.cs` 读 `statusline.align` → `SessionUiPreferences` → `ReplHostState` → `UiStateController.SyncStatusLine` → `FooterState.StatusLineAlignment` → `FooterBar.RenderAlignedRow` | 与既有 format/enabled 配置链一致；会话内不热刷新（既有 format 同限制） |
| 宽屏限宽居中 | 新增 TuiParam `Layout.MaxConversationWidth` 默认 `120`（`0` 关闭，`JCC_TUI_PARAM_LAYOUT_MAXCONVERSATIONWIDTH=0` 可按次关闭）；`ConversationColumnLayout.Resolve(columns, maxWidth, hasWorkspacePane)` 仅在未分栏且 `columns > maxWidth > 0` 时返回 `XOffset=(columns-maxWidth)/2`、`Width=maxWidth`，否则 `XOffset=0/Width=columns` 与旧布局逐字节等价 | 抄 Codex `tui.max_conversation_width`；保留 TuiParam 二值开关；工作区分栏时不压缩主列 |
| 宽屏消费面 | 主列矩形贯穿消息区、建议框、输入框、排队/后台任务/帮助面板、操作条、footer（paddingX=2 内缩）、命中矩形、`MeasureContentHeight`/`TailHeightOf`/`InputCursorPos`/`MainWidth`；`ReplView.MainXOffset` 供 `RenderController.RenderFullscreenFrame` 修正光标列；inline 帧不加偏移 | 保证视觉居中同时鼠标命中/光标位置/滚动高度一致 |
| 问答标签栏 | 新增 TuiParam `AskQuestion.ShowTabs` 默认 `1`（`JCC_TUI_PARAM_ASKQUESTION_SHOWTABS=0` 可关）；题目数 >1 且开启时在标题与描述间渲染一行：已答 `✓ n` Success、当前 `[n]` Suggestion、待答 `n` Dim；短标题取 Header 回退 Question，按剩余总宽均分预算 `TruncateToWidth`（带 `…`），整排超宽降级纯序号；关闭/单题与旧形态逐字符一致 | 抄 Kimi 多问题 Tab；默认开且可关；预算分摊避免多个长标题各自撑满导致整排降级 |
| 问答题键位 | `←/→` 切换题目（首末 clamp 不环绕，切题重置本题焦点、保留多选 Answers）；底部提示新增 `数字键 直选` 与多题 `←/→ 切换题目`，并调整顺序确保 60 列内箭头提示可见 | 原左右键未绑定；数字键直选降低问答成本 |
| 审批弹窗提示 | `PermissionRequestItem.RenderEscHint` 上下文键位（`ctrl+e` / `Tab`）优先渲染，其后追加 `数字键 快速选择 · ↑↓ 选择 · Enter 确认` | 窄终端先保住场景相关提示，通用提示随后；既有 48 列测试逐字断言保持兼容 |
| 清理未消费预留 | 删除 `Transcript.UserMessageSummary` 占位 TuiParam（研究中的「用户消息摘要吸顶」本轮未实装，避免 /status 类误导与门禁报未消费） | 参数目录门禁要求每个 TuiParam 有消费点；未实装能力不伪装开关 |
| 生成物与策略 | 重新生成 `modules/tools/cli_nodes/groups/slash/help.txt`、`docs/reference/slash-commands.md`、`docs/reference/params.md`；`resources/tools/policies/slash.yaml` 为 `/statusline` 补 `value` 参数 allow，并用 `Generate-CliToolPolicies.py --trust-only` 同步 `resources/tools/policy_trust.yaml` 哈希 | 生成物禁止手改；有参必有授权项；策略内容与信任目录哈希必须一致；文档计数 TUI 参数 119→121、task 274→275 |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `Theme.cs` 4 套补齐 + 5 组自适应亮暗色板；`ThemeSelection.Resolve/ResolveAdaptive` | `ThemeSelection`、`ThemeKind`、`ThemeCommand`、`ConfigKeyRegistry`、`LocalizerInitializer.Host` | ✅ | ✅ `ThemeContrastTests`、`ThemeGoldenTests`、`ThemeSelectionTests`、`ThemeSelectionAutoTests`、`ThemeCommandTests`（Composition + Host）、`NativeTui.Host.Tests`；真机 `theme-list.png` 显示 12 名，`theme-catppuccin/tokyo-night/nord/rose-pine/gruvbox/dark-daltonized/dark-ansi/dark.png` 逐一切换有色差 |
| `StatusLineRowLayout` 纯函数 + `StatusLineAlign` 枚举/配置键/`/statusline align` | `FooterBar.RenderAlignedRow`、`FooterState`、`ReplHostState`、`UiStateController`、`Program.cs`、`StatuslineCommand`、`ConfigKeyRegistry`、`StatusLineSettings` | ✅ | ✅ `StatusLineRowLayoutTests`、`StatusLineAlignmentFooterTests`、`StatuslineCommandTest`；真机 `statusline-config.png`（命令回显对齐 spread）、`statusline-spread.png`（三段 spread）、`statusline-right.png`（right 贴右） |
| `ConversationColumnLayout` + `ReplView.MainXOffset` / 主列矩形限宽 | `ReplView`、`RenderController.RenderFullscreenFrame`、`DialogController` | ✅ | ✅ `WideConversationCenterLayoutTests`、既有 ReplView 快照用例；真机 `wide-on.png`（150 列主列 120 居中，左右各留 15 列）vs `wide-off.png`（`Layout.MaxConversationWidth=0` 贴左全宽） |
| `AskQuestion.ShowTabs` 标签栏 + 宽度预算截断 + `←/→` 切题 + 数字键提示 | `AskQuestionCoordinator`、`AskQuestionDialogItem`、`DialogController` | ✅ | ✅ `AskQuestionTabsTests`（含长标题截断、关闭/单题旧形态、箭头/数字提示、审批提示）；真机 `ask-tabs-on.png`（`[1] 处理范围 2 优先级`）、`ask-tabs-answered.png`（首题答后 `✓ 1 处理范围 [2] 优先级` 且切到第 2 题）、`ask-tabs-switch.png`、`ask-tabs-off.png`（无标签栏旧形态） |
| `PermissionRequestItem.RenderEscHint` 上下文优先+通用提示 | `PermissionRequestItem` / 既有权限弹窗测试 | ✅ | ✅ 5 条既有 Permission 测试 + `AskQuestionTabsTests.Permission_Footer_HasDigitAndDirectionHint` |
| 文档与生成物 | `scripts/generate_slash_cli_node.py`、`Gen-UserReferenceDocs.py`、`Sync-OrgReferenceDocs.py`、`slash.yaml`、`docs/README.md` | ✅ | ✅ `Verify-SlashCommandPolicies.py`、`Verify-FeatureFlagCatalog.py`、`Verify-DocMetadata.py --check-index` 通过 |

## 4. 真机验收（真实控制台窗口）

环境：Windows 本机真实控制台，`tui_driver.py launch --cols 150 --lines 42` 启动 Release `jcc.exe`（`artifacts\bin\JoinCode\Release\net10.0\jcc.exe`），隔离 `JCC_APP_DATA_FOLDER`，本地 mock 上游（`127.0.0.1:18099/18199`）；截图 `cap418.py` 按 `JoinCode` 窗口裁剪，证据目录 `.xxx\realcheck\shots418\`。

| 场景 | 开关 | 截图 | 观察 |
|---|---|---|---|
| 主题列表 | 默认 | `theme-list.png` | `/theme` 输出 12 个名称：`auto dark light light-daltonized dark-daltonized light-ansi dark-ansi catppuccin tokyo-night nord rose-pine gruvbox` |
| 新主题即时切换 | `/theme catppuccin` → `tokyo-night` → `nord` → `rose-pine` → `gruvbox` | `theme-catppuccin.png`、`theme-tokyo-night.png`、`theme-nord.png`、`theme-rose-pine.png`、`theme-gruvbox.png` | 字标/用户消息底/提示色随主题切换；提示「已切换主题: …」 |
| 旧占位色板落地 | `/theme dark-daltonized` → `dark-ansi` | `theme-dark-daltonized.png`、`theme-dark-ansi.png` | 不再回退 Dark，终端配色肉眼可见变化；再切 `dark` 恢复基准 |
| 状态栏对齐命令 | `align spread`（默认配置 `right`） | `statusline-config.png`、`statusline-spread.png`、`statusline-right.png` | 命令回显 `状态栏对齐: spread`；重启后 spread 三段分布在左/中/右，right 三段整体贴右 |
| 宽屏限宽 | 默认 120 → `JCC_TUI_PARAM_LAYOUT_MAXCONVERSATIONWIDTH=0` | `wide-on.png`、`wide-off.png` | on：主列居中，左右留白约 15 列；off：内容贴左铺满全宽 |
| 问答标签栏 | 默认开 → `JCC_TUI_PARAM_ASKQUESTION_SHOWTABS=0` | `ask-tabs-on.png`、`ask-tabs-answered.png`、`ask-tabs-switch.png`、`ask-tabs-off.png` | on：显示 `[1] 处理范围 2 优先级` / 已答后 `✓ 1 处理范围 [2] 优先级`，底部含数字与 ←/→ 提示；off：无题号栏、旧形态仅「问题 1/2」，提示无 ←/→ |

## 5. 验证记录

- `NativeTui.Tests` 全量 → **3730/3730 通过**（首轮 12 失败已修：长标题预算分摊、旧形态断言更新、提示顺序调整、窄屏 StatusLine 紧凑降级与断言修正），trx `.xxx\logs\tui-glow2.trx`。
- `NativeTui.Host.Tests` 全量 → **205/205 通过**。
- `Guard.Config.Tests` 全量 → **1609/1609 通过**。
- `Host.Tests` 全量复跑通过（首轮偶发环境抖动后复跑 0 失败）。
- `Composition.Tests` → **2006/2007**，唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 为本机凭据环境（输出把 `DEEPSEEK_API_KEY` 凭据状态投影到 Hub 用例）导致的既有环境依赖，与本次改动文件无交集。
- `dotnet build modules/apps/cli/JoinCode.csproj -c Release` 通过。
- 生成器：`python scripts/generate_slash_cli_node.py`、`Gen-UserReferenceDocs.py`、`Sync-OrgReferenceDocs.py`、`Generate-CliToolPolicies.py --trust-only` 已执行；`docs/reference/params.md` TUI 参数 115→117，`slash-commands.md` `/theme` 12 值 / `/statusline align` 已更新；`policy_trust.yaml` 的 `cli.slash` 哈希同步，`Verify-ToolNodes.ps1 -DeclarationsOnly` 与 `CliToolPolicyTrustTests` 通过。
- 本地门禁：`Verify-SlashCommandPolicies.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PrimitiveCatalog.py`、`Verify-ConstClassification.py`、`Verify-StyleGate.py`、`Verify-LineEndings.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py` 均通过。

## 6. 未验证与说明

- **亮色主题真机截图**：亮变体（Latte/Tokyo Day/Nord Snow Storm/Rose Dawn/Gruvbox Light）由 `ThemeContrastTests`/`ThemeGoldenTests` 逐色板断言，终端背景探测尚未在本轮真机逐一截图。
- **自适应主题与宿主语法高亮**：`native_tui_host/Program.cs` 的高亮器 `dark` 硬编码未随自适应亮变体切换；自适应名在 `ReplShell`/`LifecycleController` 走单参 `Resolve`（仅按小时），终端背景覆盖尚未透传到该路径。
- **状态栏会话内热刷新**：`/statusline align` 与既有 `/statusline format` 一样写配置后需重启生效；本轮真机通过重启对照验证。
- **宽屏布局的工作区分栏**：`hasWorkspacePane=true` 时保持旧布局不做居中（`WideConversationCenterLayoutTests` 锁定），未在真机同时打开工作区截图。
- **审批弹窗新提示真机截图**：`/statusline`、问答弹窗已真机截图；审批弹窗提示由 5 条 48 列既有测试与 `AskQuestionTabsTests` 覆盖，未单独构造权限弹窗真机截图。
- **`Transcript.UserMessageSummary`**：研究项「用户消息摘要吸顶」本轮未实装，已移除占位参数；后续如实现另立 TASK。

<!-- 🤖 Auto Decision: 新增 5 套自适应主题（catppuccin/tokyo-night/nord/rose-pine/gruvbox）默认按终端深浅/时段选择亮暗变体，而不是仅提供单套深色；原因: 对齐社区主流主题家族并让 /theme 在浅色终端也保持可读；替代方案: 只加暗色色板（否决，浅色终端对比度不可控）；验证: ThemeContrastTests/ThemeGoldenTests/ThemeSelectionAutoTests + 真机主题切换截图。 -->
<!-- 🤖 Auto Decision: 删除未消费的 Transcript.UserMessageSummary 占位参数，而不是保留默认 1 的死开关；原因: 功能未实装，保留会误导用户且 Verify-FeatureFlagCatalog 报未消费；替代方案: 立即实装吸顶摘要（本轮范围外，涉及 transcript 快照/鼠标跳转全链路）；验证: Verify-FeatureFlagCatalog 通过、TUI 参数计数 117。 -->
