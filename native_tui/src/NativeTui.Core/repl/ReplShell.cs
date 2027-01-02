namespace NativeTui.Core.Repl;
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：UI 宿主绑定与窗口同生命周期（ADR 0219）  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）

/// <summary>
/// 共享 REPL 外壳 — HostSession/DemoSession 提取的统一交互外壳（TASK055 M7 前置，ADR 0143 阶段二）：
/// 主循环每 50ms 一拍：排空键盘 → 排空引擎事件（ReplBridgeDriver 应用到视图）→ 差分上屏 → 帧率对齐。
/// 回合生命周期全事件驱动（TurnStarted 挂 busy，TurnCompleted/TurnInterrupted 解除 — 不乐观预挂）；
/// 引擎交互经 IReplEngine（提交/打断/权限模式），渲染双模式（inline 主屏 log-update / viewport 全屏 diff）；
/// Esc 忙时打断/闲时清输入或退出，Shift+Tab 权限循环（引擎回执为准）；
/// 全局键层表驱动（TASK066 B4 — KeybindingProfile 数据源：非模态全局键匹配走键位表查询，
/// 用户 json 覆盖/解绑即生效；模态内部键保持硬编码）。
/// 渲染走注入的独立 writer — 宿主负责隔离引擎内部输出（Host 重定向 stderr）。
/// </summary>
public sealed partial class ReplShell
{
    internal readonly ReplRenderState _renderState = new();
    internal readonly ReplUiState _uiState = new();
    internal readonly ReplDialogState _dialogs = new();
    internal readonly ReplBackgroundWorkState _background = new();
    internal readonly ReplInputCollaborators _inputState = new();
    internal readonly ReplCallbacks _callbacks = new();
    internal readonly ReplHostState _hostState = new();
    internal readonly ReplRenderCollaborators _collab = new();
    internal readonly TextWriter _output;
    internal TranscriptController _transcript;
    internal readonly WorkspaceController _workspace = new();
    internal ITerminalSizeSource _sizeSource;
    internal WheelSpeedTracker _wheelSpeed;

    /// <summary>动画 tick 周期（基准 spinner setInterval 50ms）。</summary>
    internal static readonly int TickMs = TuiParams.GetInt("ReplShell.TickMs"); // yaml默认 50

    /// <summary>当前渲染主题（S9 接线 — ThemeSelection.Resolve(配置名) 解析，默认 dark；
    /// /theme 拦截切换后下一帧生效，构造 themeName 由宿主配置通道注入）。</summary>
    // DSG043 P3 — 超链接支持经 HyperlinkEmitter 终端白名单探测（无参构造默认；不支持终端零注入降级）

    /// <summary>终端视口探测器（TASK077 — inline 模式 SGR 鼠标坐标 ↔ Screen 内容坐标偏移计算）。
    /// Windows 专用；非 Windows 平台 QueryViewportOffset 返回 0 零偏移降级。</summary>

    /// <summary>视口模式帧组装器（S9 接线 — DEC 2026 探测结果条件构造：不支持终端跳过 BSU/ESU 包裹）。</summary>

    /// <summary>inline 模式 DEC 2026 同步输出支持（S9 接线 — 直拼 SynchronizedOutputBegin/End 的同一条件，
    /// 构造时探测一次会话级缓存）。</summary>

    /// <summary>引擎交互面（提交/打断/权限/事件排空/存活）。</summary>
    internal readonly IReplEngine _engine;

    /// <summary>渲染 writer（宿主注入 — Host 为重定向前捕获的独立 writer）。</summary>

    /// <summary>bridge 事件应用器（引擎事件 → 视图状态唯一翻译层）。</summary>
    internal ReplBridgeDriver _driver;

    /// <summary>权限对话框协调器（M7-3 — 挂起时键盘模态改道）。</summary>

    /// <summary>命令交互对话框协调器（TASK065 F2 — 斜杠命令 confirm/prompt 挂起时键盘模态改道，
    /// 优先级低于权限对话框）。</summary>

    /// <summary>问答对话框协调器（ask_user_question/confirm_action 挂起时键盘模态改道）。</summary>

    /// <summary>引擎取消令牌请求关闭问答（volatile — 引擎线程写，主循环帧拍读）。</summary>

    /// <summary>模型选择器协调器（M7-6 — 挂起时键盘模态改道，优先级低于权限对话框）。</summary>

    /// <summary>终端状态协调器（A5-A8 接线 — 标题/21337 tab/9;4 进度三路输出；
    /// null = 能力降级全静默：无标题动画、无 tab/进度序列、DEC 1004 不启用 — 既有测试零破坏）。</summary>

    /// <summary>终端失焦态（A7 — DEC 1004 CSI O 置 true / CSI I 置 false；默认 false = 聚焦/未知
    ///（ReadKey 通道收不到焦点事件恒未知 — 基准 unknown 视同 focused 语义））。失焦冻结动画相位时钟。</summary>

    /// <summary>模型选择完成回调（BeginModelPicker 注入；参数 = 选中模型 id，Esc 取消为 null）。</summary>

    /// <summary>模型选择 effort 应用回调（TASK066 D5 — BeginModelPicker 注入；参数 = 确认时
    /// 切换后的 effort 档位，未切换或焦点模型不支持为 null；Esc 取消不触发 — 基准 ModelPicker.tsx:244-249
    /// onSelect 第二参数 selectedEffort 语义，onCancel 无 effort）。</summary>

    /// <summary>斜杠命令补全状态机（TASK056 — 宿主注入命令清单后启用；null = 无补全能力）。</summary>

    /// <summary>终端尺寸源（resize 事件化注入面 — 每拍取尺寸，变化触发屏重建跨尺寸 diff）。</summary>

    /// <summary>建议列表渲染组件。</summary>

    /// <summary>输入历史环（TASK056 — 提交入史 + 上下键翻阅）。</summary>

    /// <summary>程序化填充标记（历史导航/补全接受 — HandleKey 尾部跳过建议刷新）。</summary>

    /// <summary>历史反向搜索态（Ctrl+R — TASK057-4；null = 未激活）。</summary>

    /// <summary>忙时排队输入队列（TASK060 — 基准 queued 语义，回合结束逐条自动发送）。
    /// S7 提交全文：元组 = 显示形态（折叠 [Pasted text #N]）+ 提交形态（粘贴引用展开全文）—
    /// 提交时刻完成展开（InputBuffer.Clear 清空登记簿后不可再展开）。
    /// E4 接线 — 第三元 = 提交时冻结的附件快照（基准 enqueue 携带 pastedContents
    /// handlePromptSubmit.ts:334-343：排队期间登记簿已清，发送时附件随快照上屏不丢）。</summary>

    /// <summary>排队输入条数上限（守卫 — 狂敲防队列无限膨胀：满后新输入丢弃带反馈）。</summary>
    internal static readonly int MaxQueuedInputs = TuiParams.GetInt("ReplShell.MaxQueuedInputs"); // yaml默认 10

    /// <summary>前台查询身份（ADR 0165 阶段 1）— 当前「订阅中」的查询；null = 前台无查询。
    /// Ctrl+B 只改这个值，不 abort、不重跑。</summary>

    /// <summary>后台查询（ADR 0165 阶段 1）— 转后台后到达的事件按 queryId 缓冲，切回时按序补投，
    /// 期间不渲染到前台（否则两条查询的输出会交错成一条）。</summary>
    internal readonly List<BackgroundQuery> _backgroundQueries = [];

    /// <summary>消息光标导航协调器（交互层 Step1 — 第四交互态，优先级低于权限/模型/搜索模态）。</summary>

    /// <summary>进入搜索前的输入草稿（Esc 退出恢复）。</summary>

    /// <summary>上次 Esc 按下时间戳（ms — 双击窗口判定；0 = 无先前击）。</summary>

    /// <summary>Esc 双击窗口时长（ms — 闲时双击清空输入的判定窗口；基准 useDoublePress DOUBLE_PRESS_TIMEOUT_MS=800）。</summary>
    internal static readonly int EscapeDoubleClickWindowMs = TuiParams.GetInt("ReplShell.EscapeDoubleClickWindowMs"); // yaml默认 800
    /// <summary>忙时 Esc 打断需双击确认（<c>ReplShell.EscInterruptConfirm</c>，默认开；设 0 回到单击即中断）。</summary>
    internal bool EscInterruptConfirm { get; set; } = TuiParams.GetInt("ReplShell.EscInterruptConfirm") != 0; // yaml默认 1

    /// <summary>忙时提交行为（TASK415 — 对齐 Kimi Code 2.7/2.11 Follow-up Steer）：开（1）时忙中回车
    /// 普通文本经 <see cref="IReplEngine.Steer"/> 注入当前运行回合（下一步生效、即时回显用户消息），
    /// 引擎拒收时回落排队；斜杠命令恒走排队。关（0，默认）保持既有排队语义。</summary>
    internal bool FollowUpSteer { get; set; } = TuiParams.GetInt("ReplShell.FollowUpSteer") != 0; // yaml默认 0

    /// <summary>有选区时 Ctrl+C 优先复制选中文本（TASK415 — 对齐 Kimi Code 2.6 全屏 Ctrl-C 复制选区）：
    /// 开（1，默认）时选区存在且复制委托可用 → 复制并清除选区，不打断回合/不触发退出确认；
    /// 关（0）回到既有行为（任意键先清选区，ctrl+c 走打断/退出）。</summary>
    internal static readonly bool CtrlCCopySelection = TuiParams.GetInt("ReplShell.CtrlCCopySelection") != 0; // yaml默认 1

    /// <summary>/find 本地命令开关（TASK416 — 对齐 Kimi Code 2.9 会话内查找）：开（1，默认）时 /find [关键词]
    /// 由 TUI 本地拦截进入详细转录并打开搜索栏；关（0）按普通文本透传引擎。</summary>
    internal bool FindCommand { get; set; } = TuiParams.GetInt("ReplShell.FindCommand") != 0; // yaml默认 1

    /// <summary>/reload-tui 本地命令开关（TASK416 — 对齐 Kimi Code 2.12）：开（1，默认）时 /reload-tui
    /// 重载键位配置、清空 @ 文件索引并重读主题；关（0）按普通文本透传引擎。</summary>
    internal bool ReloadTuiCommand { get; set; } = TuiParams.GetInt("ReplShell.ReloadTuiCommand") != 0; // yaml默认 1

    /// <summary>ctrl+d/ctrl+c 退出双击确认窗口时长（ms — 基准 useDoublePress DOUBLE_PRESS_TIMEOUT_MS=800 统一；
    /// 窗口内二次空输入按下才退出，通知提示与窗口同长自然到期清除）。</summary>
    internal static readonly int ExitConfirmWindowMs = TuiParams.GetInt("ReplShell.ExitConfirmWindowMs"); // yaml默认 800

    /// <summary>上次 ctrl+d 退出确认按下时间戳（ms — 0 = 无先前击；空输入门槛由调用路径保证）。</summary>

    /// <summary>上次 ctrl+c 退出确认按下时间戳（ms — 0 = 无先前击；ctrl+c 忙时打断优先）。</summary>

    /// <summary>ctrl+d 退出确认链（S6 任务 6 — 基准 useExitOnCtrlCD/useDoublePress 语义）：
    /// 窗口内二次按下 → 退出；首次按下 → 通知提示"再按一次 ctrl+d 退出"（3s 到期自动清除 = 窗口过期）；
    /// 空输入门槛由 DispatchCtrlAction AppExit 分支保证（B4 表驱动 — 有文本时 ctrl+d 是删除字符）。
    /// 时钟复用 EscClock 注入面（测试可控时间戳）。</summary>


    /// <summary>ctrl+c 退出确认链（闲时双击 — 窗口与 ctrl+d 共用 800ms）：
    /// 窗口内二次按下 → 退出；首次按下 → 通知提示（忙时打断优先不经此路径）。</summary>


    /// <summary>Esc 时钟源（internal — 测试注入可控时间戳；默认墙钟）。</summary>
    internal Func<long> EscClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>空闲判定时钟源（TASK066 板块 D — internal 测试注入可控时间戳，对齐 EscClock 先例；
    /// 默认墙钟；回合完成时间戳记录与提交时差值判定共用同一源）。</summary>
    internal Func<long> IdleClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>滚轮加速度时钟源（TASK066 C5 P3 — internal 测试注入可控时间戳，对齐 EscClock/IdleClock
    /// 先例；默认墙钟；40ms 加速度窗判定与连续滚轮事件间隔计时共用同一源）。</summary>
    internal Func<long> WheelClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>滚轮加速度跟踪器（TASK066 C5 P3 收口 — 基准 computeWheelStep native 路径
    /// :255-265：40ms 窗内连续事件乘数 +0.3、cap = max(6, base×2)、首事件/超窗重置回 base、
    /// 返回 floor(乘数)；base 经构造参数注入（宿主读 CLAUDE_CODE_SCROLL_SPEED — 基准
    /// readScrollSpeedBase :305-310 clamp (0,20] 默认 1）；时钟经 WheelClock 注入面桥接。
    /// C5 原固定 WheelScrollLines=1（离散单事件等价）由本跟踪器取代 — 连发 ramp 补齐）。</summary>

    /// <summary>最近一次直发提交的文本（M8-2 打断恢复 — 无有效响应时弹回输入框）。</summary>

    /// <summary>最近一次直发提交的用户消息项位置（M8-2 打断恢复 — 无有效响应时移除该条上屏）。</summary>

    /// <summary>ctrl+s 输入暂存单槽（TASK064 P3 — 基准 defaultBindings.ts:85 chat:stash +
    /// PromptInputStashNotice.tsx:18 单槽语义）：覆盖式收起当前输入腾出输入框（忙/闲均可用），
    /// 下次 Submit 提交动作完成后自动回填输入框；空输入无操作。</summary>

    /// <summary>暂存单槽内容（internal — 测试断言面；空串 = 无暂存）。</summary>
    internal string StashedInput => _uiState.StashedInput;

    /// <summary>外部编辑器会话进行中（internal — 测试断言面）。</summary>
    internal bool ExternalEditorActive => _uiState.ExternalEditorActive;

    /// <summary>导出对话框挂载态（S12 — internal 测试断言面）。</summary>
    internal bool IsExportDialogOpen => _dialogs.ExportDialog is not null;

    /// <summary>快速打开对话框挂载态（S12 — internal 测试断言面）。</summary>
    internal bool IsQuickOpenOpen => _dialogs.QuickOpenDialog is not null;

    /// <summary>全局搜索对话框挂载态（S12 — internal 测试断言面）。</summary>
    internal bool IsGlobalSearchOpen => _dialogs.GlobalSearchDialog is not null;

    /// <summary>全局搜索对话框实例（S12 — internal 测试断言面：查询/结果/选中状态机）。</summary>
    internal GlobalSearchDialog? GlobalSearchDialog => _dialogs.GlobalSearchDialog;

    /// <summary>空闲返回对话框挂载态（TASK066 板块 D — internal 测试断言面）。</summary>
    internal bool IsIdleReturnOpen => _dialogs.IdleReturnDialog is not null;

    /// <summary>空闲返回对话框实例（TASK066 板块 D — internal 测试断言面：选中/确认状态机）。</summary>
    internal IdleReturnDialog? IdleReturnDialog => _dialogs.IdleReturnDialog;

    /// <summary>空闲返回不再询问标志（TASK066 板块 D — internal 测试断言面）。</summary>
    internal bool IdleReturnNever => _uiState.IdleReturnNever;

    /// <summary>外部编辑器进行中任务句柄（internal — 测试 await 完成面；null = 无进行中会话）。</summary>
    internal Task? ExternalEditorTask => _background.ExternalEditorTask;

    /// <summary>剪贴板贴图进行中任务句柄（TASK066 板块 E 收尾 — internal 测试 await 完成面；
    /// null = 无进行中读取会话）。</summary>
    internal Task? ClipboardImageTask => _background.ClipboardImageTask;

    /// <summary>帮助面板开关（S6 任务 5 — 空闲态 '?' 弹出；分派链插在 suggestion/transcript 之后）。</summary>

    /// <summary>帮助面板态（internal — 测试断言面）。</summary>
    internal bool IsHelpOpen => _hostState.HelpOpen;

    /// <summary>ctrl+o 全局 transcript 模式引擎（M8-3/S6 收敛 — S5 TranscriptController 唯一实现）：
    /// 快照提供器拍摄消息全文行投影 + verbose 回调接 ReplView.SetVerboseMode；
    /// 分派/视口/footer 投影/Tick 由本外壳接线（详见 HandleTranscriptKey/SyncTranscriptView）。</summary>

    /// <summary>transcript 模式态（internal — 测试断言面）。</summary>
    internal bool IsTranscriptMode => _transcript.IsActive;

    /// <summary>专注模式态（TASK407 internal — 测试断言面）。</summary>
    internal bool FocusActive => _hostState.FocusMode;

    /// <summary>专注模式是否实际隐藏辅助面板（TASK407 internal — 测试断言面）。</summary>
    internal bool FocusLayoutHidden => _collab.View.FocusMode;

    /// <summary>当前输入草稿文本（TASK407 internal — 测试断言面）。</summary>
    internal string DraftText => _inputState.Input.Text;

    /// <summary>transcript 控制器（internal — 测试断言面：快照/滚动/搜索状态机）。</summary>
    internal TranscriptController Transcript => _transcript;

    /// <summary>备用屏控制器（TASK066 C3 — 对齐基准 AlternateScreen.tsx：transcript 全屏模态
    /// 从"视口独占"升级为 DEC 1049 真备用屏独占 + 鼠标跟踪组合；null = 不启用，
    /// 现役 inline 视口模式零破坏）。进出对称接线四处收口：ToggleTranscript /
    /// HandleTranscriptKey（q/Esc 内部退出路径）/ 引擎死亡防御 / WriteExit 兜底。</summary>

    /// <summary>备用屏控制器（internal — 测试断言面：激活态）。</summary>
    internal AlternateScreenController? AlternateScreen => _hostState.AlternateScreen;

    /// <summary>令牌用量记账器（S4 产出 — Driver 构造注入：引擎 token_usage 事件经 Driver 路由 RecordUsage；
    /// footer 右侧 TokenWarning 渲染源，FooterState.Tokens 接线）。</summary>

    /// <summary>命令使用记忆（S10 接线 — 斜杠命令提交时 RecordUse（提交即使用：TUI 无引擎侧执行成败回执，
    /// recently-used 分组语义 = 用户常用命令）；SlashSuggester 空查询分组投影数据源；退出 fire-and-forget 持久化）。</summary>

    /// <summary>bash 直通执行器（S10 接线 — `!` 前缀命令；shell 由 defaultShell 键解析 —
    /// DefaultShellResolver.Resolve(settings.defaultShell, isWindows)，未配置走平台默认）。</summary>
    internal BashDirectExecutor _bash;


    /// <summary>/prompt 透明化（TASK145 — 每轮注入项可回看）：展开目标轮折叠项全文 + 进入
    /// transcript 备用屏（鼠标/滚动/搜索全基建，与子代理查看同模式）+ 滚到顶；
    /// transcript 已激活时再触发 = 关闭。target 为 null 时取最新一轮注入项。</summary>
    /// <param name="target">要查看的注入项（点击命中时指定；null = 最近一轮）。</param>


    /// <summary>bash 直通完成结果缓冲（S10 接线 — ExecuteAsync 完成于线程池线程，AddMessage 必须回主循环线程
    /// （与渲染循环竞争 _collab.View.Messages），复用 /clear 的跨线程缓冲 + 主循环消费先例）。</summary>

    /// <summary>权限解释结果缓冲（P4 — 旁路模型调用在线程池完成，状态写入必须回主循环线程，
    /// 与 <see cref="_background.BashResults"/> 同一先例）。元素为 null 表示不可用。</summary>

    /// <summary>解释请求取消源（对话框结束/收起/重开时取消在途请求 — 不让它跑完整超时）。</summary>

    /// <summary>bash 直通超时守卫（S10 接线 — 执行命令允许超时：30s 杀进程树返回部分输出 + Interrupted）。</summary>
    private static readonly TimeSpan BashDirectTimeout = TimeSpan.FromMilliseconds(TuiParams.GetLong("ReplShell.BashDirectTimeoutMs")); // yaml默认 30000

    /// <summary>当前输入模式（TASK074 D1 — 对齐基准 inputModes.ts prompt/bash 两态；
    /// Bash 模式：空输入+! 进入，提交后退出回 Prompt；Esc+空输入退 Prompt）。</summary>

    /// <summary>当前输入模式（Prompt=发引擎 / Bash=本地直通）— 外部只读，切换经按键处理内部路径。</summary>
    public InputMode InputMode => _hostState.InputMode;

    /// <summary>切换输入模式 + 同步 ReplView 投影（TASK074 D2 — PromptInputBox 边框/提示符按 mode 变色）。</summary>


    /// <summary>@ 文件补全数据层（S10 接线 — 构造注入工作区根；null = 禁用降级无建议）。</summary>

    /// <summary>@ 文件补全当前建议投影（CommandSuggestion 形态喂 SuggestionBox 渲染 — label=相对路径；
    /// null = 未激活。选中索引复用 _inputState.Suggester 通道变量 _atState.Index）。</summary>
    internal readonly SuggestionState<CommandSuggestion> _atState = new();

    /// <summary>@ 文件补全选中索引（SuggestionBox 导航）。</summary>

    /// <summary>@ 文件补全抑制 token（Esc 关闭后同一 token 不再建议 — 对齐 SlashSuggester.Dismiss 抑制语义）。</summary>

    /// <summary>shell 命令补全器（TASK074 D3 — 对齐基准 useTypeahead getShellCompletions 分支：
    /// bash mode 下从 PATH 扫描可执行文件按前缀过滤）。会话级快照（构造时扫描 PATH 缓存）。</summary>

    /// <summary>shell 命令补全当前建议投影（CommandSuggestion 形态喂 SuggestionBox 渲染；
    /// null = 未激活。选中索引复用 _shellState.Index）。</summary>
    internal readonly SuggestionState<CommandSuggestion> _shellState = new();

    /// <summary>shell 命令补全选中索引（SuggestionBox 导航）。</summary>

    /// <summary>动态通知队列（S4 产出 — footer 行 2 右侧渲染源；帧拍 Tick 推进到期/出队，
    /// 种子 effort 提示经 Enqueue 一次性入队保留首屏语义）。</summary>

    /// <summary>键盘输入泵（DSG042/TASK077 — 通道抽象：宿主注入 RawStdinPump，
    /// 未注入回退 Win32InputPump；旧 ReadKeyPump 已归档，见 TASK121）。</summary>
    internal IInputPump _inputPump;

    /// <summary>剪贴板写入委托（TASK059 — Ctrl+C 复制最后 assistant 消息；宿主注入引擎
    /// IClipboardService 适配，Core 零依赖不持接口；null = 复制能力降级无操作）。</summary>

    /// <summary>终端文本选区状态机（TASK066 C6 连线 — 鼠标 Press/Drag/Release 路由 +
    /// 选中即复制源；构造注入测试可控实例（含可控时钟 — 双击多击判定），null = 构造默认实例
    /// 能力恒在，对齐 EscClock 注入先例）。</summary>

    /// <summary>选区状态机（internal — 测试断言面：锚点/活动点/选区固化态）。</summary>
    internal SelectionState Selection => _inputState.Selection;

    /// <summary>附件集合（E4 接线 — internal 测试断言面：登记数/占位编号/孤儿修剪验证）。</summary>
    internal AttachmentList Attachments => _inputState.Attachments;

    /// <summary>选中即复制委托（TASK066 C6 — 鼠标 Release 选区固化后经 GetSelectedText
    /// 提取文本回调宿主剪贴板；对齐 clipboard 注入先例，宿主装配可复用同一注入值；
    /// null = 复制能力降级无操作 — 选区交互仍可用仅不复制）。</summary>

    /// <summary>待发送图片附件集合（E4 接线 — 粘贴通道图片行登记 + [Image #N] 占位引用维护；
    /// 提交时冻结快照后清空归下回合；对齐基准 pastedContents 状态 — PromptInput.tsx:1173-1176）。</summary>

    /// <summary>图片文件读取委托（E4 接线 — 宿主读文件→base64 构造附件，参数 = 清理后图片路径，
    /// 返回 null = 读失败/无能力，该行回退非图片处理纯文本粘贴；Core 零 IO，对齐 clipboard
    /// 注入先例；null = 无文件读取能力，图片路径粘贴降级纯文本零行为变化）。</summary>

    /// <summary>剪贴板图片读取委托（TASK066 板块 E 收尾 — chat:imagePaste 键主动读取通道：
    /// alt+v/ctrl+v 触发，返回附件（null = 剪贴板无图片/读取失败 → footer 通知降级）；
    /// Core 零依赖不启动进程 — 宿主注入（win32 PowerShell Get-Clipboard 形态），对齐
    /// loadImageFromFile 注入先例；null = 能力降级按键无操作零行为变化）。</summary>

    /// <summary>剪贴板读取会话进行中（防重入 — PowerShell 读取耗时 ~1s 期间连按
    /// alt+v/ctrl+v 不重复触发，对齐 _uiState.ExternalEditorActive 先例）。</summary>

    /// <summary>剪贴板贴图进行中任务句柄（fire-and-forget 保留引用 — internal 测试 await 面）。</summary>

    /// <summary>剪贴板图片结果缓冲（TASK066 板块 E 收尾 — 完成于线程池线程，附件登记/
    /// 通知反馈必须回主循环线程（与渲染循环竞争 _inputState.Input/_hostState.Notifications），复用外部编辑器
    /// 跨线程缓冲 + DrainEngine 主循环消费先例：null = 剪贴板无图片/失败信号）。</summary>

    /// <summary>主题持久化委托（S11 遗留#1 — /theme 合法切换后宿主写回引擎 settings.json；
    /// 宿主注入 IConfigurationService.SetAsync 适配，Core 零依赖；null = 持久化降级会话级生效）。</summary>

    /// <summary>后台任务停止委托（M8-8 后续 — 空闲态 x 停止面板运行中任务，参数 = (kind, taskId)；
    /// 宿主注入引擎停止转发（进程内 EngineTurnClient / bridge BridgeEngine — IReplEngine 多态统一面），
    /// Core 零依赖不持接口（对齐 clipboard 注入先例）；null = 停止能力降级，x 走正常字符插入）。</summary>

    /// <summary>后台任务详情对话框开（M8-8 登记遗留收口 — 选中态 Enter 挂载，Esc/left 关闭；
    /// 对齐 _hostState.HelpOpen 轻量模态先例 — 对话框快照构造无协调器，挂载态由本标记承载分派路由；
    /// 激活期间分派链插入选中态之前吞全部按键，关闭后回选中态继续导航）。</summary>

    /// <summary>后台任务详情对话框态（internal — 测试断言面）。</summary>
    internal bool IsBackgroundTaskDetailOpen => _dialogs.BackgroundTaskDetailOpen;

    /// <summary>外部编辑器启动委托（TASK064 P3 — 基准 defaultBindings.ts:83-84 ctrl+g/ctrl+x ctrl+e →
    /// chat:externalEditor → $EDITOR）：输入文本 → 编辑后文本；null = 编辑器失败/取消降级丢弃。
    /// Core 零依赖不启动进程 — 宿主注入（对齐 clipboard/onStopTask 注入先例）。</summary>

    /// <summary>外部编辑器会话进行中（防重入 — 编辑器未收尾前再按 ctrl+g 无操作，不并发开两个编辑器）。</summary>

    /// <summary>外部编辑器进行中任务句柄（fire-and-forget 保留引用 — internal 测试 await 面）。</summary>

    /// <summary>外部编辑器完成结果缓冲（TASK064 P3 — 完成于线程池线程，FillInput 必须回主循环线程
    ///（与渲染循环竞争 _inputState.Input），复用 bash 直通跨线程缓冲 + DrainEngine 主循环消费先例）：
    /// 元组 = (发起时原文, 编辑后文本 — null = 编辑器失败/取消丢弃信号)。</summary>

    /// <summary>键位绑定表（TASK066 板块 B 连线 B4 — 全局键层表驱动数据源）：
    /// esc 识别（chat:cancel）与 ctrl 组合分派（chat:externalEditor/app:toggleTranscript/app:redraw/
    /// history:search/chat:stash/app:exit）等非模态全局键匹配走 MatchAction/MatchSequence/
    /// IsSequenceStart 查询（用户表覆盖/解绑即生效）；
    /// 默认 KeybindingProfile.Default（构造不注入 = 零行为变化 — 既有测试契约兜底）；
    /// 模态内部键（权限对话框数字键/模型选择器方向键/transcript less 键位）保持硬编码，渐进式后续迁移。</summary>
    internal KeybindingProfile _keybindings;

    /// <summary>vim 编辑引擎（TASK066 板块 E 连线 E3 — 构造 vimMode 注入，基准 PromptInput.tsx:2243
    /// isVimModeEnabled() ? VimTextInput : TextInput 装配分支的 C# 等价；null = vim 关闭零行为变化）：
    /// INSERT 透传原编辑链引擎仅记账（基准 useVimInput.ts:209-229）、NORMAL 拦截按键驱动命令状态机
    ///（基准 transitions.ts）；镜像经 <see cref="SyncVimMirror"/> 回写（宿主真身 → 引擎镜像通道 —
    /// 基准每次按键实时读 props.value/textInput.offset 的等价物，useVimInput.ts:72/82/182）。</summary>

    /// <summary>序列前缀首键（M2 → B4 数据源化 — 原布尔 _ctrlXPrefix 升级承载首键数据）：
    /// IsSequenceStart 命中的序列首键（默认 ctrl+x ctrl+e / ctrl+x ctrl+k 的 ctrl+x）置位等待后续，
    /// 紧随其后的第二键经 MatchSequence 完整触发分派（chat:externalEditor 等序列 action）；
    /// HandleCtrlKey 入口捕获复位 — 任何其他 ctrl 键到达即作废前缀态（无超时简化：基准无超时，
    /// 陈旧前缀由下一次 ctrl 键到达自然清除；序列首键自身重新置位延续等待 — readline 前缀语义，
    /// 可扩展承载后续序列键，表驱动后用户表可自行绑定新序列）；
    /// 非 ctrl 键由 HandleKeyPress 入口清除；null = 无挂起前缀。</summary>

    /// <summary>导出对话对话框挂载态（S12 四域接线 — /export 命令拦截挂载 ExportDialog 模态；
    /// null = 未挂载；互斥由分派链序保证 — 模态激活期间其余对话框触发键被吞）。</summary>

    /// <summary>导出快照文本（S12 — 挂载时 TranscriptExporter.Export 一次性拍平；
    /// string 不可变 = 防御拷贝，挂载后滚动区变化不影响导出内容）。</summary>

    /// <summary>导出文件写委托（S12 — ExportDialog 确认 File 目标后写盘；参数 = 导出全文，
    /// 返回写入文件名（null = 失败）；Core 零依赖不触 IO — 宿主注入，对齐 clipboard 注入先例）。</summary>

    /// <summary>导出文件写完成结果缓冲（S12 — 完成于线程池线程，通知反馈必须回主循环线程
    ///（与渲染循环竞争 _hostState.Notifications），复用 bash 直通跨线程缓冲 + DrainEngine 主循环消费先例）：
    /// null = 写盘失败信号。</summary>

    /// <summary>快速打开对话框挂载态（S12 四域接线 — ctrl+shift+p 触发挂载；
    /// null = 未挂载；互斥由分派链序保证）。</summary>

    /// <summary>全局搜索对话框挂载态（S12 四域接线 — ctrl+shift+f 触发挂载；
    /// null = 未挂载；互斥由分派链序保证）。</summary>

    /// <summary>会话选择器对话框挂载态（/session /resume 命令选择历史会话 — 替代 CLI Selector；
    /// null = 未挂载；互斥由分派链序保证 — 模态激活期间其余对话框触发键被本分支吞掉）。</summary>

    /// <summary>空闲返回对话框挂载态（TASK066 板块 D D1+D7/D8 — 空闲超阈值提交时拦截挂载；
    /// null = 未挂载；互斥由分派链序保证 — 模态激活期间其余对话框触发键被吞）。</summary>

    /// <summary>空闲返回暂存待发输入（挂载期间拦截的本次提交 — 元组 = 显示形态 + 提交形态，
    /// 对齐 _hostState.QueuedInputs 元组语义；null = 无挂起。消费后按动作分发：Continue/Clear/Never 重发、
    /// Dismiss 恢复输入框（基准 REPL.tsx:3332 setIdleReturnPending({input, idleMinutes})）。</summary>

    /// <summary>上次回合完成时间戳（ms — DrainEngine 里 TurnCompleted/TurnInterrupted 事件到达时刷新；
    /// 0 = 无完成回合，空闲判定跳过 = 首回合前不触发 — 基准 lastQueryCompletionTimeRef.current &gt; 0 门槛）。</summary>

    /// <summary>空闲返回不再询问标志（Never 选项 — 会话级持久；基准写全局配置 idleReturnDismissed
    /// 的会话内等价，跨会话持久化留宿主通道后续接线）。</summary>

    /// <summary>空闲返回触发阈值（分钟 — 构造 idleReturnThresholdMinutes 注入，默认 75；
    /// 基准 REPL.tsx:3326 CLAUDE_CODE_IDLE_THRESHOLD_MINUTES 默认 75，宿主读 env 后传参 — Core 不读 env 惯例）。</summary>

    /// <summary>statusline 模板（statusline 键激活 — /statusline format 写入的模板文本；
    /// null = 未启用零渲染变化。每帧 SyncStatusLine 渲染变量替换后投影 FooterState.StatusLine）。</summary>

    /// <summary>statusline {model} 变量实时源（Host 闭包 IFastModeService.PrimaryModelId；
    /// null = {model} 渲染为空 — Core 不依赖引擎服务惯例）。</summary>

    /// <summary>gitignore 过滤委托（respectGitignore 键激活 — Host 读 settings + 加载 .gitignore 构造闭包；
    /// null = 仅硬编码忽略目录生效零行为变化）。</summary>

    /// <summary>空闲返回 token 门槛（构造 idleReturnTokenThreshold 注入，默认 100_000；
    /// 基准 REPL.tsx:3327 CLAUDE_CODE_IDLE_TOKEN_THRESHOLD 默认 100_000 — 小对话不弹）。</summary>

    /// <summary>全局搜索根目录（S12 — 构造 workspaceRoot 注入留存；对话框构造透传搜索源）。</summary>

    /// <summary>全局搜索源（S12 四域接线 — 宿主注入 rg 执行器/测试注入假源；null = 无后端降级）。</summary>

    /// <summary>全局搜索防抖待派发时间戳（S12 — 查询变化记帧拍时间戳，Tick 到期派发；
    /// 0 = 无待派发。禁 Task.Delay — 对齐 ToolGroupAggregator.OnFrame 帧拍时间戳先例）。</summary>

    /// <summary>全局搜索已派发查询（防抖幂等 — 查询与已派发一致时不重复派发）。</summary>

    /// <summary>全局搜索进行中令牌源（S12 — 组件不持运行中任务契约：宿主持有，
    /// 重入派发先 Cancel 旧令牌（取消为常态 — 组件保留已收集部分静默收尾），关闭时终结）。</summary>

    /// <summary>主循环存活标记（internal — 退出安全测试断言面：Esc/Ctrl+C 永不置 false）。</summary>
    internal bool IsRunning => _renderState.Running;

    /// <summary>登录门禁开（driver 投影 — 引擎 session_info 报告；false 时提交本地反馈不调引擎）。</summary>
    internal bool LoginGateOpen => _driver.IsLoggedIn;

    /// <summary>启动 banner（首项 — 真实引擎由 session_info 事件原地更新）。</summary>
    internal readonly BannerItem _banner;

    /// <summary>种子消息（Demo 模拟模式示例内容；真实引擎为空）。</summary>
    internal IReadOnlyList<IScrollItem> _seedMessages;

    /// <summary>启动行（TASK077 — DEC 1049 备用屏不保存 scrollback，退出后重输出恢复历史）。
    /// 宿主在构造后、Run 前调用 <see cref="AddStartupLine"/> 添加（TASK108 P12 — 带语义分色）。</summary>

    /// <summary>引擎装配期提示行文本（宿主启动时经 <see cref="AddStartupLine"/> 注入；
    /// 首拍 session_info 到达后由 <see cref="TryRetireStartupLine"/> 撤除 — 单一文本源，避免宿主与外壳各写一份）。</summary>
    public const string EngineStartingLine = "引擎启动中…";

    /// <summary>添加启动行（宿主在 Run 前调用 — 退出备用屏后重输出到 scrollback 恢复历史）。
    /// 默认 <see cref="StartupLineKind.Status"/>（dim）；诊断行显式传 Diagnostic。</summary>


    /// <summary>
    /// 撤除启动诊断行（引擎就绪后收掉"引擎启动中…"）— 帧高收缩 1 行，走 InlineComposer 收缩路径
    ///（内容整体上移 + 擦掉底部腾空行）。
    /// <para>**仅在整帧仍装得进终端（留 1 行余量）时撤除**：inline 每行收尾的 CRLF 会多占一行
    /// （光标落点），内容高 + 1 &gt; 终端行数时顶部行早已被顶进 scrollback，物理不可变 ——
    /// 强改会让 InlineComposer 判定"变更落在 scrollback 区"走 fullReset（2J+3J），
    /// 把用户 scrollback 全清掉。多留一行提示比毁掉历史划算，故此处直接放弃（返回 false）。</para>
    /// </summary>
    /// <param name="text">启动行原文（通常 <see cref="EngineStartingLine"/>）。</param>
    /// <returns>已撤除 true；未找到或帧已高于终端 false。</returns>


    /// <summary>inline（主屏 log-update）渲染模式 — 默认；false = 视口全屏 diff（旧模式）。</summary>

    /// <summary>kitty 键盘协议启用（TASK151 — WT 物理 ctrl+shift 快捷键消歧义；Run 开启、WriteExit 对称关闭）。</summary>

    internal readonly ScreenBuffers _screenBuffers = new();

    /// <summary>强制全量重绘标记（S6 任务 8 — ctrl+l 清 Screen 下一帧全量重绘；消费后复位）。</summary>

    /// <summary>inline 主屏浏览态（TASK109 P19 — 滚轮进入，见 <see cref="EnterInlineBrowse"/>）：
    /// 帧高从「内容高」切到「视口高 − 1」，消息区按 ScrollBox.ScrollTop 回看历史；
    /// 任意按键 / 滚回底部 / 回合开始 → 退出，恢复全量帧（内容重新落回终端 scrollback）。</summary>

    /// <summary>进入浏览首帧待施加的滚轮位移（帧高切换当帧 ScrollBox 的 maxScroll 才结算 —
    /// 在 Render 之后再施加，下一帧生效；连续滚动时直接走 ScrollBy 无此延迟）。</summary>

    /// <summary>上次渲染拍观察到的终端视口行数（inline 高度变化检测 — reflow 后强制 fullReset）。</summary>

    /// <summary>transcript 冻结行当前折行宽度（0 = 本会话未折过 — 首帧或宽度变化时重折）。</summary>

    /// <summary>busy 中引擎死亡的缓冲拍计数（B-2 — 一拍等待残余终态事件，防挂死上限）。</summary>

    /// <summary>视口模式上帧光标物理位（6.13 空帧零输出 — 位不变跳过定位序列）。</summary>

    /// <summary>stdin 静默 gap 自愈检测器（基准 App.tsx:30-35 STDIN_RESUME_GAP_MS — tmux/ssh 重连后重断言终端模式）。</summary>

    /// <summary>stdin 静默 gap 阈值（ms）— 超过即重断言终端模式（bracketed paste 等可能被外部重置）。</summary>
    internal static readonly long TerminalResumeGapMs = TuiParams.GetLong("ReplShell.TerminalResumeGapMs"); // yaml默认 5000
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    /// <summary>事件驱动唤醒信号 — 有键/引擎事件时置位，<see cref="PaceTick"/> 节拍等待
    /// 提前结束（输入回显/流式输出低延迟 — 基准事件驱动渲染 16ms 节流的轮询近似）。</summary>

    /// <summary>强制重绘空白前置帧（零尺寸屏 — InlineComposer 判 prev.Cols ≠ next.Cols 走
    /// FullReset 路径：2J+3J+光标归位 绝对锚定整帧重绘；缓存复用零分配）。</summary>

    /// <summary>滚动区已请求清屏标记（M8-5 — /clear 回调置位，主循环渲染前消费；volatile 跨线程）。</summary>

    /// <summary>inline 模式上一帧尾光标（内容坐标）。</summary>

    /// <summary>inline 模式尺寸重建后的旧帧（跨尺寸 diff：增长走 append、宽度变走 fullReset）。</summary>

    /// <summary>创建外壳 — engine=引擎交互面；banner=启动横幅（首项）；output=渲染 writer；
    /// inline=渲染模式（默认主屏 log-update）；seedMessages=种子消息（banner 之后、spinner 之前）；
    /// commands=斜杠命令清单（宿主注入；null = 无补全能力）；
    /// codeHighlighter=代码高亮插件（M7-5 卫星注入；null = 高亮禁用降级纯文本）；
    /// sizeSource=终端尺寸源（resize 事件化注入面；null = Console 轮询默认实现）；
    /// clipboard=剪贴板写入委托（TASK059 Ctrl+C 复制；null = 复制降级无操作）；
    /// themeName=主题配置名（S9 接线 — ThemeSelection.Resolve 解析，null/未知名回退 dark）；
    /// commandUsage=命令使用记忆（S10 接线 — 宿主启动加载持久化数据注入；null = 空记忆）；
    /// workspaceRoot=工作区根目录（S10 接线 — @ 文件补全索引根；null = @ 补全禁用降级）；
    /// onStopTask=后台任务停止委托（M8-8 后续 — 空闲态 x 停止面板运行中任务，参数 = (kind, taskId)；
    /// null = 停止能力降级，x 走正常字符插入）；
    /// streamingProjector=流式 Markdown 块级增量投影器（方案 B 卫星注入；null = 纯文本降级 M8-1 行为）；
    /// launchExternalEditor=外部编辑器启动委托（TASK064 P3 — ctrl+g 编辑当前输入；
    /// 输入文本 → 编辑后文本，null = 失败/取消降级丢弃；null 委托 = 能力降级 ctrl+g 无操作）；
    /// saveExportAsync=导出文件写委托（S12 — /export 确认 File 目标后写盘；导出全文 →
    /// 写入文件名（null = 失败）；null 委托 = 文件导出降级错误反馈）；
    /// searchSource=全局搜索源（S12 — ctrl+shift+f 对话框搜索后端；宿主注入 rg 执行器，
    /// null = 无后端降级提示 rg 不可用）；
    /// terminalStatus=终端状态协调器（TASK066 A5-A8 — 标题/21337 tab/9;4 进度三路输出；
    /// null = 能力降级全静默）；
    /// keybindings=键位绑定表（TASK066 B4 — 全局键层数据源；null = KeybindingProfile.Default
    /// 零行为变化；宿主注入 KeybindingLoader 用户合并表 — ~/.jcc/keybindings.json 覆盖默认键）；
    /// alternateScreen=备用屏控制器（TASK066 C3 — transcript 全屏模态升级 DEC 1049 真备用屏 +
    /// 鼠标跟踪组合；null = 不启用，现役 inline 视口模式零行为变化 — 既有测试契约兜底；
    /// 宿主装配：new AlternateScreenController(output.Write) 注入）；
    /// selection=终端文本选区状态机（TASK066 C6 — 鼠标 Press/Drag/Release 路由与选中即复制的
    /// 状态载体；null = 构造默认实例能力恒在；测试注入可控时钟实例驱动双击多击判定）；
    /// copySelection=选中即复制委托（TASK066 C6 — 鼠标 Release 选区固化后提取文本回调；
    /// null = 复制能力降级无操作 — 选区交互仍可用仅不复制）；
    /// idleReturnThresholdMinutes=空闲返回触发阈值分钟（TASK066 板块 D — null = 默认 75；
    /// 宿主读 CLAUDE_CODE_IDLE_THRESHOLD_MINUTES env 后传参，Core 不读 env 惯例）；
    /// idleReturnTokenThreshold=空闲返回 token 门槛（TASK066 板块 D — null = 默认 100_000；
    /// 宿主读 CLAUDE_CODE_IDLE_TOKEN_THRESHOLD env 后传参，小对话不弹）；
    /// loadImageFromFile=图片文件读取委托（E4 接线 — 粘贴通道图片行识别后宿主读文件→base64
    /// 构造附件；参数 = 清理后路径，返回 null = 读失败该行回退纯文本粘贴；null 委托 = 无文件
    /// 读取能力，图片路径粘贴整体降级纯文本零行为变化）；
    /// vimMode=vim 编辑模式开关（TASK066 板块 E 连线 E3 — 基准 PromptInput.tsx:2243
    /// isVimModeEnabled() ? VimTextInput : TextInput 装配分支；默认 false = 零行为变化，
    /// 宿主读引擎 settings vimMode 传 true 开启）；
    /// wheelBaseLines=滚轮加速度基础步长（TASK066 C5 P3 — null = 默认 1；宿主读
    /// CLAUDE_CODE_SCROLL_SPEED env 经 WheelSpeedTracker.ParseScrollSpeedBase 解析传参 —
    /// 基准 readScrollSpeedBase :305-310 clamp (0,20]；Core 不读 env 惯例同 idleReturn 阈值）；
    /// readClipboardImage=剪贴板图片读取委托（TASK066 板块 E 收尾 — chat:imagePaste 键
    ///（win 默认 alt+v / 其余 ctrl+v — 基准 defaultBindings.ts:15 平台分支）主动读取：
    /// 无参 → 附件（null = 剪贴板无图片/读取失败 → footer 通知"剪贴板未找到图片"降级 —
    /// 基准 PromptInput.tsx:1624-1632）；Core 零依赖不启动进程 — 宿主注入（win32
    /// PowerShell Get-Clipboard 形态），null 委托 = 能力降级按键无操作零行为变化，
    /// 对齐 loadImageFromFile 注入先例）。</summary>
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable CS8618  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    public ReplShell(
        IReplEngine engine,
        BannerItem banner,
        TextWriter output,
        ReplShellOptions? options = null)
    {
        options ??= new ReplShellOptions();
        _engine = engine;
        _banner = banner;
        _output = output;
        ApplyPresentationOptions(options);
        ApplyCallbackOptions(options);
        ApplyInputOptions(options);
        InitializeControllers(options, ResolveStreamingAllowed(options.AllowStreamingText));
        ApplyVimCursorShape();
    }

    private void ApplyPresentationOptions(ReplShellOptions options)
    {
        _renderState.SyncOutputSupported = TerminalCapabilities.IsSynchronizedOutputSupported();
        _renderState.Inline = options.Inline;
        _seedMessages = options.SeedMessages ?? [];
        _collab.CommandUsage = options.CommandUsage ?? new CommandUsageMemory();
        _hostState.SlashArgumentCompletion = options.SlashArgumentCompletion;
        _hostState.SlashArgumentEnterTyped = options.SlashArgumentEnterTyped;
        _hostState.ComposerUndoRedo = options.ComposerUndoRedo;
        _hostState.VimExtraBindings = options.VimExtraBindings;
        _hostState.VimRedoKey = options.VimExtraBindings && options.VimRedoKey;
        _hostState.TuiFocusMode = options.TuiFocusMode;
        _hostState.TuiFocusHidePanels = options.TuiFocusMode && options.TuiFocusHidePanels;
        _hostState.TuiTranscriptSelect = options.TuiTranscriptSelect;
        _hostState.TuiTranscriptYank = options.TuiTranscriptSelect && options.TuiTranscriptYank;
        _hostState.TuiWorkspace = options.TuiWorkspace;
        _hostState.TuiWorkspacePreview = options.TuiWorkspace && options.TuiWorkspacePreview;
        _hostState.TuiWorkspaceSubagent = options.TuiWorkspace && options.TuiWorkspaceSubagent;
        _workspace.Enabled = _hostState.TuiWorkspace;
        _workspace.PreviewEnabled = _hostState.TuiWorkspacePreview;
        _workspace.SubagentEnabled = _hostState.TuiWorkspaceSubagent;
        _hostState.TranscriptSequencePending = false;
        _inputState.Suggester = options.Commands is { Count: > 0 }
            ? new SlashSuggester(options.Commands, new CommandGrouping(_collab.CommandUsage), options.SlashArgumentCompletion, options.SlashArgumentEnterTyped)
            : null;
        _sizeSource = options.SizeSource ?? new ConsoleTerminalSizeSource();
        _hostState.TerminalStatus = options.TerminalStatus;
        _renderState.KittyKeyboard = options.KittyKeyboard;
        _collab.Theme = ThemeSelection.Resolve(options.ThemeName);
        _collab.Spinner.Frames = TerminalCapabilities.DetectSpinnerFrames();
        _hostState.AlternateScreen = options.AlternateScreen;
        _inputState.Selection = options.Selection ?? new SelectionState();
        _uiState.IdleReturnThresholdMinutes = options.IdleReturnThresholdMinutes ?? 75;
        _uiState.IdleReturnTokenThreshold = options.IdleReturnTokenThreshold ?? 100_000;
        _hostState.StatusLineTemplate = options.StatusLineTemplate;
        _hostState.StatusLineAlignment = options.StatusLineAlignment;
        _hostState.FooterHint = options.FooterHint;
        _callbacks.StatusLineModelProvider = options.StatusLineModelProvider;
        _callbacks.StatusLineCwdProvider = options.StatusLineCwdProvider;
        _callbacks.StatusLineBranchProvider = options.StatusLineBranchProvider;
    }

    private void ApplyCallbackOptions(ReplShellOptions options)
    {
        _callbacks.CopyToClipboard = options.Clipboard;
        _background.SaveThemeAsync = options.SaveThemeAsync;
        _background.LaunchExternalEditor = options.LaunchExternalEditor;
        _background.SaveExportAsync = options.SaveExportAsync;
        _background.WorkspaceRoot = options.WorkspaceRoot;
        _background.OnStopTask = options.OnStopTask;
        _hostState.SearchSource = options.SearchSource;
        _callbacks.CopySelection = options.CopySelection;
        _callbacks.WorkspaceFileLoader = options.WorkspaceFileLoader;
        _callbacks.OpenUrl = options.OpenUrl;
        _callbacks.OpenFile = options.OpenFile;
        _callbacks.LoadImageFromFile = options.LoadImageFromFile;
        _callbacks.GitignorePredicate = options.GitignorePredicate;
        _callbacks.ReadClipboardImage = options.ReadClipboardImage;
        _callbacks.IsLightTerminalBackground = options.IsLightTerminalBackground;
        _callbacks.KeybindingConfigPath = options.KeybindingConfigPath;
        _background.ReloadTuiAsync = options.ReloadTuiAsync;
    }

    private void ApplyInputOptions(ReplShellOptions options)
    {
        _inputState.ShellCompleter = options.ShellCompleter ?? new ShellCompleter();
        _inputPump = options.InputPump ?? new Win32InputPump();
        _keybindings = options.Keybindings ?? KeybindingProfile.Default;
        _hostState.Permission.ModeCycleRequested += CyclePermissionMode;
        _transcript = new TranscriptController(
            BuildTranscriptSnapshot,
            verbose => _collab.View.SetVerboseMode(verbose),
            OpenTranscriptInEditor,
            text => _callbacks.CopyToClipboard?.Invoke(text),
            status => _hostState.Notifications.Enqueue(status),
            _hostState.TuiTranscriptSelect,
            _hostState.TuiTranscriptYank);
        _inputState.AtFileSuggester = options.WorkspaceRoot is null ? null : new AtFileSuggester(options.WorkspaceRoot, isIgnored: _callbacks.GitignorePredicate);
        var (shellFileName, commandFlag) = DefaultShellResolver.Resolve(options.DefaultShell, OperatingSystem.IsWindows());
        _bash = new BashDirectExecutor(shellFileName, commandFlag);
        _inputState.Input.ConfigureUndoRedo(
            enabled: options.ComposerUndoRedo || options.VimExtraBindings,
            restoreAttachments: options.ComposerUndoRedo && options.ComposerUndoAttachments,
            captureAttachments: () => _inputState.Attachments.CaptureState(),
            restoreAttachmentsAction: state => _inputState.Attachments.RestoreState(state));
        _inputState.VimEngine = options.VimMode
            ? new VimEngine { ExtraBindings = options.VimExtraBindings, RedoEnabled = options.VimExtraBindings && options.VimRedoKey }
            : null;
        _wheelSpeed = new WheelSpeedTracker(() => WheelClock(), options.WheelBaseLines ?? 1);
    }

    private void InitializeControllers(ReplShellOptions options, bool streamingAllowed)
    {
        _driver = new ReplBridgeDriver(_collab.View, _collab.Spinner, _banner, BeginPermissionRequest, options.CodeHighlighter, _collab.TokenUsage, _sizeSource, options.StreamingProjector, options.IssueOwnerRepo, options.ShellTimeoutSeconds, allowStreamingText: streamingAllowed, onAuthSettled: options.OnAuthSettled, workspaceRoot: options.WorkspaceRoot);
        _mouse = new MouseController(this);
        _render = new RenderController(this);
        _inputCtrl = new InputController(this);
        _dialogCtrl = new DialogController(this);
        _interactionCtrl = new InteractionController(this);
        _vimCtrl = new VimController(this);
        _uiStateCtrl = new UiStateController(this);
        _askCtrl = new AskQuestionController(this);
        _commandFlow = new CommandFlowController(this);
        _submitCtrl = new SubmitController(this);
        _lifecycle = new LifecycleController(this);
    }

    private static bool ResolveStreamingAllowed(bool? allowStreamingText) =>
        allowStreamingText ?? StreamingPreviewPolicy.ShouldAllowStreaming(
            reducedMotion: TuiMotion.ReducedMotionEnabled,
            isWindows: OperatingSystem.IsWindows(),
            wtSession: Environment.GetEnvironmentVariable("WT_SESSION"));
#pragma warning restore CS8618

    /// <summary>TASK078 — 引擎就绪后注入真实服务（后台预热完成时调用）。
    /// 更新斜杠补全/主题/命令记忆/状态栏等首帧占位为真实值。
    /// 幂等 — 重复调用只更新值不重构造 suggester（已就绪时）。</summary>


    /// <summary>视图（测试断言面）。</summary>
    internal ReplView View => _collab.View;

    /// <summary>输入缓冲（测试注入面）。</summary>
    internal InputBuffer Input => _inputState.Input;

    /// <summary>vim 引擎（TASK066 E3 — internal 测试断言面：模式/镜像/命令状态机；null = vim 关闭）。</summary>
    internal VimEngine? Vim => _inputState.VimEngine;

    /// <summary>回合进行中（turn_started 后未 completed/interrupted — 事件驱动）。</summary>
    internal bool IsBusy => _driver.IsBusy;

    /// <summary>主循环运行标记（false = Esc/Ctrl+C/引擎死亡请求退出）。</summary>
    internal bool Running => _renderState.Running;

    /// <summary>权限对话框协调器（宿主权限桥 Begin/Wait 消费面 + 测试断言面）。</summary>
    public PermissionCoordinator Permission => _hostState.Permission;

    /// <summary>
    /// 问答同步桥（宿主 TuiAskBridge 接线点）：挂起问答对话框 + 同步阻塞等用户按键，
    /// 引擎线程（回合后台线程）等待 — 主循环线程驱动按键/后台回调唤醒（对齐 ConfirmCommand 先例）。
    /// 取消令牌触发时只置取消请求标记，由主循环帧拍统一关闭对话框（避免引擎线程跨线程改 UI 状态）。
    /// </summary>
    /// <param name="questions">问题列表</param>
    /// <param name="cancellationToken">引擎回合取消令牌</param>
    /// <returns>用户答案 / 取消 / Deferred</returns>


    /// <summary>请求关闭挂起问答（引擎取消令牌回调 — 线程安全标记，主循环帧拍消费）。</summary>


    /// <summary>挂起问答对话框（插入滚动区，模态路由生效；不阻塞 — 测试注入形态）。</summary>


    /// <summary>完成问答并移除对话框项。</summary>


    /// <summary>后台回调到达/引擎取消请求时关闭挂起问答（主循环帧拍探测）。</summary>


    /// <summary>命令交互对话框协调器（TASK065 F2 — 宿主命令桥 Begin/Wait 消费面 + 测试断言面）。</summary>
    public CommandDialogCoordinator CommandDialog => _dialogs.CommandDialog;

    /// <summary>问答对话框协调器（宿主问答桥消费面 + 测试断言面）。</summary>
    public AskQuestionCoordinator AskQuestions => _dialogs.AskQuestions;

    /// <summary>后台回调探测（宿主绑定通知队列；问答挂起期间为 true 时自动关闭对话框并返回 Deferred）。</summary>
    internal Func<bool>? AskQuestionInterruptProbe { get; set; }

    /// <summary>模型选择器协调器（测试断言面）。</summary>
    internal ModelPickerCoordinator ModelPicker => _dialogs.ModelPicker;

    /// <summary>斜杠补全状态机（测试断言面；null = 无命令清单）。</summary>
    internal SlashSuggester? Suggester => _inputState.Suggester;

    /// <summary>@ 文件补全当前建议（S10 接线 — 测试断言面；null = 未激活）。</summary>
    internal IReadOnlyList<CommandSuggestion>? AtSuggestions => _atState.Items;

    /// <summary>@ 文件补全选中索引（测试断言面）。</summary>
    internal int AtSuggestionIndex => _atState.Index;

    /// <summary>shell 命令补全当前建议（TASK074 D3 — 测试断言面；null = 未激活）。</summary>
    internal IReadOnlyList<CommandSuggestion>? ShellSuggestions => _shellState.Items;

    /// <summary>shell 命令补全选中索引（测试断言面）。</summary>
    internal int ShellSuggestionIndex => _shellState.Index;

    /// <summary>命令使用记忆（S10 接线 — 测试断言面：RecordUse 记账验证）。</summary>
    internal CommandUsageMemory CommandUsage => _collab.CommandUsage;

    /// <summary>历史反向搜索激活态（Ctrl+R — 测试断言面）。</summary>
    internal bool IsSearching => _hostState.Search is not null;

    /// <summary>消息光标导航协调器（交互层 Step1 — 测试断言面）。</summary>
    internal MessageCursor CursorNav => _inputState.CursorNav;

    /// <summary>输入历史环（测试断言面）。</summary>
    internal HistoryRing History => _inputState.History;

    /// <summary>历史种子注入（宿主启动时从 transcript 加载最近输入）。</summary>


    /// <summary>主循环 — 每拍：排空键盘 → 排空引擎事件 → 差分上屏 → 对齐 50ms。
    /// S9 接线 — 进入前隐藏硬件光标（DEC 25：帧内自绘输入光标，双光标错位；退出 WriteExit 尾对称恢复）；
    /// S7 接线 — 启用 bracketed paste（DEC 2004）：支持终端的粘贴内容被 200~/201~ 标记包裹整块到达
    ///（ReadKey 通道经 DrainInput 重组为 Paste 事件），退出 WriteExit 尾对称 Disable。</summary>
    public void Run()
    {
        CursorLifecycle.HideCursor(_output);
        _output.Write(DecPrivateMode.Enable(DecPrivateModeKind.BracketedPaste));
        // TASK151 — WT 启用 kitty 键盘协议（flags=1 消歧义）：物理 ctrl+shift+p/f 否则与 ctrl+p/f
        // 在 WT 编码层不可区分；退出 WriteExit / 崩溃 TerminalRestoreGuard 对称 pop。
        if (_renderState.KittyKeyboard)
        {
            _output.Write(KittyKeyboardProtocol.EnableDisambiguate);
        }
        // TASK079 — 鼠标上报（Win32InputPump ReadConsoleInput 可见 MOUSE_EVENT 记录）
        // TASK077 — MouseAnyEventTracking(DEC 1003) 启用 hover 追踪（Move 事件驱动高亮）
        // 开关 JCC_NO_MOUSE_TRACKING — 设置时禁用所有鼠标追踪模式，恢复终端原生选区
        if (TuiDisplayFlags.MouseTrackingEnabled)
        {
            _output.Write(
                DecPrivateMode.Enable(DecPrivateModeKind.MouseClickTracking)
                + DecPrivateMode.Enable(DecPrivateModeKind.MouseEventTracking)
                + DecPrivateMode.Enable(DecPrivateModeKind.MouseAnyEventTracking)
                + DecPrivateMode.Enable(DecPrivateModeKind.MouseSgrEncoding));
        }
        // A5 接线 — 焦点上报（DEC 1004）：仅协调器存在时启用（有消费者才开 — 退出 WriteExit 尾对称 Disable）
        if (_hostState.TerminalStatus is not null)
        {
            _output.Write(DecPrivateMode.Enable(DecPrivateModeKind.FocusReporting));
        }

        SeedContent();
        while (_renderState.Running)
        {
            var tickStart = _collab.Clock.ElapsedMilliseconds;
            if (DrainInput())
            {
                // 事件驱动唤醒 — 本拍有键：节拍等待提前结束，下一拍立即再查输入
                //（按键回显/快速连打低延迟 — 基准事件驱动渲染的轮询近似）
                _renderState.InputWakePending = true;
            }

            DrainEngine();
            CheckAskQuestionInterrupt();
            RenderAndFlush();
            PaceTick(tickStart);
        }
    }

    /// <summary>初始内容 — footer 种子 + banner 首项 + 种子消息 + 常驻 spinner（滚动区末项）；
    /// footer 权限模式为占位值，真实引擎由首拍 session_info 事件覆盖；
    /// 动态通知/令牌记账接线（S4 产出消费）：Notifications 队列 + Tokens 记账器挂 footer，
    /// 种子 effort 提示迁移为 Enqueue 一次性入队（保留首屏语义 — 8s 默认时长到期自动清除）。</summary>


    /// <summary>排空引擎事件：全部经 ReplBridgeDriver 应用到视图 + 诊断旁路写 stderr + 引擎死亡检测（非忙时追加退出消息并结束）。</summary>
    internal void DrainEngine()
    {
        var interrupted = DrainEngineEvents();
        foreach (var diagnostic in _engine.DrainDiagnostics()) Console.Error.WriteLine(diagnostic);
        if (interrupted && _inputState.Input.Text.Length == 0 && _hostState.QueuedInputs.Count == 0) RestoreInterruptedInput();
        if (HandleEngineDeathIfNeeded()) return;
        CleanupDialogsIfIdle();
        PumpQueuedInputs();
        DrainResultQueues();
    }

    private bool DrainEngineEvents()
    {
        var interrupted = false;
        foreach (var bridgeEvent in _engine.DrainEvents())
        {
            if (BufferIfBackgroundQuery(bridgeEvent)) continue;
            if (bridgeEvent is BridgeEvent.TurnStarted) _renderState.EngineDeadBusyTicks = 0;
            if (bridgeEvent is BridgeEvent.TurnInterrupted) interrupted = true;
            if (bridgeEvent is BridgeEvent.TurnCompleted or BridgeEvent.TurnInterrupted)
            {
                _uiState.LastTurnCompletionMs = IdleClock();
                _background.ForegroundQueryId = null;
            }
            _driver.Apply(bridgeEvent);
            if (bridgeEvent is BridgeEvent.SessionInfo) TryRetireStartupLine(EngineStartingLine);
            _renderState.InputWakePending = true;
        }
        return interrupted;
    }

    private bool HandleEngineDeathIfNeeded()
    {
        if (_engine.IsAlive) return false;
        if (_driver.IsBusy && _renderState.EngineDeadBusyTicks < 1)
        {
            _renderState.EngineDeadBusyTicks++;
            return true;
        }
        _renderState.EngineDeadBusyTicks = 0;
        if (_transcript.IsActive)
        {
            _transcript.Toggle();
            _hostState.AlternateScreen?.Exit();
        }
        AddMessage(new ErrorMessageItem("引擎进程已退出，会话结束。"));
        _renderState.Running = false;
        return false;
    }

    private void CleanupDialogsIfIdle()
    {
        if (!_driver.IsBusy && _hostState.Permission.IsPending && _hostState.Permission.StartedDuringTurn)
            CompletePermission(PermissionChoice.Deny);
        if (!_driver.IsBusy && _dialogs.CommandDialog.IsPending)
            CompleteCommandDialog(accepted: false, promptInput: null);
        if (!_driver.IsBusy && _dialogs.AskQuestions.IsPending)
            CompleteAskQuestions(coordinator => coordinator.Cancel());
    }

    private void DrainResultQueues()
    {
        DrainBashResults();
        DrainExplanationResults();
        DrainExternalEditorResults();
        DrainClipboardImageResults();
        DrainExportResults();
        DrainReloadTuiResults();
        TickGlobalSearchDebounce();
    }

    /// <summary>打断恢复（M8-2）— 该回合用户消息之后无实质响应项（assistant/工具/流式/错误/子代理）
    /// 时移除该条用户消息 + 恢复文本到输入框 + 历史撤销；有实质响应（含 partial 定格）不恢复。</summary>


    /// <summary>挂起权限请求（宿主 TuiPermissionBridge.Confirm → 此处 → 用户按键 Complete）。
    /// 两参重载供 ReplBridgeDriver 方法组绑定（引擎事件路径无结构化规则内容）。</summary>
    /// <param name="toolName">工具名称。</param>
    /// <param name="description">确认提示文本。</param>


    /// <summary>挂起权限请求（TASK069-P5 — 带触发原因：规则内容非空时对话框渲染原因区与 /permissions 引导）。</summary>
    /// <param name="toolName">工具名称。</param>
    /// <param name="description">确认提示文本。</param>
    /// <param name="ruleContent">触发本次确认的规则内容（如 WebFetch 的 domain:example.com；null 不渲染原因区）。</param>


    /// <summary>
    /// 权限解释加载器（P4）— Host 注入：把「工具名 + 描述」换成解释视图，null = 不可用。
    /// Core 零依赖：这里只持有一个委托，模型调用与配置读取都在宿主侧。
    /// </summary>
    public Func<string, string, CancellationToken, Task<PermissionExplanationView?>>? PermissionExplanationLoader { get; internal set; }

    /// <summary>
    /// 装配权限解释（P4 — 由宿主在 shell 构造后调用一次）：
    /// enabled 来自 <c>permissionExplainerEnabled</c>，loader 为 null 表示宿主没有模型能力。
    /// </summary>
    /// <param name="enabled">是否启用（关闭时 ctrl+e 整体 no-op，提示行也不提它）。</param>
    /// <param name="loader">解释加载器（可为 null）。</param>


    /// <summary>
    /// ctrl+e 解释开关（P4 — 对齐基准 confirm:toggleExplanation）：首次展开才发请求（懒加载），
    /// 收起不丢缓存，失败后重按不再重试（一次对话框一次请求）。关闭开关时本方法整体 no-op。
    /// </summary>


    /// <summary>取消在途解释请求（对话框结束/收起/重开 — 不让请求跑完整超时）。</summary>


    /// <summary>解释结果落定（主循环线程消费并发队列 — 与渲染同线程，直接写协调器状态）。</summary>


    /// <summary>完成权限请求并移除对话框项。</summary>


    /// <summary>
    /// 命令确认同步桥（TASK065 F2 — 宿主 Bind 接线点：TuiCommandCallbacks.Confirm → 此处）：
    /// 挂起确认对话框 + 同步阻塞等用户按键（回合在后台线程 — 对齐 TuiPermissionBridge.Confirm 先例，
    /// 主循环模态按键解除）。仅 Begin 的轻量形态供测试注入（不阻塞）。
    /// </summary>


    /// <summary>
    /// 命令输入同步桥（同上 — prompt 形态；Esc 取消返回 null 对齐命令侧可空语义；
    /// kind 透传 — Password 密文形态回显 PasswordMask 遮蔽）。
    /// </summary>


    /// <summary>
    /// 命令密文输入同步桥（TASK065 F2b — readPassword 形态：Enter 提交原文/Esc 取消 null，
    /// 回显 PasswordMask 等宽遮蔽、明文仅存协调器数据层；签名同步对齐
    /// TuiCommandCallbacks.ReadPassword 的 Func&lt;string,string?&gt;，阻塞桥先例同 ConfirmCommand）。
    /// </summary>


    /// <summary>挂起命令确认对话框（插入滚动区，模态路由生效）。</summary>


    /// <summary>挂起命令输入对话框（插入滚动区，模态路由生效；kind — Text 明文回显 /
    /// Password 密文遮蔽回显，默认 Text 兼容既有 prompt 调用）。</summary>


    /// <summary>完成命令对话框并移除对话框项。</summary>


    /// <summary>
    /// 挂起模型选择器（M7-6 — 宿主装饰器拦截 /model 后调此打开，全链自研不依赖 slash 命令系统）：
    /// 清单由宿主从引擎 IModelCatalog 投影（后端获取）；完成回调参数 = 选中模型 id（Esc 取消为 null）。
    /// title/subtitle 可选参数化（默认模型文案）— vendor 选择器复用同条模态链。
    /// TASK066 D5 — effortConfig（null = 不启用 effort 区，vendor 形态）：会话档位种子（引擎 Auto → null）
    /// + 焦点项能力投影（SupportsEffort/SupportsMaxEffort/DefaultEffort）；onEffortApplied = 确认时
    /// 切换档位回调（未切换/不支持为 null，Esc 不触发）。
    /// </summary>


    /// <summary>完成模型选择并移除对话框项（id = null 表示 Esc 取消）。
    /// TASK066 D5 — Enter 确认（id 非 null）时传出 effort：onEffortApplied(切换档位或 null) +
    /// 档位 footer 通知（"◉ 最高 · /effort" 形态，对齐种子/effort 命令通道唯一数据源）；
    /// Esc 取消不触发 effort 回调（基准 onCancel 语义）。</summary>


    /// <summary>追加信息反馈消息到滚动区（宿主确认切换后的反馈面 — M7-6 起）。</summary>


    /// <summary>移除滚动区内首个指定类型对话框项（权限/模型对话框共用收尾）。</summary>
    internal void RemoveDialogItem<TDialog>()
        where TDialog : class, IScrollItem
    {
        _collab.View.Messages.RemoveFirstOfType<TDialog>();
    }

    /// <summary>新消息插入到常驻 spinner 之前（spinner 恒为滚动区最后一项）。</summary>


    /// <summary>光标处插入文本（S12 — QuickOpen/GlobalSearch 接受项引用插入）：
    /// 中部插入光标落插入段末尾（ReplaceAt 语义）；程序化填充标记防触发建议刷新
    ///（插入段尾随空格 — @token 扫描遇空白即无补全语义）。</summary>


    /// <summary>主屏滚轮滚动（TASK109 P19 — inline 不再 no-op）。
    /// 视口模式：直接滚消息区。inline 模式：历史本来就以「帧 = 内容全高」的方式存在，
    /// 首帧高 > 视口时相对光标不可达，因此**上滚先进入浏览态**（<see cref="EnterInlineBrowse"/>：
    /// 帧高切到视口，消息区获得真实滚动窗口），滚回底部自动退出恢复全量帧。
    /// 非浏览态的下滚是 no-op —— 全量帧的底部就是实时视图（没有更下方的内容）。</summary>


    /// <summary>进入 inline 浏览态（TASK109 P19）：帧高由「内容全高」切到「视口高 − 1」，
    /// 消息区按 ScrollBox 滚动窗口渲染（输入框仍贴底可见可编辑）。
    /// 不置 <see cref="_renderState.ForceFullReset"/> —— 让 <see cref="InlineComposer"/> 走收缩路径
    /// （清视口重画、保留终端 scrollback），整帧全量重置会把用户的历史一起抹掉。</summary>


    /// <summary>退出 inline 浏览态：恢复全量帧。TASK428 — 下一帧走软重锚定（清视口 + 归位整帧重绘，
    /// 不发 ED3）而非 ForceFullReset：帧高从视口涨回内容高时，增量追加会把浏览窗口内容再次写进
    /// scrollback 造成历史重复，故整帧重绘覆盖可见区；终端既有历史保留不清。</summary>


    /// <summary>
    /// vim 键路由编排（TASK066 板块 E 连线 E3 — 基准 useVimInput.ts:175-295 handleVimInput 决策序）：
    /// Esc 走 <see cref="HandleVimEscape"/> 分流、其余键走 <see cref="HandleVimPlainKey"/>；
    /// 模式切换（INSERT ↔ NORMAL — Esc 切换/i/a/A/I/o/O/c 等进 INSERT 命令/dot-repeat 重放）
    /// 统一触发 footer 投影刷新。调用方保证 <see cref="_inputState.VimEngine"/> 非 null（HandleKeyPress 插位判定）。
    /// </summary>
    /// <param name="key">按键事件。</param>
    /// <returns>true = vim 已消化（分派链终止）；false = 透传落原编辑链。</returns>


    /// <summary>
    /// vim Esc 分流（基准 useVimInput.ts:189-201 + useCancelRequest.ts:139-154 双层证据）：
    /// INSERT 态 — vim 消费切 NORMAL（useVimInput.ts:192-195 switchToNormalMode：dot-repeat 落账 +
    /// 光标左移一格；打断链不激活 — useCancelRequest.ts:146 isContextActive 以
    /// !(isVimModeEnabled() &amp;&amp; vimMode === 'INSERT') 排除，忙时 Esc 亦是切模式不打断）；
    /// NORMAL 态 — 引擎取消 pending 命令（useVimInput.ts:198-201 回 idle）；忙时另落
    /// <see cref="HandleEscape"/> 打断链（useCancelRequest.ts:150-154 isEscapeActive — NORMAL 态
    /// 忙时 chat:cancel 激活，排队弹回/单击打断语义保留）；闲时不落清输入链（基准 Esc 清输入
    /// 双击链在 useTextInput.ts:320-331 base handler — vim 层 Esc 永不透传 → 死路，
    /// vim 用户闲时 Esc 只取消 pending 不清输入）。
    /// </summary>
    /// <param name="key">Esc 按键事件。</param>
    /// <returns>恒 true — Esc 任意模式被 vim 消费，不落原 Esc 链。</returns>


    /// <summary>
    /// vim 普通键路由（基准 useVimInput.ts:184-243 透传边界 + 245-295 NORMAL 命令状态机）：
    /// 引擎产出唯一效果 PassThrough（Ctrl 快捷 184-187 / Enter 任意模式透传 203-207 — NORMAL 态
    /// Enter 允许直接提交 / INSERT 编辑键 209-229 / NORMAL idle 方向键历史导航 235-243）→
    /// false 落原编辑链（镜像经 HandleRawKeyPress 尾部统一 Sync 回写）；其余（NORMAL 命令
    /// 编辑/移动/进 INSERT/undo 委托、无效键吞掉）→ <see cref="DispatchVimEffects"/> 消化返回
    /// true（HandleKey 效果序列不含 Pass 与其他种类混合形态 — 单键全透传路径提前返回）。
    /// </summary>
    /// <param name="key">按键事件。</param>
    /// <returns>true = vim 已消化；false = 透传落原编辑链。</returns>


    /// <summary>
    /// vim 效果落地（TASK066 E3 — <see cref="VimEffect"/> 接线，基准副作用出口宿主侧消费）：
    /// ApplyText → <see cref="InputBuffer.ReplaceAt"/> 全量写回（镜像→真实缓冲 — 基准 setText
    /// operators.ts:26-37 OperatorContext；压 undo 快照 = vim 编辑可经 u/ctrl+_ 撤销）；
    /// MoveCursor → <see cref="InputBuffer.SetCursor"/> 光标同步（基准 setOffset）；
    /// EnterInsert → 光标定位（基准 switchToInsertMode useVimInput.ts:49-59；footer 投影由
    /// <see cref="TryHandleVimKey"/> 模式切换统一刷新）；UndoRequested → 现有 undo 链
    ///（基准 onUndo 委托 props.onUndo，transitions.ts:165-167）。PassThrough 不达
    ///（<see cref="HandleVimPlainKey"/> 已分流单键透传路径）；每效果后 <see cref="SyncVimMirror"/>
    /// 幂等回写（引擎镜像已真身 — 防御宿主侧编辑偏离）。
    /// </summary>


    /// <summary>vim 镜像同步（TASK066 E3 — 宿主真身 → 引擎镜像通道 <see cref="VimEngine.Sync"/>：
    /// 基准 useVimInput 每次按键实时读宿主 props.value/textInput.offset（useVimInput.ts:72/82/182），
    /// C# 引擎持镜像经本通道等价回写；顺带刷新视觉行折行宽（gj/gk 用 — 基准 props.columns，
    /// 对齐 InputBuffer.VisualContext 的 cols-PromptWidth 口径）。vim 关闭 no-op。</summary>


    /// <summary>vim footer 投影刷新（TASK066 E3 — 基准 PromptInputFooterLeftSide.tsx:170/191：
    /// INSERT 显示 dim "-- INSERT --"、NORMAL 不显示（VimMode null）；模式切换时由
    /// <see cref="TryHandleVimKey"/> 统一触发。vim 关闭 no-op。</summary>


    /// <summary>statusline 每帧投影（statusline 键激活 — 模板变量实时渲染：
    /// {model} 模型源/{tokens} 用量/{mode} 权限模式/{time} 当前时间/{cost} 无源空）。
    /// 模板 null no-op（未启用零行为变化）；与 SyncSuggestionState 同款每帧同步模式。</summary>


    /// <summary>Esc 处置（对齐基准重载链 — 用户决策"全部对齐基准"2026-10-23）：
    /// 忙时：有排队输入 → 弹回全部到输入框（基准 popAllCommandsFromQueue — 优先于打断判定）；
    /// 无排队 → 单击立即打断（基准 useCancelRequest.ts:97-102 abortSignal 未 aborted 单击 onCancel — 双击确认层移除）。
    /// 闲时：有文本 → 双击（800ms 窗口）清空 + 草稿入史可翻回（基准 useTextInput.ts:126-153
    /// 双击清空 + addToHistory — 防误触丢文本；首击仅提示通知）；空输入 → 无操作。Esc 永不退出。</summary>


    /// <summary>Ctrl+C 复制（TASK059 — 原退出行为移除）：滚动区最后一条 assistant 消息文本 →
    /// 剪贴板委托（宿主注入；null = 降级无操作）+ PostInfo 反馈；无 assistant 消息时无操作。</summary>


    /// <summary>Ctrl+O 切换最近一条消息的思考块展开/收起（TASK062 结构化消息 — 基准单条聚焦语义）：
    /// 找最后一条带 CoT 的消息 Toggle（Assistant/Markdown 两类取滚动区更靠后者）；
    /// 无 CoT 无操作（静默 — 非思考模型路径）；高度变化由下次 MeasureHeight 反映（渲染循环自动重排）。</summary>


    /// <summary>滚动区项索引（引用相等查找；null = -1）。</summary>


    /// <summary>Shift+Tab 循环权限模式（jcc 引擎模式集合）— 发引擎应用请求，footer 以 permission_mode_changed 回执为准。</summary>


    /// <summary>空闲返回触发判定（TASK066 板块 D D7 — 基准 REPL.tsx:3324-3342 willow dialog 分支语义）：
    /// 非 never + 有完成回合（首回合前不触发 — lastQueryCompletionTime &gt; 0 门槛）+ 非斜杠命令 +
    /// 累计输入 token 达门槛（小对话不弹）+ 空闲时长超阈值（五条件与基准逐项对齐）。</summary>
    /// <param name="text">待提交文本（显示形态）。</param>
    /// <returns>true = 本次提交应拦下挂空闲返回对话框。</returns>


    /// <summary>挂载空闲返回对话框并拦截本次提交（TASK066 板块 D D7 — 基准 REPL.tsx:3331-3339：
    /// setIdleReturnPending({input, idleMinutes}) + setInputValue('') + return）：
    /// 暂存待发文本（显示/提交双形态 — 对齐 _hostState.QueuedInputs 元组语义）+ 快照 idleMinutes 与累计
    /// 输入 token 构造组件 + 挂载滚动区（对齐 BeginQuickOpen 挂载形态 — 清建议态 + AddMessage）。</summary>
    /// <param name="text">待提交文本（显示形态）。</param>
    /// <param name="expanded">待提交文本（提交形态 — 粘贴引用展开全文）。</param>


    /// <summary>空闲返回对话框模态按键（TASK066 板块 D D8 — 基准 REPL.tsx:4813-4859 onDone 分发）：
    /// IdleReturnDialog.TryHandleKey 消费键位（↑↓ 导航/enter 确认/esc 取消）；
    /// IsClosed 终态收尾 — Dismiss = 恢复输入框文本不提交（setInputValue 语义）/ Never = 置会话级
    /// 持久标志后重发 / Clear = 新会话重发（G3 接线：engine.StartNewConversation 清引擎上下文 +
    /// 清滚动区 + token 记账归零）/ Continue = 原样重发；重发走 SubmitCore(skipIdleCheck: true) 防拦截循环
    ///（基准 skipIdleCheckRef 消费式标志的参数化等价）。</summary>
    /// <param name="key">按键事件。</param>


    /// <summary>提交输入（TASK060 一问一答节奏 + TASK062 后续排队面板 + S7 提交全文）：空文本忽略；
    /// 未登录本地反馈（基准 ⎿ Not logged in — 不调引擎不傻等）；忙时改排队（基准 queued 语义）—
    /// **不上滚动区**（输入栏上方 queued 面板渲染 — TASK062 用户验收反馈：滚动区排队提示破坏消息流），
    /// 入历史环，回合结束自动按序发送（DrainEngine 队列泵 — 发送时才上屏用户消息）；闲时正常直发。
    /// S7 提交全文：显示层用折叠形态（[Pasted text #N]），发引擎取 ExpandedText（粘贴引用展开回原文）—
    /// 上屏/历史/打断恢复保留显示形态（折叠可见语义）。
    /// TASK064 P3 — ctrl+s 暂存恢复：提交动作发生后（输入框已清空，含排队/本地拦截/登录拒绝全部路径）
    /// 暂存单槽文本自动回填输入框（外壳捕获 + 主流程统一收尾 — 见 SubmitCore/RestoreStashedInput）。</summary>


    /// <summary>提交主流程（Submit 外壳剥离暂存收尾后的全部路径 — 空闲返回拦截/bash 直通/主题拦截/
    /// 使用记账/登录门/忙时排队/闲时直发；各 return 路径均为"提交动作已发生"，外壳统一恢复暂存）。
    /// TASK066 板块 D D7 — skipIdleCheck：空闲返回对话框确认后的重发专用（跳过 idle 判定防循环
    /// — 基准 skipIdleCheckRef 消费式标志的显式参数化等价；正常 Submit 入口恒 false）。
    /// E4 接线 — frozenAttachments：已冻结附件快照（排队泵/重发路径传入 — 附件登记簿首冻后已清，
    /// 重发不重复冻结）；null = 首个提交入口，从登记簿拍快照并清空（提交时附件冻结 — 后续编辑
    /// 新附件归下回合，对齐基准 handlePromptSubmit.ts:174-185 + 347 setPastedContents({})）。
    /// 提交文本 [Image #N] 占位原样保留不展开（基准 expandPastedTextRefs 只展开 text 引用 —
    /// history.ts:79-93 Image refs are left alone, they become content blocks）。</summary>


    /// <summary>引擎提交分派（E4+G3 图片附件提交通道）— 非空附件快照走图片重载（Core 附件投影
    /// bridge DTO + 提交文本剥离 [Image #N] 占位）；空快照走原单参 Submit（零破坏）。
    /// 排队泵（PumpQueuedInputs）与首提交共用本分派 — 快照携带路径行为一致。</summary>
    /// <param name="expanded">提交文本（粘贴引用展开形态 — 剥离占位前的全文）。</param>
    /// <param name="attachments">提交冻结附件快照（空 = 无附件）。</param>


    /// <summary>登记一条后台查询（幂等 — 已登记则不重复建桶）。</summary>
    /// <param name="queryId">查询身份。</param>


    /// <summary>后台查询事件入缓冲（ADR 0165 阶段 1）— 非前台且已知为后台的查询：事件按序留存，
    /// 终态记完成并提示；返回 true 表示本事件已消费（调用方跳过渲染）。
    /// 未知 queryId（启动握手/旧引擎未带身份）一律按前台处理，不吞事件。</summary>
    /// <param name="bridgeEvent">引擎事件。</param>
    /// <returns>是否已作为后台事件缓冲。</returns>


    /// <summary>Ctrl+B（task:background）— 前台忙则转入后台（不打断、不重跑、不重复计费），
    /// 否则切回最近的后台查询。两次语义互斥，同一个键完成「出去 / 回来」。</summary>


    /// <summary>前台查询转后台：定格已渲染的前台内容（保留在原位置），UI 回到空闲可继续输入，
    /// 之后该查询的事件全部进缓冲。前台空闲/无身份时返回 false（交给切回路径）。</summary>
    /// <returns>是否发生转后台。</returns>
    internal bool TryBackgroundForegroundQuery()
    {
        if (_background.ForegroundQueryId is not { } queryId || !_driver.IsBusy)
        {
            return false;
        }

        TrackBackgroundQuery(queryId);

        _driver.EndTurn();
        _background.ForegroundQueryId = null;
        AddMessage(new SystemNoticeItem($"查询已转入后台（{queryId}）— 继续运行不打断；再次 ctrl+b 切回。"));
        return true;
    }

    /// <summary>切回最近的后台查询：补投其缓冲事件（按到达顺序），并恢复为前台订阅。</summary>
    internal void FocusMostRecentBackgroundQuery()
    {
        if (_backgroundQueries.Count == 0)
        {
            AddMessage(new SystemNoticeItem("当前没有后台查询。ctrl+b 在前台查询运行时转入后台。"));
            return;
        }

        var background = _backgroundQueries[^1];
        _backgroundQueries.RemoveAt(_backgroundQueries.Count - 1);
        // TASK135 C1 — 已终态的查询没有「前台订阅」可言：若仍把身份挂在它身上，
        // 用户下一次提交会被判成「前台有主」而静默转后台，等于吞掉输入。
        _background.ForegroundQueryId = background.Completed ? null : background.QueryId;
        var state = background.Completed ? "已完成" : "运行中";
        // TASK135 B4 — 与 BuildTranscriptSnapshot 同一归属格式：否则多查询交替切回时，
        // 实时滚动区只是线性拼接，读者分不清哪段属于哪条查询。
        AddMessage(new SystemNoticeItem(
            $"── 切回后台查询 {background.QueryId}（{state}，{background.Pending.Count} 条事件）──"));

        // 补投：驱动按事件流重建视图；未到终态时先 BeginTurn，终态事件自身会收尾
        if (!background.Completed)
        {
            _driver.BeginTurn();
        }

        foreach (var bridgeEvent in background.Pending)
        {
            _driver.Apply(bridgeEvent);
        }

        background.Pending.Clear();

        if (background.Completed)
        {
            AddMessage(new SystemNoticeItem($"── 后台查询 {background.QueryId} 已结束 ──"));
        }

        _uiState.LastTurnCompletionMs = background.Completed ? IdleClock() : _uiState.LastTurnCompletionMs;
    }


    /// <summary>剥离提交文本中的图片占位（E4+G3 — 基准 Image refs become content blocks：
    /// [Image #N] 是 TUI 显示形态，引擎提交文本不携带，图片数据走附件通道）；按冻结快照附件
    /// 占位精确匹配替换删除（不搞通用正则 — 占位与登记附件 Id 一一对应）。剥离后空文本保持
    /// 空串 — 引擎侧附件投影段兜底非空（EngineTurnClient.ProjectImageAttachments）。</summary>
    /// <param name="expanded">提交文本（粘贴引用展开形态）。</param>
    /// <param name="attachments">冻结附件快照（占位源 — 按占位引用过滤后的存活附件）。</param>
    /// <returns>剥离后文本。</returns>
    internal static string StripImagePlaceholders(string expanded, IReadOnlyList<ImageAttachment> attachments)
    {
        var text = expanded;
        foreach (var attachment in attachments)
        {
            text = text.Replace(attachment.Placeholder, string.Empty);
        }

        return text;
    }

    /// <summary>
    /// 附件提交冻结（E4 接线 — 基准 handlePromptSubmit.ts:174-185 + 347）：占位仍被提交文本
    /// 引用的附件快照（孤儿过滤 — 占位被删的不发，对齐 referencedIds 过滤）+ 登记簿清空重置
    ///（setPastedContents({}) — 后续编辑新附件归下回合编号从头分配）。
    /// 幂等空转：登记簿已清（重发/排队泵路径）时快照为空列表。
    /// </summary>
    /// <param name="text">提交文本（含 [Image #N] 占位形态）。</param>
    /// <returns>冻结快照（按 Id 升序；无附件 = 空列表）。</returns>
    internal IReadOnlyList<ImageAttachment> TakeSubmittedAttachments(string text)
    {
        _inputState.Attachments.PruneOrphans(text);
        var snapshot = _inputState.Attachments.Items;
        _inputState.Attachments.Clear();
        return snapshot;
    }

    /// <summary>附件占位项上屏（E4 接线 — 用户消息后逐个挂 ImageAttachmentItem，渲染形态对齐
    /// 基准 UserImageMessage.tsx:20-58 独立项 [Image #N] 标签 + ⎿ 前缀包裹；空快照无操作）。</summary>
    /// <param name="attachments">提交冻结快照。</param>
    internal void AddAttachmentItems(IReadOnlyList<ImageAttachment> attachments)
    {
        foreach (var attachment in attachments)
        {
            AddMessage(new ImageAttachmentItem(attachment.Id, attachment.Filename));
        }
    }

    /// <summary>/theme 拦截命令前缀（S9 接线 — GeneratedSlashCommandCatalog 是源码生成静态表，
    /// 动态注册不可行，ReplShell 层拦截本地切换渲染色板 + 通知反馈）。</summary>
    internal const string ThemeCommandPrefix = "/theme";

    /// <summary>/export 拦截命令前缀（S12 四域接线 — 同 /theme 拦截形态：
    /// ReplShell 层本地拦截挂载导出对话框，命令清单静态表不感知）。</summary>
    internal const string ExportCommandPrefix = "/export";

    /// <summary>TASK106 — 判定纯客户端退出命令（/exit /quit），供 SubmitCore 在登录门之前本地拦截。
    /// 精确名 + 后续空白边界：/exit、/exit&nbsp;arg 命中；/exitfoo 不命中（不当退出）。
    /// 不用 _inputState.Suggester.IsKnownCommand：退出是本地机制，不依赖引擎命令目录的可达性（未登录时尤其如此）。</summary>
    internal static bool IsLocalExitCommand(string text, out string reason)
    {
        if (MatchesSlashCommand(text, "/exit")) { reason = "exit"; return true; }
        if (MatchesSlashCommand(text, "/quit")) { reason = "quit"; return true; }
        reason = string.Empty;
        return false;
    }

    /// <summary>TASK106 — 未登录时放行 /login 透传（宿主 LoginCommand + TUI 密码对话框闭环）。
    /// 与退出命令共用"精确名 + 空白边界"口径（/login、/login openai --oauth 命中；/loginfoo 不命中）。</summary>
    internal static bool IsLoginCommand(string text) => MatchesSlashCommand(text, "/login");

    /// <summary>斜杠命令精确名匹配：整串相等，或前缀后紧跟空白（带参形式）；防 /exitfoo 等误命中。</summary>
    private static bool MatchesSlashCommand(string value, string prefix)
        => value == prefix
           || (value.Length > prefix.Length
               && value.StartsWith(prefix, StringComparison.Ordinal)
               && char.IsWhiteSpace(value[prefix.Length]));

    /// <summary>导出命令处理（S12）— "/export"：消息快照（SubmitCore 拦截分支已拍平 —
    /// 先于命令上屏，命令自身不进导出文本；string 不可变 = 防御拷贝，挂载后滚动区变化
    /// 不影响导出内容）+ 挂载 ExportDialog 模态（enter/数字确认导出目标）；
    /// "/export &lt;参数&gt;"：参数诱导提示（无参唯一合法形态 — 错误提示带正确写法）；
    /// 空会话（导出全文为空）提示无可导出内容不挂载。</summary>
    internal void HandleExportCommand(string text, string exportText)
    {
        var argument = text.Length > ExportCommandPrefix.Length
            ? text[(ExportCommandPrefix.Length + 1)..].Trim()
            : string.Empty;
        if (argument.Length > 0)
        {
            // TASK214 — 宿主本地命令反馈与引擎命令输出同形（正文 ● 行），不再用工具结果的 ⎿ 前缀：
            // 同一条 /theme 在两条路径下长相不同，用户会以为是两种东西
            AddMessage(new AssistantMessageItem($"未知参数「{argument}」— /export 不接受参数（直接运行 /export 打开导出目标对话框：剪贴板/文件）"));
            return;
        }

        if (exportText.Length == 0)
        {
            AddMessage(new AssistantMessageItem("无可导出的对话内容 — 先进行对话后再运行 /export"));
            return;
        }

        _uiState.PendingExportText = exportText;
        _dialogs.ExportDialog = new ExportDialog();
        AddMessage(_dialogs.ExportDialog);
    }

    /// <summary>/find 拦截命令前缀（TASK416 — 对齐 Kimi Code 2.9 会话内查找：本地进入详细转录并打开搜索栏）。</summary>
    internal const string FindCommandPrefix = "/find";

    /// <summary>/reload-tui 拦截命令前缀（TASK416 — 对齐 Kimi Code 2.12：重读键位/主题与 @ 文件索引）。</summary>
    internal const string ReloadTuiCommandPrefix = "/reload-tui";

    /// <summary>/find 命令处理（TASK416）：进入详细转录模态（未激活时切换进入）并打开搜索栏；
    /// 带关键词时预填搜索栏并直接跳到首个匹配（栏保持打开可继续编辑 / 回车提交后 n/N 浏览）。</summary>
    internal void HandleFindCommand(string text)
    {
        var query = text.Length > FindCommandPrefix.Length
            ? text[(FindCommandPrefix.Length + 1)..].Trim()
            : string.Empty;
        _interactionCtrl.OpenTranscriptFind(query);
    }

    /// <summary>/reload-tui 命令处理（TASK416 — 对齐 Kimi Code 2.12）：① 重新加载用户键位配置
    /// （KeybindingLoader，路径可注 — 默认 ~/.jcc/keybindings.json）；② 清空 @ 文件补全索引（下次 @ 重建）；
    /// ③ 委托宿主重读主题（异步结果入队，DrainReloadTuiResults 主循环消费并汇报）。</summary>
    internal void HandleReloadTuiCommand()
    {
        var load = _callbacks.KeybindingConfigPath is { } path
            ? KeybindingLoader.LoadFromFile(path)
            : KeybindingLoader.Load();
        _keybindings = load.Profile;
        _inputState.AtFileSuggester?.Invalidate();
        _uiState.ReloadTuiKeyErrors = load.Errors.Count;
        _uiState.ReloadTuiFirstKeyError = load.Errors.Count > 0 ? load.Errors[0].ToString() : null;
        if (_background.ReloadTuiAsync is { } reload)
        {
            _ = RelayReloadTuiAsync(reload);
            return;
        }

        CompleteReloadTui(themeName: null);
    }

    /// <summary>/reload-tui 异步主题重读等待体 — 线程池完成不触 UI 状态（结果入并发队列，主循环 DrainReloadTuiResults 消费）。</summary>
    private async Task RelayReloadTuiAsync(Func<Task<string?>> reload)
    {
        string? themeName = null;
        try
        {
            themeName = await reload().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // 主题重读通道容错 — 失败降级 null（键位结果照常汇报，不打扰输入框）
        }

        _background.ReloadTuiResults.Enqueue(themeName);
    }

    /// <summary>/reload-tui 结果消费（DrainEngine 每拍 — 主循环线程）。</summary>
    private void DrainReloadTuiResults()
    {
        while (_background.ReloadTuiResults.TryDequeue(out var themeName))
        {
            CompleteReloadTui(themeName);
        }
    }

    /// <summary>/reload-tui 收尾：非 null 主题按终端深浅色重新解析 auto 语义并应用，随后同形 ● 行汇报重载结果。</summary>
    private void CompleteReloadTui(string? themeName)
    {
        if (themeName is not null)
        {
            _collab.Theme = ThemeSelection.Resolve(themeName, DateTime.Now.Hour, _callbacks.IsLightTerminalBackground?.Invoke());
        }

        var keyPart = _uiState.ReloadTuiKeyErrors == 0
            ? "键位已重新加载"
            : $"键位已重新加载（{_uiState.ReloadTuiKeyErrors} 个错误: {_uiState.ReloadTuiFirstKeyError}）";
        var themePart = themeName is null ? "主题未变更" : $"主题: {themeName}";
        AddMessage(new AssistantMessageItem($"已重载 TUI：{keyPart}；{themePart}；@ 文件索引已清空"));
    }

    /// <summary>主题命令处理（S9 接线）— "/theme"：当前清单提示；"/theme &lt;名称&gt;"：合法名切换
    /// （ThemeSelection.Resolve，下一帧渲染色板生效）+ 通知反馈"已切换主题"；未知名错误提示含合法值清单
    ///（错误提示带诱导：为什么拒绝/合法写法，符合错误提示规范）。
    /// TASK416 — auto 走终端背景优先解析（宿主 OSC 11 探测结果经回调注入，null 回退按小时）。</summary>
    internal void HandleThemeCommand(string text)
    {
        var names = string.Join(" ", ThemeSelection.Names);
        var argument = text.Length > ThemeCommandPrefix.Length
            ? text[(ThemeCommandPrefix.Length + 1)..].Trim()
            : string.Empty;
        if (argument.Length == 0)
        {
            AddMessage(new AssistantMessageItem($"/theme 可用主题: {names}（用法 /theme <名称>）"));
            return;
        }

        if (!ThemeSelection.Names.Contains(argument))
        {
            AddMessage(new AssistantMessageItem($"未知主题「{argument}」— 合法值: {names}（大小写敏感，如 /theme dark）"));
            return;
        }

        _collab.Theme = ThemeSelection.Resolve(argument, DateTime.Now.Hour, _callbacks.IsLightTerminalBackground?.Invoke());
        _hostState.Notifications.Enqueue($"已切换主题: {argument}");
        // S11 遗留#1 — 持久化委托 fire-and-forget（切换即时生效不被 IO 阻断；委托内部容错静默）
        _ = PersistThemeAsync(argument);
    }

    /// <summary>主题持久化（宿主委托写回 settings.json）— null/异常静默降级（会话级生效兜底，
    /// 持久化失败不打扰用户 — 通知反馈已发，写盘失败下次启动回退原主题）。</summary>
    private async Task PersistThemeAsync(string themeName)
    {
        try
        {
            if (_background.SaveThemeAsync is { } save)
            {
                await save(themeName).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // 持久化通道容错 — 配置服务写盘失败静默（降级会话级）
        }
    }

    /// <summary>bash 直通执行（S10 接线 — fire-and-forget 异步执行：完成结果入并发队列，
    /// DrainEngine 消费上屏；30s 超时守卫 CancellationTokenSource，超时杀进程树返回部分输出 + 中断标记）。</summary>
    internal void RunBashDirect(string command) =>
        _ = ExecuteBashDirectAsync(command);

    /// <summary>bash 直通异步执行体 — 结果投递并发队列（线程池线程完成，不触 UI 状态）。</summary>
    private async Task ExecuteBashDirectAsync(string command)
    {
        try
        {
            using var timeout = new CancellationTokenSource(BashDirectTimeout);
            var result = await _bash.ExecuteAsync(command, timeout.Token).ConfigureAwait(false);
            _background.BashResults.Enqueue(result);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            // 执行器契约不抛（启动失败降级 StdErr 消息）；此处防御兜底 — 异常结果同样入队上屏
            _background.BashResults.Enqueue(new BashDirectResult(string.Empty, $"命令执行异常: {ex.Message}", -1, false));
        }
    }

    /// <summary>bash 直通结果消费（DrainEngine 每拍 — 主循环线程上屏，对齐基准 processBashCommand 形态）：
    /// 退出码 0 → assistant 样式（stdout+stderr 拼接）；非 0 → error 样式（基准 ShellError error 分支）；
    /// 中断 → 超时提示（基准 createUserInterruptionMessage 语义）。</summary>
    private void DrainBashResults()
    {
        while (_background.BashResults.TryDequeue(out var result))
        {
            if (result.Interrupted)
            {
                AddMessage(new ErrorMessageItem($"命令超时（{BashDirectTimeout.TotalSeconds:0}s）已中断"));
                continue;
            }

            var output = JoinBashOutput(result.StdOut, result.StdErr);
            if (result.ExitCode == 0)
            {
                AddMessage(new AssistantMessageItem(output.Length > 0 ? output : "（无输出）"));
            }
            else
            {
                AddMessage(new ErrorMessageItem(output.Length > 0
                    ? $"{output}（退出码 {result.ExitCode}）"
                    : $"命令失败（退出码 {result.ExitCode}）"));
            }
        }
    }

    /// <summary>拼接 stdout/stderr（基准 bash-stdout + bash-stderr 两段拼接 — 尾部空白裁剪，空段跳过）。</summary>
    private static string JoinBashOutput(string stdout, string stderr)
    {
        var parts = new[] { stdout.TrimEnd(), stderr.TrimEnd() }.Where(static part => part.Length > 0);
        return string.Join("\n", parts);
    }

    /// <summary>排队输入发送泵（DrainEngine 回合结束时调用）— 非忙态且有排队时取队首：
    /// 上屏用户消息（发送时才进滚动区 — 排队期间只在输入栏上方面板）+ 直发引擎（提交形态）；
    /// 逐回合发一条维持一问一答节奏。</summary>
    private void PumpQueuedInputs()    {
        if (IsBusy || _hostState.QueuedInputs.Count == 0)
        {
            return;
        }

        var (display, expanded, attachments) = _hostState.QueuedInputs[0];
        _hostState.QueuedInputs.RemoveAt(0);
        AddMessage(new UserMessageItem(display));
        // E4 接线 — 附件快照随发送上屏（排队期间登记簿已清，快照是附件唯一载体 — 基准
        // enqueue 携带 pastedContents 执行时带图上屏语义）
        AddAttachmentItems(attachments);
        _collab.View.QueuedInputs = _hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
        // E4+G3 — 附件快照随发送走图片重载（占位剥离同首提交路径 — SubmitToEngine 统一分派）
        SubmitToEngine(expanded, attachments);
    }


    /// <summary>排空控制台输入缓冲的在途键（退出防泄漏 — 粘贴尾包/鼠标序列等残留键
    /// 不泄漏到 shell；RawStdin 通道的阻塞读由 IsBackground 线程随进程退出回收）。
    /// 无控制台/输入重定向（测试环境/管道）静默跳过 — 无在途键可排空。</summary>
    internal static void DrainPendingConsoleInput()
    {
        try
        {
            while (Console.KeyAvailable)
            {
                Console.ReadKey(intercept: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Console.KeyAvailable 在无控制台/输入重定向时抛 — 无键可排空静默跳过
        }
    }

    /// <summary>命令使用记忆持久化（S10 接线 — ~/.jcc/command-history.json 原子写；持久化失败静默
    ///（IO 权限等，下次会话降级空记忆不阻塞启动，HistorySeeder 先例语义））。</summary>
    internal async Task SaveCommandUsageAsync()
    {
        try
        {
            await _collab.CommandUsage.SaveAsync(CommandUsageMemory.DefaultFilePath).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    /// <summary>清滚动区（M8-5 — /clear 接线，引擎回合线程回调）：
    /// 移除 banner 与常驻 spinner 之间全部消息项（保留 SeedContent 不变式）+ 置清屏待决标记 —
    /// 终端层 2J+3J 清屏延到主循环 RenderAndFlush 消费（回调线程不写终端 — 与渲染循环并发写交错）。</summary>
    public void ClearMessagesExceptBannerAndSpinner()
    {
        for (var i = _collab.View.Messages.Count - 2; i > 0; i--)
        {
            _collab.View.Messages.RemoveAt(i);
        }

        _collab.View.Messages.ScrollToBottom();
        _renderState.ScreenClearPending = true;
    }

    /// <summary>请求退出主循环（M8-5 + TASK065 F1 — /exit /quit /logout 命令退出链）：
    /// 上屏命令退出提示（dim ⎿ 行，reason 为命令名）+ 置 _renderState.Running=false 终止主循环
    ///（对齐 CLI ShouldContinue=false→Stop；Run() 当前拍收尾返回后由宿主 WriteExit 收尾）。
    /// 无参重载兼容 Action 接线形态。</summary>
    public void RequestExit() => RequestExit("exit");

    /// <summary>请求退出主循环（带命令名 — 退出提示行显示 /{reason}）。</summary>
    public void RequestExit(string reason)
    {
        if (!_renderState.Running)
        {
            return;
        }

        AddMessage(new ToolResultItem($"/{reason} — 退出 jcc"));
        _renderState.Running = false;
    }
    /// <summary>终端光标落到输入文本行（视口模式 — 0 基 Rows-2 → 1 基 Rows-1），列随编辑偏移。</summary>
    private void PositionCursor()
    {
        if (_screenBuffers.Back is not { } back)
        {
            return;
        }

        var row = back.Rows - 1;
        var col = Math.Min(back.Cols, PromptInputBox.PromptWidth + _inputState.Input.CursorCol + 1);
        _output.Write(Csi.CursorPosition(row, col));
    }

    /// <summary>对齐 50ms 拍长（忙完剩余时间等待）— 事件驱动可中断：有键/引擎事件时
    /// <see cref="_renderState.InputWakePending"/> 提前唤醒（输入低延迟），无事件满拍等待（动画节拍保持）。</summary>
    private void PaceTick(long tickStart)
    {
        var elapsedMs = _collab.Clock.ElapsedMilliseconds - tickStart;
        var sleepMs = TickMs - (int)elapsedMs;
        if (sleepMs <= 0)
        {
            return;
        }

        if (_renderState.InputWakePending)
        {
            _renderState.InputWakePending = false;
            return;
        }

        Thread.Sleep(sleepMs);
    }

    /// <summary>ctrl+l 强制全量重绘（S6 任务 8）：inline — 下一帧走 FullReset（零尺寸空白前置帧
    /// 触发 InlineComposer 跨尺寸分支：2J+3J+光标归位 绝对锚定整帧重绘，对齐基准 clearTerminal.ts）；
    /// viewport — 前缓冲失效下帧全量输出。prevOverride 一并丢弃（旧帧不复用作 diff 基准）。</summary>
    internal void ForceFullRepaint()
    {
        _renderState.FrontValid = false;
        _screenBuffers.PrevOverride = null;
        _renderState.ForceFullReset = true;
    }

    /// <summary>ctrl+s 输入暂存（TASK064 P3 — 基准 defaultBindings.ts:85 chat:stash +
    /// PromptInputStashNotice.tsx:18）：收起当前输入腾出输入框（忙/闲均可用 — 暂存非忙时专属），
    /// 单槽覆盖式（重复暂存覆盖旧槽，非栈）；反馈消息上屏（PostInfo 先例 — 滚动区 dim 消息，
    /// 首版不做 footer 通知队列）；空输入无操作（不覆盖已有暂存）。
    /// 恢复条件 = 下次 Submit 提交动作完成后自动回填（见 Submit/RestoreStashedInput）。</summary>
    internal void StashInput()
    {
        var text = _inputState.Input.Text;
        if (text.Length == 0)
        {
            return;
        }

        _uiState.StashedInput = text;
        _inputState.Input.Clear();
        // TASK106 — 清空输入即补全失效（同上：残留面板会让下一次 Enter 重发已清空的命令）
        UpdateSuggestions();
        PostInfo("已暂存（提交后自动恢复）");
    }

    /// <summary>提交后暂存回填（TASK064 P3 — Submit 外壳统一收尾：提交动作发生
    ///（含忙时排队/本地拦截/登录拒绝全部路径）后暂存文本填回输入框，光标落文本尾；空槽无操作）。</summary>
    internal void RestoreStashedInput(string stashed)
    {
        if (stashed.Length > 0)
        {
            FillInput(stashed, cursorToStart: false);
            // 回填是程序化填充（跳过键尾刷新）— 补全需与回填文本对齐，否则建议停在提交前的旧命令上
            UpdateSuggestions();
        }
    }

    /// <summary>ctrl+g 打开外部编辑器编辑当前输入（TASK064 P3 — 基准 defaultBindings.ts:83-84
    /// ctrl+g/ctrl+x ctrl+e → $EDITOR）：空输入/委托未注入/编辑会话进行中均无操作；
    /// fire-and-forget 异步等待（编辑器期间主循环继续渲染不冻屏 — 输入框可继续输入，
    /// 首版简化：发起时记录原文，编辑器完成后输入框未变才回填编辑结果，已变丢弃防覆盖用户编辑）。</summary>
    internal void LaunchExternalEditor()
    {
        var text = _inputState.Input.Text;
        if (text.Length == 0 || _background.LaunchExternalEditor is null || _uiState.ExternalEditorActive)
        {
            return;
        }

        _uiState.ExternalEditorActive = true;
        _background.ExternalEditorTask = EditInExternalEditorAsync(text);
    }

    /// <summary>transcript 模态 v 键打开浏览（TASK073 — 基准 REPL.tsx:4340-4382 less-style v）：
    /// 复用 _background.LaunchExternalEditor 通道 fire-and-forget 打开 $EDITOR 浏览 transcript 全文，
    /// 结果丢弃（不回填输入框 — 浏览语义非编辑语义）；委托未注入无操作。</summary>
    private void OpenTranscriptInEditor(string text)
    {
        if (_background.LaunchExternalEditor is null)
        {
            return;
        }

        _ = Task.Run(async () => {
            try
            {
                await _background.LaunchExternalEditor(text).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        });
    }

    /// <summary>外部编辑器异步等待体 — 线程池完成不触 UI 状态（结果入并发队列，
    /// DrainExternalEditorResults 主循环消费）；委托异常/失败结果静默降级丢弃（对齐 bash 直通容错先例）。</summary>
    private async Task EditInExternalEditorAsync(string originalText)
    {
        if (_background.LaunchExternalEditor is not { } launchEditor)
        {
            _background.ExternalEditorResults.Enqueue((originalText, null));
            return;
        }

        try
        {
            var edited = await launchEditor(originalText).ConfigureAwait(false);
            _background.ExternalEditorResults.Enqueue((originalText, edited));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 编辑器通道容错 — 失败入队 null 信号（仅复位会话标记，输入框不受打扰）
            _background.ExternalEditorResults.Enqueue((originalText, null));
        }
    }

    /// <summary>外部编辑器结果消费（DrainEngine 每拍 — 主循环线程）：
    /// null = 失败/取消丢弃；输入框与发起时原文一致才回填编辑结果（已变丢弃 — 用户编辑优先，
    /// 编辑结果含空串 = 用户清空文本的合法编辑形态）。</summary>
    private void DrainExternalEditorResults()
    {
        while (_background.ExternalEditorResults.TryDequeue(out var result))
        {
            _uiState.ExternalEditorActive = false;
            if (result.Edited is { } edited && _inputState.Input.Text == result.Original)
            {
                FillInput(edited, cursorToStart: false);
            }
        }
    }

    /// <summary>alt+v/ctrl+v 剪贴板贴图触发（TASK066 板块 E 收尾 — 基准 chat:imagePaste 消费
    /// PromptInput.tsx:1619-1635 handleImagePaste → getImageFromClipboard）：委托未注入/
    /// 读取会话进行中无操作（防重入 — PowerShell 读取耗时 ~1s 期间连按不重复触发，
    /// 对齐 LaunchExternalEditor 先例）；fire-and-forget 异步等待（读取期间主循环继续
    /// 渲染不冻屏 — 结果入并发队列 DrainClipboardImageResults 主循环消费 —
    /// EditInExternalEditorAsync 同先例）。</summary>
    internal void PasteImageFromClipboard()
    {
        if (_callbacks.ReadClipboardImage is null || _uiState.ClipboardImageActive)
        {
            return;
        }

        _uiState.ClipboardImageActive = true;
        _background.ClipboardImageTask = ReadClipboardImageAsync();
    }

    /// <summary>剪贴板图片读取异步等待体 — 线程池完成不触 UI 状态（结果入并发队列，
    /// DrainClipboardImageResults 主循环消费）；委托异常入队 null 信号（失败通知降级）。</summary>
    private async Task ReadClipboardImageAsync()
    {
        if (_callbacks.ReadClipboardImage is not { } readClipboardImage)
        {
            _background.ClipboardImageResults.Enqueue(null);
            return;
        }

        try
        {
            var attachment = await readClipboardImage().ConfigureAwait(false);
            _background.ClipboardImageResults.Enqueue(attachment);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 剪贴板通道容错 — 失败入队 null 信号（通知降级不打扰输入框 — bash 直通容错先例）
            _background.ClipboardImageResults.Enqueue(null);
        }
    }

    /// <summary>剪贴板图片结果消费（DrainEngine 每拍 — 主循环线程）：null = 剪贴板无图片/
    /// 读取失败 → footer 通知（基准 PromptInput.tsx:1624-1632 addNotification
    /// "No image found in clipboard" priority immediate + timeoutMs 1000）；非 null =
    /// 附件登记 + 输入区插 [Image #N] 占位（基准 onImagePaste PromptInput.tsx:1180-1182
    /// insertTextAtCursor(formatImageRef) — 与粘贴分桶 HandlePaste 同终点
    /// AttachmentList.Add + Insert；单图 prefix 空 — 跨事件 lazy space 完整形态同粘贴
    /// 通道留宿主域后续接线）。</summary>
    private void DrainClipboardImageResults()
    {
        while (_background.ClipboardImageResults.TryDequeue(out var attachment))
        {
            _uiState.ClipboardImageActive = false;
            if (attachment is null)
            {
                _hostState.Notifications.Enqueue("剪贴板未找到图片", NotificationPriority.Immediate, TimeSpan.FromMilliseconds(TuiParams.GetLong("ReplShell.ImageNotFoundNoticeMs")));
                continue;
            }

            _inputState.Input.MarkUndoCheckpoint();
            var (_, placeholder) = _inputState.Attachments.Add(attachment);
            _inputState.Input.Insert(placeholder);
        }
    }
}
