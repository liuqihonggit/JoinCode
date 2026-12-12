# TASK214 斜杠命令体验专项走查与修复

- 状态：进行中（2026-12-12）
- 走查面：斜杠命令**全链路**——定义/注册 → 解析 → 参数校验 → 提示与补全 → 错误反馈 → 执行结果展示；宿主含交互式 TUI（默认宿主）与 `jcc` 非交互管道。
- 基线：`w3` 分支工作区干净（起点见本笔提交前的 `git log`）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（ConPTY 帧 + 原始字节流）、无复现不修、一次一个根因、P0→P3 排序、不删文件（归档到 `.xxx`）、不自动 pull、只本地 commit 不 push/不建 PR。

## 1. 走查工具

| 工具 | 位置 | 作用 |
|------|------|------|
| TUI 逐帧驱动器 | `.xxx/ux-tui/tui_drive.py`（gitignore 区，未入库） | ConPTY（pywinpty）承载真实 `jcc.exe` + 脚本化发键（`send`/`key`）+ pyte 全量重放 → 每步一帧 txt + `stream.bin` 原始流；`settle:` 步骤量输出静默耗时 |
| 命令批量探针 | `jcc --selftest-tui-commands` | 52 条只读/查询命令走 TUI 真实链路逐条实测（真实引擎 + 真实注册表） |
| 元数据对账 | 生成物 `GeneratedSlashCommandCatalog.g.cs` + `/help` 实际渲染 | 97 条命令的 Name/Aliases/Usage/ArgumentHint/Arguments/IsHidden/IsAvailableWithoutLogin 逐条比对 |

## 2. 环境真值

- `jcc.exe` = `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（2026-12-12 20:19 构建）。
- Hub 常驻 `localhost:3457`（`openai/gpt-4o-mini`，凭据由 Hub 托管），`/status` 显示 `API密钥: 由本机 Hub 管理`。
- 未登录态复现条件（沿用 TASK211 §2）：`JCC_ENDPOINT=http://127.0.0.1:1` + `JCC_ALLOW_DIRECT_FALLBACK=1` + 隔离 `JCC_APP_DATA_FOLDER`。该条件是"端点不可达 + 无本地凭据"，不等于全新安装。
- 单条斜杠命令在 TUI 的端到端耗时：实测 `version/status/help/cost` 均 ≈360ms（`settle` 静默阈值 500ms 计入，总 860ms）。
- 批量探针基线：`总数=52 OK=52 EMPTY=0 ERROR=0 TIMEOUT=0`（无回归起点）。

## 3. 问题台账（按 ADR 0201 排序）

| # | 真实输入 / 预期 | 修复前实际（真机证据） | 级别 | 处置 |
|---|-----------------|------------------------|------|------|
| 1 | `/help model` 应给出该命令的帮助（CLI 已有 `jcc -h /model`） | 参数**被静默忽略**，仍渲染 97 条全量分类列表；同一意图两个入口行为不同 | P1 一致性/可发现性 | 待修：`/help <命令>` 单命令详情 |
| 2 | `/help` 列表里长 Usage 应可读 | `/goal`、`/falv`、`/privacy-settings` 的 Usage 超出 44 列上限后按终端宽度硬折行，描述被挤到续行末尾（`| /falv --budget … --reset 结构化推理引擎`），表格错位 | P1 结构统一 | 待修：超长 Usage 独占行 |
| 3 | `jcc` 非交互管道里跑斜杠命令应只显示命令结果 | 每条命令的 **stdout** 首两行是 `供应商: … | 模型: … | 流式: 是` / `  凭据与端点由本机 Hub 管理`，把命令结果挤出可视区；命令本身不进 LLM 却伪装成一个模型回合 | P2 表述误导 | 已修：命令输入跳过回合横幅（见 §4） |
| 4 | 未登录用户应能先用本地命令（诊断/配置/查看） | 登录门只放行 `/help /status /doctor /version /session /resume`；`/clear`、`/tools`、`/config`、`/env`、`/vim`、`/brief`、`/statusline`、`/mcp list`、`/skills`、`/plugin`、`/permissions`、`/history`、`/files`、`/summary`、`/export`、`/tag`、`/workflows`、`/trust`、`/privacy-settings`、`/debuglog`、`/diag`、`/heapdump`、`/cost`、`/stats`、`/context`、`/usage`、`/peers`、`/diff`、`/worktree`、`/agents`、`/tasks` 全部回 `未登录 · 运行 /login 配置凭据后重试` | P1 可发现性（新用户连"有哪些能力"都看不到） | 已修：46 条纯本地命令放行（`/reset-config` 等破坏性命令仍守门）；见 §4 |
| 5 | TUI 里 `/theme bogus` 的错误应完整可读 | 宿主本地实现用 `ToolResultItem` 单行渲染 + `frame.Right` 硬裁，尾句 `（大小写敏感，如 /theme dark）` 只剩 `（大小写敏感，如 /t` | P1 错误提示（可操作建议丢失） | 已修：摘要按帧宽折行（见 §4） |
| 6 | 输入 `/` 应能知道"还有多少命令、怎么翻" | 建议框固定 6 行、无溢出提示；`/` 空查询走"最近使用 top5 + 1"，用户无法判断是否还有更多命令 | P2 补全可发现性 | 已修：溢出提示行（见 §4） |
| 7 | `/tools` 应可用于找工具 | 一次性打印 385 个工具（65,116 字符），无过滤、无分页、无"如何缩小范围"提示 | P2 输出可用性 | 已修：关键词过滤 + 尾部提示（见 §4） |
| 8 | 输入 `/he` 应只命中相关命令 | `/tasks`（别名 `bashes`）、`/rewind` 等因**别名子序列**匹配混入结果 | P3 建议噪声 | 待修：短查询不参与别名字序列 |
| 9 | 命令输出前缀应统一 | 宿主本地反馈用 `⎿`，引擎命令输出用 `●`，同一 `/theme` 在两种路径下形态不同 | P3 视觉一致 | 待修（随 #5 一并） |
| 10 | 命令输出里不该出现内部服务名 | `/clear` 输出首行 `IFileSuggestionCache 服务未初始化`；`/vim` 输出首行 `IVimEngine 服务未初始化` —— 内部 DI 缺失诊断泄漏到用户可见输出，且用户无从处理 | P2 错误提示噪声 | 已修：新增可选依赖通道（见 §4） |
| 11 | 斜杠命令不应显示"模型正在思考" | TUI 里每条命令都先渲染 `✻ Doodling… (thinking)` / `Spelunking…` / `Newspapering…` 等英文随机动词 + 中文界面里混英文；命令本身不进 LLM | P2 表述误导 | 已修：命令回合不挂 thinking（见 §4） |
| 12 | 无参数调用 `/proactive` 不该报"未知参数" | 输出 `未知参数:`（冒号后为空）+ 用法，随后才显示状态 —— 先报错再出正确结果 | P3 表述 | 已修：空参/`status` 走查询分支（见 §4） |
| 13 | 破坏性命令应先确认 | `/reset-config`（清空 auth.yml + 删 onboarding 标记 + 重写 settings.yml）在 TUI/管道里无确认直接执行 | P1 安全/一致性 | 已修：交互确认 + 非交互需 `--yes`（见 §4）；门禁仍保留 |
| 15 | 建议列表里不该出现 `/??` 这种命令名 | `/` 建议列表与 `/help` 里命令名是 `??`（`/help` 用法行写 `/?? [需求描述] 或 /ask [需求描述]`），像 bug 而非功能 | P2 可发现性 | 已修：规范名改 `ask`，`??` 降为别名（见 §4） |
| 14 | 用户主动 Esc 打断后不该报英文异常 | `/worktree` 被 Esc 打断后输出 `命令执行失败: A task was canceled.` | P3 错误提示 | 已修：取消态不报错、异常保留半截输出（见 §4） |
| 16 | 未登录态拼错命令应提示"未知命令 + 拼写建议" | 输入 `/hlep`（或 `//help mcp`）被登录门拦成 `命令未执行：未登录，请先处理下方状态栏提示` —— 用户会去查凭据，真正原因是拼写；且同一输入在已登录态会给正确建议（同一意图两套反馈） | P1 错误提示/一致性 | 已修：登录门只管纯文本与"已知但需登录"的命令，未知命令名透传引擎（见 §4） |
| 17 | `/model` 在无可用模型时应给引导，不能崩 | 已登录态（供应商无模型清单）输入 `/model` + Enter：界面**毫无反应**、随后进程退出（`.xxx/.../runtime/jcc_error.log`：`System.ArgumentException: 模型清单不能为空（宿主保证 — IModelCatalog.GetModelsForProvider + EnsureCurrentModelInList）` at `ModelPickerCoordinator.Begin`） | P0 崩溃 | 已修：空清单走引导反馈（见 §4） |
| 18 | 选择器标题/快捷键不该中英混排 | `/vendor` 帧：`Select 供应商` / `Switch between 供应商s. Applies to this session and future sessions.`（英文模板拼中文名词，复数 s 破词）/ `Enter confirm · Esc exit` / 溢出 `and 3 more…` | P2 表述一致性 | 已修：标题/副标题/快捷键/溢出中文（见 §4） |
| 19 | Usage 里声明的 `status` 不该被判未知参数 | 已登录态真机：`/assistant status` → `● 未知参数: status / 用法: /assistant [on|off|status]` 再打状态；`/voice status` 同（`未知参数: status` + `用法: /voice [on|off|status]`）—— 声明可用的值自己报错 | P2 参数校验一致性 | 已修：`ToggleAction.Status` 视为已知值（见 §4） |
| 20 | 参数补全提示应是中文 | `/compact ` 唯一建议项写 `<optional custom summarization instructions>`、`/resume ` 写 `[conversation id or search term]`（其余命令已是中文） | P3 表述一致性 | 已修：两条 ArgumentHint 汉化（见 §4） |

### 排除项（先当缺陷，核实后不成立）
| 现象 | 核实结论 |
|------|----------|
| `/theme `（带空格）后建议框仍显示 `/theme` 而非参数值 | 驱动脚本首个 `dump` 早于空格帧到达（PTY 分帧）；单独 `key:Space` + 稳定等待后规范显示 `dark/light/auto/…` 且 `/theme d` 正确过滤。非缺陷 |
| `/tools` 后 PageUp 看不到前面内容 | pyte 无 scrollback 的采集局限（同 TASK211 结论），真实终端在滚动缓冲区。非缺陷 |
| `/theme light` 未登录态也能切换 | 宿主本地拦截（`SubmitController` 先于登录门判定），行为符合"本地命令不依赖凭据"。非缺陷（但见 #4） |
| `/exit` 未登录可用 | `SubmitController` 在登录门前拦 `/exit /quit`（TASK106 死锁修复）。非缺陷 |
| `/config get` 帧里滚动区出现 `✳ JoinCode6m──────` 残渣 | 采集器局限：jcc 用 OSC 写终端标题（`\x1b]0;✳ JoinCode\x1b\\`），pyte 不解析 OSC 会把载荷当普通文本画到当前行。原始 `stream.bin` 里该串紧跟 `\x1b]0;` 可证；真实终端标题栏不占屏。非缺陷 |
| `/mobile status` 报 `未知参数: status` | 引擎元数据只声明 `start|stop|url`（`Arguments`/`Usage` 同源），反馈与目录一致。非缺陷（若要支持 status 应先改元数据） |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `HelpCommand.ShowCommandDetail`（名/别名解析 + 拼写近邻 + 用法/别名/参数/分类） | `/help <命令>`（TUI、非交互管道、MCP `help`） | ✅ | TUI：`/help model` → `● /model  切换或查看模型 / 分类: 模型 / 用法: /model [model-id|default|info] / 参数: …`；`/help mem` → `/memory … 别名: /mem`；`/help exi` → `未找到命令: /exi（是否想输入 /exit？）`；`/help ?` 管道 → `/help … 别名: /?`；`HelpCommandTest` 9 passed |
| `/help` 列表排版（长用法独占行 + 描述缩进、终端宽度夹住列宽、去双空行、尾部详情入口） | `/help` 列表（TUI 120 列 / 管道） | ✅ | TUI 120 列帧：`/falv` 用法独占一行 + 描述缩进 6 空格；分类间仅 1 空行；末尾 `查看单条命令详情: /help <命令>`；管道输出同样形态 |
| `MessageRenderer.RenderToolResultLine` + `ToolResultItem.SummaryLines`（摘要按帧宽折行、续行 5 列缩进） | 所有 `ToolResultItem` 纯摘要（`/theme`、`/export`、登录门、排队反馈、工具结果摘要） | ✅ | TUI 120 列：`/theme bogus` 从「…（大小写敏感，如 /t」变为两行「…（大小写敏感，如 /」+「     /theme dark）」；`/export x` 单行仍单行；`NativeTui.Tests` 3451 passed（新增 `Render_LongSingleLineSummary_WrapsSoTailStaysVisible`） |
| 46 条纯本地命令 `IsAvailableWithoutLogin = true`（会话/配置/工具/诊断/本地统计五类，`/reset-config` 等破坏性命令保留门禁） | 未登录态 TUI 的斜杠命令入口；`SubmitController` 登录门读同一标志 | ✅ | 未登录态（`JCC_ENDPOINT=http://127.0.0.1:1` + 隔离 appdata）逐条实跑 46 条：`/brief`→`简要消息模式已启用`、`/clear`→`聊天历史已清空，上下文已释放`、`/history`→`=== 聊天历史 ===`、`/rename`→用法、`/fork`→`当前会话没有消息，无法创建分支`、`/rewind`→`当前没有可撤回的对话`、`/thinkback`/`/summary`/`/copy`/`/tag`/`/statusline`/`/debuglog`/`/workflows`/`/heapdump`/`/diff`(46 变更文件)/`/add-dir`/`/tools`(385 工具)/`/skills`/`/plugin`/`/mcp`/`/hooks`/`/config`/`/env`(121)/`/permissions`/`/trust`/`/privacy-settings`/`/context`/`/agents`/`/memory`/`/stats`/`/usage`/`/cost`/`/peers`/`/diag`/`/simple`/`/proactive`/`/sandbox-toggle`/`/profile`/`/theme dark` 全部正常出结果；`/reset-config` 未登录仍回门禁（未执行重置） |
| `ChatCommandBase.GetOptionalService<T>`（可选依赖缺失即静默，两种重载）+ `ClearCommand` 19 处、`VimCommand` 8 处改用 | `/clear`、`/vim`（以及将来任何"缺失即降级"的依赖） | ✅ | 未登录态 TUI：`/clear` 首行内部诊断消失，直接 `聊天历史已清空，上下文已释放`；`/vim` 直接 `编辑模式: Vim`，无 `IVimEngine 服务未初始化`；流内 `IFileSuggestionCache`/`IVimEngine` 出现次数 0 |
| `SlashCommandRunner`：取消不报错 + 异常保留半截输出（`OperationCanceledException` 分流） | TUI/管道所有斜杠命令执行（`SlashCommandRunner.RunAsync`） | ✅ | `SlashCommandRunnerTests` 6 passed（新增 `RunAsync_Canceled_KeepsPartialOutputWithoutEnglishException`、`RunAsync_Throws_KeepsPartialOutputAndAppendsFailure`：断言半截输出保留、无 `命令执行失败`、无 `canceled`）；真机 `/worktree` 正常出 `=== Worktree 列表 ===`（打断时序不可稳定复现，以单测锁定） |
| `SuggestionBox.MeasureHeight/Render` 溢出提示行（`还有 N 条 · ↑↓ 浏览 · Tab 补全`） | 斜杠命令建议、参数建议、`@` 文件补全、shell 补全（共用同一渲染器） | ✅ | TUI 120 列真实帧：输入 `/` → 6 行命令 + 第 7 行 `还有 77 条 · ↑↓ 浏览 · Tab 补全`（未登录态 83 条可见）；`SuggestionBoxTests`/`ReplShellSuggestionsTests` 40 passed（新增 `Render_Overflow_ShowsRemainingCountAndKeyHints`、`Render_NoOverflow_NoHintRow`） |
| `/tools [关键词]` 过滤（名称/描述大小写不敏感命中 + 命中数与总数 + 无命中指引） | `/tools`（TUI、管道、MCP `tools`） | ✅ | 管道：`/tools git` → `=== 匹配「git」的工具 (14 / 400) ===` 并列出 `git_log`/`git_branch`；`/tools zzzqq` → `没有名称或描述匹配「zzzqq」的工具。/ 共 400 个工具，输入 /tools 查看全部。`；未带关键词时尾部追加 `提示: /tools <关键词> 可按名称或描述过滤（如 /tools git）` |
| 命令回合不伪装模型回合：`NonInteractiveExecuteStep` 跳过供应商横幅、`ReplBridgeDriver.SuppressTurnSpinner` 命令回合不挂 thinking | `jcc` 非交互管道（stdout）、TUI 回合起点 | ✅ | 管道 `echo "/help model" \| jcc` stdout 首行即为 `/model  切换或查看模型`（修复前是 `供应商: deepseek …`）；`-p "hi" --dry-run` 仍打印供应商横幅（真实回合零影响）；TUI `/statusline`、`/tools git` 帧内 `(thinking)` 出现次数 0（修复前每条命令一次 `✻ Doodling… (thinking)`） |
| `ResetConfigCommand` 确认闸门（`context.Confirm` 交互确认；无通道默认拒绝；`--yes` 显式确认） | `/reset-config`（TUI 确认框、交互 CLI y/N、管道/MCP） | ✅ | 管道 `echo "/reset-config" \| jcc` → `确认重置 全部配置（auth / settings / trust / onboarding）？此操作不可撤销。（非交互模式自动拒绝）` + `已取消 — 配置未改动。非交互场景需显式确认: /reset-config all --yes`；`/reset-config trust --yes` 才真正执行；`ResetConfigCommandTest` 13 passed（新增确认拒绝/无通道拒绝/确认接受 3 例） |
| `ProactiveCommand` 空参/`status` 走纯查询分支 | `/proactive`、`/proactive status` | ✅ | 管道 `echo "/proactive" \| jcc` → 直接 `主动执行模式: 激活: 否 …`（修复前先输出 `未知参数:`） |
| 需求澄清命令规范名 `ask`（原 `??`）+ `??` 保留别名（`ChatCommandName.AskClarify`、`slash.yaml` 策略键、命令内引导文案同步） | `/ask`、`/??`、`/help ask`、建议列表、MCP `ask` | ✅ | 全仓编译 239 项目通过；管道 `/help ask` → `/ask  需求澄清模式… / 用法: /ask [需求描述] / 别名: /??`；管道 `/??` 仍进澄清模式（别名生效）；TUI 输入 `/ask` 建议框首行 `/ask 需求澄清模式 — AI 多轮提问帮你明确需求`；`AskClarifyCommandTests`(24)+`AskClarifyCommandTest`(14) passed |
| 登录门只拦「纯文本 + 已知且需登录的命令」（`SlashSuggester.IsKnownCommandOrAlias` 大小写不敏感名/别名判定；未知命令名透传引擎） | 未登录态 TUI 提交（`SubmitController.SubmitCore` 登录门） | ✅ | 未登录态（`JCC_ENDPOINT=http://127.0.0.1:1` + 隔离 appdata）TUI 真机帧：`/nosuch` → `● 未知命令: /nosuch（输入 /help 查看可用命令）`；`/hlep` → `● 未知命令: /hlep（是否想输入 /help？输入 /help 查看可用命令）`；`//help mcp` → `● 命令: /mcp / 分类: 工具 / 描述: 管理 MCP 服务器 / 用法: /mcp [list|status|…]`（双斜杠归一后按 `/help mcp` 详情处理）；`/tools` 照常出全量工具清单 + 尾部过滤提示；`/model` 仍被拦 `⎿ 命令未执行：未登录，请先处理下方状态栏提示`；`LoginGateTests` 25 passed（新增 `NotLoggedIn_UnknownCommand_ForwardedForSpellingHint` 2 例数据、`/config` 归入仍被拦项）；`NativeTui.Tests` 3459 passed |
| `CommandPickerEngine` 空清单分支（`emptyHint` 可选注入 → `PostInfo` 引导，不触发 `ModelPickerCoordinator.Begin` 宿主契约断言） | `/model`、`/vendor`（TUI 选择器装饰引擎；`Program.cs` 注入 `/model` 专用引导文案） | ✅ | 已登录态隔离 appdata 真机：`/model` + Enter → `● 没有可切换的模型 — 当前供应商没有可用模型清单 — 用 /vendor 切换供应商，或用 /model <模型ID> 直接指定`，随后 Esc 与下一条 `/vendor` 均正常（修复前进程直接退出，`jcc_error.log` 记 `ArgumentException: 模型清单不能为空`）；`ModelPickerTests` 52 passed（新增 `Engine_EmptyItems_PostsGuidanceInsteadOfCrashing`） |
| 选择器文案汉化（`选择{名词}` / `切换本次会话使用的{名词}（后续会话沿用）` / `Enter 确认 · Esc 退出` / 溢出 `还有 N 条…`） | `/model`、`/vendor` 选择器；子代理组溢出沿用同一渲染器 | ✅ | 真机帧：`选择供应商` / `切换本次会话使用的供应商（后续会话沿用）` / `Enter 确认 · Esc 退出`（修复前 `Select 供应商`、`Switch between 供应商s.`、`Enter confirm · Esc exit`）；`NativeTui.Tests` 3460 passed（断言同步为中文形态） |
| `AssistantCommand`/`VoiceCommand` 的 `OnDefaultAsync` 认 `ToggleAction.Status` 为已知值（仍对 `bogus` 报未知参数） | `/assistant status`、`/voice status`（`ToggleCommandBase` 派生命令） | ✅ | 已登录态真机：`/assistant status` → `● 长期助手模式：/ 状态：已停用 / 环境变量：…`（无「未知参数」行）；`/voice status` → `● 语音服务状态: Idle / 录制中: 否`；`/assistant bogus` 仍 `● 未知参数: bogus / 用法: /assistant [on|off|status]` 后附状态 |
| `/compact`、`/resume` 的 `ArgumentHint` 汉化（`<可选：自定义摘要指令>` / `[会话ID 或标题关键词]`，特性与属性双改，元数据随生成器重扫） | 参数补全唯一建议项、`/help <命令>` 的「参数」行、MCP 目录 | ✅ | TUI 真机帧：`/compact ` → `<可选：自定义摘要指令>   压缩对话上下文以节省 Token，可选自定义摘要指令`；`/resume ` → `[会话ID 或标题关键词]   恢复之前的会话`；`Composition.Tests` 受影响命令测试 32 passed（`CompactCommandTest` 断言同步） |

## 5. 未验证路径

- GUI（NativeGui.Host）斜杠命令补全/反馈未走查（本批只覆盖 TUI + 非交互管道）。
- 权限确认对话框、`/room` 会议链、`/goal` 自主循环（会消耗模型额度）未逐项实操。
- **已登录态取证方法**（本批新增）：把真实 `~/.jcc` 的 `auth.yml/settings.yml/global.yml` 等拷进 `.xxx/ux-tui/appdata-live`，
  再以 `JCC_ENDPOINT=http://127.0.0.1:1` + `JCC_ALLOW_DIRECT_FALLBACK=1` + `DEEPSEEK_API_KEY=sk-probe-local-only` 启动，
  即得"已登录 + 无网络"环境（`loggedin` 帧无 `未登录` 文案）；可安全实跑需要登录、又不打模型的命令。
- 该环境下仍未跑：`/compact`、`/init`、`/insights deep`、`/ask`、`/goal`（都会真实调用模型）、`/login`（会弹密码框写凭据）、
  `/reset-config`（破坏性，仅用隔离 appdata 验证过确认闸门）、`/upgrade check`（外网）。

## 6. 事故与自述（必须让用户知道）

1. **真实信任目录被清空（我的操作失误）**：验证 `/reset-config --yes` 时在**未隔离** `JCC_APP_DATA_FOLDER` 的情况下跑了
   `echo "/reset-config trust --yes" | jcc`，清空了真实的 `C:\Users\54076\.jcc\trusted_folders.json`。
   当前文件内容为 `{"folders":[]}`（14 字节，等价于空列表），原内容无法还原；`/trust` 的信任条目需用户按需重加。
   后续所有破坏性命令验证一律加隔离 appdata（`.xxx/ux-tui/appdata*`）。
2. **并行会话改写历史**：走查期间另一会话对同一分支做了 rebase/合并，`HelpCommand.cs` 变成"主干 `ShowCommandHelp` + 本轮列表排版"的合并版，
   残留 `return Task.FromResult(ShowCommandHelp(...))` 在 `async` 方法里触发 CS0029，已改为 `return ShowCommandHelp(...)` 并单独提交。
3. **偶发 flaky**：`NativeTui.Tests` 中 `RawStdinPumpTests.Dispose_QueuedCommand_CompletesWaiter` 首轮整套跑失败、单跑与二轮整套均通过（时序敏感，与本批改动无关）。

<!-- 🤖 Auto Decision:
决策: 未登录门的拦截对象改为「纯文本 + 已知且需登录的命令」，未知命令名放行给引擎。
原因: 登录门是凭据闸门，不是拼写校验器；用它拦未知命令把拼写错误伪装成"未登录"，与已登录态反馈不一致（真机 /hlep 两态结论相反）。
替代方案: ①在 TUI 侧复制引擎的 Levenshtein 建议逻辑（否决：两处算法两套阈值，必然漂移）；②把未知命令统一改写为"未知命令"本地反馈（否决：丢别名与近邻建议、与引擎文案分裂）。
验证: 未登录态 TUI 真机帧 /nosuch、/hlep、//help mcp 全部得到引擎的未知命令/详情反馈，/tools 照常执行，/model 仍被拦；LoginGateTests 25 passed；NativeTui.Tests 3459 passed。
-->
