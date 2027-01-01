# TASK413 — Kimi Code 特性补齐二批：会话查找 / @ 补全 / 主题跟随终端 / TUI 重载

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条 / 第二十五条（UI 变更须真机截图验收）；NASA 规则 JCC9504（新增行为走开关）

## 1. 问题边界

- **来源**：TASK412 §1「未抄及原因」清单被用户全部点名「都做」——本轮把上轮留给后续的 Kimi Code 特性逐项核查并落地，证据来自 Kimi Code CLI 2.6.0 → 2.12.0 changelog（`https://www.kimi.com/code/docs/kimi-code-cli/changelog.html`）。
- **本轮实装 5 项**：
  1. **Kimi 2.9 会话内查找 Ctrl+F / `/find`**：新增 TUI 本地命令 `/find [关键词]`，进入详细转录（Ctrl+O 同款模态）并打开搜索栏；带关键词时预填并直接定位首个匹配（计数/高亮/n/N 跳转沿用既有搜索）。`ctrl+f` 保留 Emacs 光标右移不动。
  2. **Kimi 2.10 `@` 文件补全**：被 `.gitignore` 忽略的文件不再直接排除，而是「包含但降权」排在未忽略文件之后；精确匹配优先（完整路径/文件名忽略大小写全等 > 前缀 > 包含）。忽略大小写 jcc 既有已满足。
  3. **Kimi 2.11 `theme = auto` 跟随终端深浅色**：启动与 `/reload-tui` 时经 OSC 11 查询终端背景色，按 BT.709 亮度判定 light/dark；终端不应答/负载非法/查询超时（250ms）回退既有按小时解析（6-18 点 light）。
  4. **Kimi 2.12 `/reload-tui`**：TUI 本地命令，重读用户键位配置、清空 `@` 文件补全索引、重读主题（含终端背景色重新探测）并在会话里汇报结果。
  5. **Kimi 2.12 `/plugins reload`**：`/plugin` 新增 `reload [name]` 子命令（别名 `/plugins` 同步生效）：外部插件先卸载再按 `ExePath` 重新加载；不带名称时逐个重载全部已加载外部插件并汇总 `ok/n`；工作流/原生插件随进程加载，明示不支持热重载需重启。
- **已具备（核查后不新增代码）**：
  - **Kimi 2.11 工具审批复核（独立模型审核 Bash/MCP 调用）**：jcc 已有 `AutoClassifierMiddleware` + `ILlmAutoModeClassifier` + `PermissionConfig.LlmJudgeEnabled=true`（默认开），直接记为已具备。
  - **Kimi 2.12 简体中文界面**：jcc TUI 本身即中文界面。
- **仍未抄及原因**：2.6 `/settings` 折叠密度、2.10 `/compact` 忙中排期、2.12 全屏加载期保留输入 —— 属体验细节，上轮即列为按需备选，不在本轮对照表范围。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 会话内查找入口 | 新增 TUI 本地命令 `/find [关键词]`（`ReplShell.FindCommand`，默认 **1**），`SubmitController.TryHandleLocalCommand` 本地拦截，不进引擎、忙时也可用 | jcc 的 `ctrl+f` 已是 Emacs 光标右移，直接绑键会破坏既有键位；斜杠命令可在 `/` 面板发现且带描述与「关键词」参数提示 |
| 查找 UI 复用 | `TranscriptController.OpenSearch(query)`：未在详细转录则先 `ToggleTranscript()`，记录 `_searchAnchorOffset`、`Search.OpenBar()`、非空则 `Search.Type(query)` + `JumpToNearestMatch()`；后续 Esc 回锚点、n/N 跳转沿用既有搜索实现 | 不另造查找模态；详细转录已有高亮/计数/跳转能力，命令行一键直达 |
| 命令补全可见性 | 宿主 `Program.WithTuiLocalCommands` 按 TuiParam 开关追加 `CommandSuggestion("find" / "reload-tui", IsHidden:false, ArgumentHint, IsAvailableWithoutLogin:true)`；开关关闭时既不出现在补全清单，命令也按普通文本透传引擎 | 命令在 `/` 面板可发现、说明与参数提示齐全；开关关闭 = 旧行为 |
| `@` 忽略文件 | `AtFileSuggester.IncludeIgnored` 默认 **1**：忽略文件仍被索引但记入 `_ignoredPaths`（`IgnoredRank=1`）排在未忽略之后；`=0` 旧语义直接排除。`Invalidate` 同时清空忽略集合 | 对齐 Kimi 2.6「包含 .gitignore 忽略文件」；降权保证常规文件不被淹没；默认开且可关回旧语义 |
| `@` 精确优先 | `AtFileSuggester.PreferExactMatch` 默认 **1**：`QualityRank` 0 = 完整路径或文件名忽略大小写全等 / 1 = 路径或文件名前缀 / 2 = 包含；同档按 `(IgnoredRank, Length, Ordinal)` 排序；`=0` 只按路径长度。空前缀排序 `(IgnoredRank, Length, Ordinal)` | 对齐 Kimi 2.10「优先精确结果」；忽略大小写 jcc 既有已满足，无需改动 |
| 终端背景探测 | 新增 `TerminalBackground.TryIsLight(payload)`：解析 OSC 11 `rgb:r/g/b`（通道 1-4 位十六进制，按位宽归一），BT.709 亮度 `0.2126R + 0.7152G + 0.0722B > 0.5` → 浅色；`TerminalQuerier.QueryLightBackgroundAsync(timeout)` 发送 `ESC ] 11 ; ? BEL` 复用既有 OSC 应答路由，无应答超时返 null | 不与原始 stdin 读取竞争（走既有 `TerminalQuerier` 路由）；非法负载/无应答/异常一律 null 回退，探测失败绝不影响启动与交互 |
| auto 解析优先级 | `ThemeSelection.ResolveAutoName(hour, terminalIsLight)`：有探测值直接 light/dark（优先于小时）；null 回退 6-18 点 light。`Resolve(name)` / `Resolve(name, hour)` 委托新重载 `Resolve(name, hour, terminalIsLight)`；`/theme auto` 与宿主首载（`LoadThemeNameAsync`）都传当前探测值，持久化仍写原名 `auto` | 单一解析实现；用户配置 `theme=auto` 时自动跟随，`/theme auto` 立即生效且保存后形成闭环 |
| `/reload-tui` | `ReplShell.ReloadTuiCommand` 默认 **1**：`KeybindingLoader.LoadFromFile(KeybindingConfigPath)`（无自定义路径则 `Load()`）→ 替换 `_keybindings`、`AtFileSuggester?.Invalidate()`、收集键位错误数/首错；宿主 `ReloadTuiAsync` 重探测终端背景并重读主题，结果经 `AsyncResultQueue<string?>` 回主循环 `DrainReloadTuiResults()` → `CompleteReloadTui` 汇报 `已重载 TUI：{键位摘要}；{主题摘要}；@ 文件索引已清空`（`主题未变更` / `主题: {name}`）；带参数时提示「/reload-tui 不接受参数」 | 异步结果必须回主线程再渲染；重载语义 = 键位 + 主题 + `@` 索引，与补全说明一致；异步主题读取不阻塞输入 |
| `/plugin reload` | `PluginCommand` 新增 `reload` 子命令（`/plugin reload [name]`，别名 `/plugins reload`）：有目标 → `ReloadExternalPluginAsync`；无目标 → 对 `LoadedExternalPluginNames` 排序逐个重载并汇总 `外部插件重载完成: ok/n`；`-h/--help` 输出用法；`IsPluginLoaded` 为真但 `GetExternalPlugin` 为空 → 提示「不是外部插件（工作流/原生插件随进程加载，不支持热重载，请重启 jcc）」 | 外部插件可先 `UnloadPluginAsync` 再按 `ExePath` `LoadExternalPluginAsync`；工作流/原生插件随进程加载无热重载能力，必须明示避免误解 |
| 工具审批复核 | 已具备，不新增代码 | `AutoClassifierMiddleware` + `ILlmAutoModeClassifier` + `PermissionConfig.LlmJudgeEnabled=true`；本轮核查后在文档记为已具备 |
| 开关 | 新增 6 个 TuiParam：`ReplShell.FindCommand`、`ReplShell.ReloadTuiCommand`、`ThemeSelection.AutoFollowTerminal`、`ThemeSelection.BackgroundQueryTimeoutMs`（250）、`AtFileSuggester.IncludeIgnored`、`AtFileSuggester.PreferExactMatch`（默认值 1/1/1/250/1/1） | JCC9504 新增行为走开关；`Verify-FeatureFlagCatalog.py` 对账字面量与 yml |
| 文档同步 | `docs/reference/params.md` 重新生成（TUI 参数 102 → 108）；`docs/reference/slash-commands.md` 重新生成（`/plugin` 支持 `list\|install\|enable\|disable\|uninstall\|reload\|validate`）；`docs/README.md` implemented task 268 → 269 | 生成物禁止手改；计数与门禁对账 |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 6 个 TuiParam（`ReplShell.FindCommand` / `ReplShell.ReloadTuiCommand` / `ThemeSelection.AutoFollowTerminal` / `ThemeSelection.BackgroundQueryTimeoutMs` / `AtFileSuggester.IncludeIgnored` / `AtFileSuggester.PreferExactMatch`） | `ReplShell` 实例属性、`AtFileSuggester` static readonly、宿主探测函数 | ✅ | ✅ `Verify-FeatureFlagCatalog.py` 通过；`params.md` 含 6 条（TUI 参数 102 → 108） |
| `TerminalBackground.TryIsLight` + `TerminalQuerier.QueryLightBackgroundAsync` | 宿主 `DetectLightTerminalBackgroundAsync` / `ReloadTuiThemeAsync` | ✅ | ✅ `TerminalBackgroundTests` 17 条（8 组有效亮度：纯黑/纯白/无前缀/大写/纯红/纯绿/2 位通道/中灰；9 组非法 → null）；`TerminalQuerierTests.QueryLightBackground_*` 2 条（白应答 true 且写出 OSC 11 查询序列；黑应答 false + 超时 null） |
| `ThemeSelection.ResolveAutoName(hour, terminalIsLight)`、`Resolve(name, hour, terminalIsLight)` 及 `AutoFollowTerminal` / `BackgroundQueryTimeoutMs` 两个 TuiParam 属性 | `ReplShell.HandleThemeCommand`、宿主 `LoadThemeNameAsync` / `DetectLightTerminalBackgroundAsync` | ✅ | ✅ `ThemeSelectionAutoTests` 新增 5 条（白天+终端深色→dark、夜间+终端浅色→light、null 回退 12 时→light / 20 时→dark；`Resolve("auto", hour, terminalIsLight)` 三个分支） |
| `AtFileSuggester`：`_ignoredPaths` 降权 + `QualityRank` 精确/前缀/包含分层 + `Invalidate` 清理 | `Suggest` 空前缀与非空前缀排序 | ✅ | ✅ `CommandAtFileTests`：旧 `Suggest_IsIgnoredDelegate_SkipsIgnoredFiles` 改 `_DemotesIgnoredFiles`；新增 4 条（`IncludeIgnoredOff` 排除忽略文件、`PreferExact_ExactThenPrefixThenContains`、`PreferExact_ExactBeatsShorterContains`、`PreferExactOff_FallsBackToPathLengthOrder`） |
| `/find`：`ReplShell.HandleFindCommand` + `TranscriptController.OpenSearch` + `InteractionController.OpenTranscriptFind` + `SubmitController` 拦截 + `Program.WithTuiLocalCommands` | TUI 输入提交与命令补全面板 | ✅ | ✅ `FindReloadTuiCommandTests` 3 条（带关键词进入转录并定位：SearchQuery=needle、SearchCount=3、SearchCurrent=1、引擎零提交；无参数打开空搜索栏且后续字符进搜索栏不进输入框；开关关透传引擎）；真机（WT）`st413wt-find-typed.png`、`st413wt-find-result.png` |
| `/reload-tui`：`ReplShell.HandleReloadTuiCommand` / `RelayReloadTuiAsync` / `DrainReloadTuiResults` / `CompleteReloadTui` + 宿主 `ReloadTuiAsync` / `ReloadTuiThemeAsync` / `KeybindingConfigPath = KeybindingLoader.DefaultPath` 接线 | TUI 输入提交、键位表、主题、`@` 索引 | ✅ | ✅ `FindReloadTuiCommandTests` 5 条（重载键位+主题并汇报、无委托立即汇报「主题未变更」、带参数提示、开关关透传、`/theme auto` 终端浅/深联动）；真机（WT）`st413wt-reload-typed.png`、`st413wt-reload-result.png`、`st413wtl-reload-result.png` |
| `/plugin reload`：`PluginCommand.HandleReloadSubCommandAsync` / `ReloadExternalPluginAsync` + Usage/Examples/补全枚举更新 | 斜杠命令 `/plugin` 与 `/plugins` 别名 | ✅ | ✅ `PluginCommandTest` 新增 3 条（无外部插件提示、未知/非外部插件引导语、别名 reload 先卸载再按 ExePath 重载并输出 `已重载插件: ext-a` + `外部插件重载完成: 1/1`）；`HelpFlagCommandTests` usage 断言更新；`Composition.Tests` 过滤 159/159 通过；真机（WT）`st413wt-plugin-reload.png` |
| 真机验收记录（截图） | `.xxx/shots/st413wt-*.png`、`.xxx/shots/st413wtl-*.png`（主）；`.xxx/shots/st413-*.png`（conhost 回退补充） | ✅ | ✅ 见 §4 |
| 文档计数与参考页同步 | `docs/README.md`、`docs/reference/params.md`、`docs/reference/slash-commands.md` | ✅ | ✅ 本文档 + `Sync-OrgReferenceDocs.py --check` / `Gen-UserReferenceDocs.py --check` 通过 |

## 4. 真机验收记录

**主验收环境：Windows Terminal（WT Preview 1.26，默认 Campbell 深色方案 + Cascadia Mono 真彩，即用户日常使用的终端）**——`python .xxx\tui_accept.py launch st413wt --wt` 经 `wt -w new` 在独立 WT 窗口启动真实 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（120×36，直连本地 `mock_llm.py 34567 rich`，默认无延迟）；按键 `.xxx\wt_send.py` 真实 SendInput，截图 `.xxx\tui_accept.py shot`，存于 `.xxx\shots\`。验收时 jcc 状态配置 `current.theme: auto`（由上一轮 `/theme auto` 持久化）：

| 场景 | 操作 | 截图与观察结果 |
|---|---|---|
| WT 启动 | 默认 Campbell 深色 profile 启动 | `st413wt-launch.png`：深色背景 + 深色色板首屏（WT 真彩下 logo 渐变正常），footer `已开启（shift+tab 切换）` 正常 |
| 对话一轮 | 输入 `hello` 回车 | `st413wt-chat.png`：mock rich 流式回复完整渲染（代码高亮、工具折叠行），回合正常完成 |
| `/find` 补全提示 | 输入 `/find hello`（未回车） | `st413wt-find-typed.png`：建议行 `关键词  搜索会话内容（详细转录内高亮匹配）` |
| `/find hello` 执行 | 回车 | `st413wt-find-result.png`：进入详细转录，搜索栏预填 `/hello`、右下 `3/3`，正文多处匹配绿色高亮；`q` 退出转录回主界面（`st413wt-after-q.png`：`> /find hello` 已记入会话，未向引擎发请求） |
| `/reload-tui` 执行 | 主界面输入 `/reload-tui` 回车 | `st413wt-reload-result.png`：`● 已重载 TUI：键位已重新加载；主题: dark；@ 文件索引已清空`（深色 WT 下 `theme=auto` 解析为 dark） |
| `/plugin reload` 无外部插件 | 输入 `/plugin reload` 回车 | `st413wt-plugin-reload.png`：`● 当前没有已加载的外部插件可重载（工作流/原生插件随进程加载，需重启生效）` |

**主题 auto 跟随终端深浅色的决定性验证（WT 浅色 profile）**：WT 默认 Campbell 是深色，01:4x 按小时回退同样是 dark，两者结果相同无法区分链路。为此临时在 WT Preview 的 `settings.json` 追加 `JCC-Accept-Light` profile（`One Half Light` 浅色方案）并以 `wt -p JCC-Accept-Light` 启动同一 jcc（状态配置仍为 `theme: auto`，时段 01:4x 按小时应为 dark）：

| 场景 | 操作 | 截图与观察结果 |
|---|---|---|
| 浅色 WT 启动 | `JCC-Accept-Light`（One Half Light）profile 启动 | `st413wtl-jcc-launch.png`、`st413wtl-jcc-idle.png`：01:4x 首屏却是白底 + 浅色色板 → 启动期 OSC 11 探测到终端浅色背景，`auto` 判定 light（若回退按小时必为 dark） |
| 浅色 WT `/reload-tui` | 输入 `/reload-tui` 回车 | `st413wtl-reload-result.png`：`● 已重载 TUI：键位已重新加载；主题: light；@ 文件索引已清空`（重探测同判 light） |
| 浅色 WT `/theme auto` | 输入 `/theme auto` 回车 | `st413wtl-theme-auto.png`：`> /theme auto` 已入会话，界面保持浅色（即时解析同样取终端浅色，而非小时回退 dark） |

验收收尾：关闭临时 WT 窗口后，WT `settings.json` 已按字节还原（SHA-256 与验收前备份 `.xxx/wt-settings-backup-413.json` 一致，`JCC-Accept-Light` profile 已移除）；`st413wtl-launch*.png` 是切浅色 profile 前的探路截图，不作验收证据。

**补充：conhost 无 OSC 11 应答的回退验证（非主验收环境）**——独立 conhost 窗口（`python .xxx\tui_accept.py launch st413`）同套命令：`st413-find-typed.png`、`st413-find-result.png`、`st413-reload-typed.png`、`st413-reload-result.png`、`st413-theme-plugin.png`。conhost 不应答 OSC 11 → 探测 250ms 超时返回 null，`/theme auto` 回退按小时（01:2x → dark），覆盖无应答回退分支；`/plugin reload` 输出同 WT。

## 5. 验证记录

- 编译：`Build-AllDomains.ps1 -Changed` 通过 5 个项目（用时 00:12.37，`.xxx\logs\build-413-changed-3.log`）；此前两次失败分别因 JCC9305（`PluginCommand` 局部 `host` 未释放）与 JCC9108（测试局部 `ExternalPluginHost` 未释放），改写后通过。新测写就后分别重编 `NativeTui.Tests`（0 警告 0 错误）、`NativeTui.Host.Tests`（00:01:00）、`Composition.Tests`（00:00:10）。门禁修复后（`ThemeSelection` 增加两个 TuiParam 属性、宿主改调属性）`Build-AllDomains.ps1 -Changed` 复编 5 个项目通过（00:55.04，`.xxx\logs\build-413-changed-4.log`），测试工程随 `dotnet test` 增量重编。
- `NativeTui.Tests` 全量 → **3607/3607 通过**（基线 3569 + 新增 38），日志 `.xxx\logs\test-413-nativetui-2.log`；含新增 `TerminalBackgroundTests`、`FindReloadTuiCommandTests`、`TerminalQuerierTests` / `ThemeSelectionAutoTests` / `CommandAtFileTests` 追加用例。首轮 `FindCommand_WithQuery_EntersTranscriptSearchAndLocatesMatch` 失败（SearchCount 期望 2 实得 3：转录回显的用户命令 `/find needle` 本身也匹配），修正期望并注明原因后通过（含新测过滤复跑 33/33）。
- `NativeTui.Host.Tests` 全量 → **202/202 通过**，日志 `.xxx\logs\test-413-host-tests-2.log`。
- `Host.Tests` 过滤 `BridgeServeLoopTests|BridgeJsonContractTests|SessionControllerMainAgentPersistenceTests` → **56/56 通过**，日志 `.xxx\logs\test-413-host-shared-2.log`。
- `Composition.Tests` 过滤 `PluginCommandTest|HelpFlagCommandTests` → **159/159 通过**，日志 `.xxx\logs\test-413-composition.log`。
- 参考页：`Sync-OrgReferenceDocs.py` 重新生成（`docs/reference/params.md` TUI 参数 102 → 108，其余参考页无变化）；`Gen-UserReferenceDocs.py` 重新生成（`docs/reference/slash-commands.md` `/plugin` 参数枚举含 `reload`；汇总 99 命令 / 38 CLI 参数 / 267 环境变量）；`scripts/generate_slash_cli_node.py` 重新生成 `modules/tools/cli_nodes/groups/slash/help.txt`（`/plugin` 用法与 `--action` 枚举含 `reload`）。`--check` 通过。
- 文档计数：`docs/README.md` implemented task 268 → 269。
- 本地全量 CI 门禁并行 54 项：首次 **50 通过 / 4 红 / 0 超时**（`.xxx\logs\gates-parallel-413-1.log`）——① `Verify-ConstClassification.py`：`TerminalBackground.LightLuminanceThreshold` 新增 double const 未登记 → 在 `const-classification-ledger.json` 登记 `internal`（感知判定阈值）；② `Verify-SlashCommandPolicies.py`：`help.txt` 与 `[ChatCommand]` 不一致 → 重新生成；③ `Verify-FeatureFlagCatalog.py`：`ThemeSelection.AutoFollowTerminal` / `BackgroundQueryTimeoutMs` 被判孤立（消费点在宿主 `Program.cs`，不在门禁扫描根 `native_tui/`）→ 收编为 `ThemeSelection` 两个静态属性由宿主调用；④ `Verify-NullForgivingBudget.py`：新测 2 处 null-forgiving → 改 `Assert.NotNull` 消除。修复后单项复跑全绿，全量复跑 **54 通过 / 0 红 / 0 超时**（`.xxx\logs\gates-parallel-413-2.log`；本文档落定后终验复跑同为 54/54，`.xxx\logs\gates-parallel-413-3.log`），含 `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-FeatureFlagCatalog.py`（108 TUI 参数）、`Verify-LineEndings.py`、`Verify-StyleGate.py`、`Verify-NullForgivingBudget.py`（生产 0 / 测试存量 857 / 225 文件与基线一致）。

## 6. 未验证与说明

- **主题 auto 跟随终端已在 Windows Terminal 实测通过（深/浅两套方案）**：WT 浅色（One Half Light）profile 下 01:4x 启动、`/theme auto`、`/reload-tui` 均为 light（`st413wtl-jcc-launch.png`、`st413wtl-theme-auto.png`、`st413wtl-reload-result.png`），WT 深色（Campbell）下为 dark（`st413wt-launch.png`、`st413wt-reload-result.png`）——01:4x 按小时回退只可能给 dark，浅色结果证明 OSC 11 探测链（`TerminalQuerier.QueryLightBackgroundAsync` → `TerminalBackground.TryIsLight` → `ThemeSelection.ResolveAutoName`）在 WT 生效。Windows conhost 不应答 OSC 11，`/theme auto` 走 250ms 超时回退按小时（01:2x → dark，`st413-theme-plugin.png`），无应答回退分支由此覆盖；`TerminalBackgroundTests` 17 条、`TerminalQuerierTests.QueryLightBackground_*` 2 条、`ThemeSelectionAutoTests` 5 条为解析细节兜底。
- **`/reload-tui`**：WT 深/浅两套方案下均重新探测终端并汇报 `主题: dark` / `主题: light`；键位热重载（改绑后旧键失效）由 `FindReloadTuiCommandTests.ReloadTuiCommand_ReloadsKeybindingsAndTheme_ReportsResult` 用临时 keybindings 文件验证；真机验收时用户目录无自定义 keybindings 文件，走默认值重载无错误。
- **`/plugin reload` 外部插件真实进程链路未起真插件验证**：真机只覆盖「无外部插件」分支；外部插件卸载 → 按 `ExePath` 重载的调用链由 `PluginCommandTest.Execute_PluginsAliasReloadExternalPlugin_UnloadsThenReloadsFromExePath`（Moq）验证。
- **`@` 补全未做真机逐键截图**：以 `CommandAtFileTests` 改 1 增 4 共 5 条行为断言为准（忽略降权、精确 > 前缀 > 包含、同质量短路径优先、两开关关闭回旧语义）。
- **`/find` 无参数打开空搜索栏**未单独真机截图（真机验证了带关键词直达 + 补全提示），由 `FindReloadTuiCommandTests.FindCommand_NoArgs_OpensEmptySearchBar_KeysGoToSearch` 覆盖；搜索栏内 Esc 回锚点、n/N 跳转沿用既有 `TranscriptModeTests`。
- Auto Decision 记录：

<!-- 🤖 Auto Decision: 会话内查找采用 TUI 本地斜杠命令 /find [关键词]（ReplShell.FindCommand 默认 1）并复用详细转录搜索栏，而不绑定 Ctrl+F；原因: jcc 的 ctrl+f 已是 Emacs 光标右移键位，重新绑键会破坏既有交互，命令可发现且可在补全里带「关键词」参数提示；替代方案: 改绑 Ctrl+F 并迁移 Emacs 光标右移（否决，破坏既有键位契约）；验证: FindReloadTuiCommandTests 3 条 + 真机（WT）st413wt-find-typed.png / st413wt-find-result.png（预填 /hello 且 3/3 命中）。 -->
<!-- 🤖 Auto Decision: @ 文件补全将被 .gitignore 忽略的文件改为「包含但降权」（AtFileSuggester.IncludeIgnored 默认 1，IgnoredRank=1 排在未忽略之后）并新增精确/前缀/包含分层（PreferExactMatch 默认 1）；原因: 对齐 Kimi 2.6/2.10 又不淹没常规文件，忽略大小写 jcc 既有已满足；替代方案: 保持直接排除忽略文件（否决，与 Kimi 语义相反且用户点名要抄）；验证: CommandAtFileTests 5 条（DemotesIgnoredFiles、IncludeIgnoredOff、ExactThenPrefixThenContains、ExactBeatsShorterContains、PreferExactOff）。 -->
<!-- 🤖 Auto Decision: theme=auto 跟随终端走 OSC 11 背景色查询（BT.709 亮度 > 0.5 判浅色，250ms 超时）且结果优先于按小时解析、无应答回退按小时；/reload-tui 重探测并把异步主题结果经 AsyncResultQueue 回主循环汇报；原因: 不与 stdin 原始读取竞争、探测失败不影响启动，保持既有按小时基准；替代方案: 启动时同步阻塞读 stdin 等 OSC 应答（否决，与输入线程抢数据且慢终端卡启动）；验证: TerminalBackgroundTests 17 条 + TerminalQuerierTests 2 条 + ThemeSelectionAutoTests 5 条；真机 Windows Terminal 浅色 profile 01:4x 下启动、/theme auto、/reload-tui 均判 light（st413wtl-*.png），深色 profile 判 dark（st413wt-*.png），conhost 不回 OSC 11 时回退按小时 dark（st413-theme-plugin.png）。 -->
