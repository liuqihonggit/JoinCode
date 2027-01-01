namespace NativeTui.Host;

/// <summary>
/// NativeTui 宿主入口 — ADR 0143 阶段二：进程内直连 jcc 引擎（IEventConsumer 事件直喂 ReplView，零协议税）。
/// --selftest：非交互冒烟（真实引擎组装 + session_info 握手 + 权限模式真实回执，不调 LLM）；
/// 交互模式（默认）：raw mode + 引擎会话组装 + inline 渲染主循环
/// （Enter 提交 / Esc 忙时打断或闲时退出 / Shift+Tab 权限循环 / Ctrl+C 退出）。
/// </summary>
public static class Program {
    /// <summary>入口 — --selftest 非交互冒烟；--selftest-turn 真实回合计时探针（诊断用）；
    /// 无参数进入交互 REPL；未知参数报错诱导。
    /// 顶层 catch ConfigurationException — 配置错误友好呈现（两级 profile 覆盖链 + auth key 状态 + 修复指引，
    /// 修复：配置错误直接闪退刷未处理异常堆栈），退出码 2。</summary>
    public static async Task<int> Main(string[] args) {
        try {
            if (args is ["--selftest"])
                return await RunSelftestAsync().ConfigureAwait(false);
            if (args is ["--selftest-turn"])
                return await RunSelftestTurnAsync().ConfigureAwait(false);
            if (args is ["--selftest-commands"])
                return await RunSelftestCommandsAsync().ConfigureAwait(false);
            if (args is ["--raw-input"])
                return await RunInteractiveAsync(useRawStdinPump: true).ConfigureAwait(false);
            if (args is ["--selftest-input"])
                return await RunSelftestInputAsync().ConfigureAwait(false);
            if (args.Length > 0) {
                Console.Error.WriteLine($"未知参数: {string.Join(' ', args)}。用法: NativeTui.Host [--selftest | --selftest-turn | --selftest-commands | --raw-input]（无参数进入交互模式，需真实终端；--raw-input 启用 stdin 原始流输入泵灰度通道）");
                return 1;
            }

            return await RunInteractiveAsync().ConfigureAwait(false);
        } catch (ConfigurationException ex) {
            var vendor = StartupErrorPrinter.ExtractVendor(ex.Message) ?? "未知";
            Console.Error.WriteLine(StartupErrorPrinter.Format(ex, StartupErrorPrinter.ProbeLive(vendor)));
            return 2;
        }
    }

    /// <summary>斜杠命令批量探针（TASK065 — 53 条安全命令集走 TUI 真实链路逐条实测）：
    /// EngineTurnClient.Submit → DispatchSlashCommandAsync → SlashCommandRunner 真实执行，
    /// 逐命令分类 OK（有输出）/EMPTY（空回合）/ERROR（异常）/TIMEOUT，输出汇总表供人工核对。
    /// 排除副作用命令（reset-config/logout/clear/状态改写类）与调 LLM 命令（--selftest-turn 已覆盖）。
    /// 新增仅只读查询类+当前值显示类：无参查询态（/advisor /assistant /buddy /switch /sampling /statusline）、
    /// 默认 list 分支（/hooks /plugin /permissions /workflows /memory /skills）、显式查询分支（/mcp status /plan status /diag /falv）。</summary>
    public static async Task<int> RunSelftestCommandsAsync() {
        using var logLevelScope = EnvVarScope.Set("JCC_LOG_LEVEL", "Error");
        TestEnvironmentDetector.ForceNonInteractive = true;
        await using var session = await EngineSession.CreateAsync().ConfigureAwait(false);
        _ = session.Client.DrainEvents();
        var exitRequests = new List<string>();
        session.CommandCallbacks.Bind(clearScreen: null, onExitRequested: () => exitRequests.Add("exit"));

        var results = new List<(string Cmd, string Note, string Verdict, string Detail)>();
        foreach (var (cmd, note) in SelftestProbes) {
            var (verdict, detail) = await ProbeOneCommandAsync(session, cmd).ConfigureAwait(false);
            if (cmd is "/exit" or "/x") {
                (verdict, detail) = NormalizeExitProbeResult(exitRequests, verdict, detail);
                exitRequests.Clear();
            }
            results.Add((cmd, note, verdict, detail));
            Console.WriteLine($"[cmd] {verdict,-7} {cmd,-24} {note,-14} {detail}");
        }
        return ReportSelftestResults(results);
    }

    private static (string Verdict, string Detail) NormalizeExitProbeResult(
        List<string> exitRequests, string verdict, string detail) {
        // 退出类命令（/exit /x — 期望 ExitRequested 钩子触发；
        // 探针未 Bind 权限 UI 时 bridge 自动 Deny → 不退出是预期降级（确认拒绝语义），两种结果都算链路通）
        if (exitRequests.Count > 0) return ("EXIT-OK", $"ExitRequested={string.Join(",", exitRequests)}");
        return ("OK", "confirm Deny 降级（无 UI 宿主预期行为 — 确认拒绝不退出）");
    }

    private static int ReportSelftestResults(List<(string Cmd, string Note, string Verdict, string Detail)> results) {
        Console.WriteLine();
        Console.WriteLine($"[cmd] 汇总: 总数={results.Count} OK={results.Count(r => r.Verdict == "OK")} EMPTY={results.Count(r => r.Verdict == "EMPTY")} ERROR={results.Count(r => r.Verdict == "ERROR")} TIMEOUT={results.Count(r => r.Verdict == "TIMEOUT")}");
        var failures = results.Where(r => r.Verdict is "EMPTY" or "ERROR" or "TIMEOUT").ToList();
        if (failures.Count > 0) {
            Console.WriteLine("[cmd] 非全 OK 清单（供修复登记）:");
            foreach (var f in failures)
                Console.WriteLine($"[cmd]   {f.Verdict,-7} {f.Cmd,-24} {f.Detail}");
            return 1;
        }
        Console.WriteLine("[cmd] COMMANDS SELFTEST OK — 全部命令有输出且无异常");
        return 0;
    }

    private static readonly (string Cmd, string Note)[] SelftestProbes = {
            ("/tools", "工具-首条时间锚点"),
            ("/mcp list", "MCP-首条时间锚点"),
            ("/mcp status", "MCP-连接状态查询"),
            ("/status", "综合状态"),
            ("/version", "版本"),
            ("/help", "帮助"),
            ("/context", "上下文"),
            ("/doctor", "环境诊断"),
            ("/env", "环境变量"),
            ("/usage", "用量"),
            ("/stats", "统计"),
            ("/cost today", "今日成本"),
            ("/config list", "配置清单"),
            ("/tasks", "任务"),
            ("/history", "历史"),
            ("/files", "文件"),
            ("/tag list", "标签"),
            ("/trust list", "信任"),
            ("/privacy-settings show", "隐私"),
            ("/theme", "主题当前值"),
            ("/effort", "推理力度当前值"),
            ("/sampling", "采样参数当前值"),
            ("/vendor", "供应商引擎路径"),
            ("/model info", "模型信息"),
            ("/agents", "代理列表"),
            ("/advisor", "顾问模式当前态"),
            ("/assistant", "助手模式当前态"),
            ("/buddy", "伙伴精灵信息"),
            ("/switch", "输出显示模式当前态"),
            ("/memory", "记忆文件列表"),
            ("/plan status", "计划模式状态查询"),
            ("/summary", "摘要"),
            ("/worktree list", "工作树"),
            ("/status", "状态聚合"),
            ("/session list", "会话列表"),
            ("/diff", "未提交变更"),
            ("/skills", "自定义技能列表"),
            ("/hooks", "Hook配置列表"),
            ("/plugin", "插件列表"),
            ("/permissions", "权限规则列表与后台待确认收件箱"),
            ("/permissions pending", "后台待确认收件箱列表"),
            ("/workflows", "工作流列表"),
            ("/debuglog", "调试日志状态"),
            ("/statusline", "状态栏当前配置"),
            ("/diag", "崩溃快照查询"),
            ("/heapdump", "运行时诊断查询"),
            ("/falv", "推理引擎帮助"),
            ("/peers", "对等节点列表"),
            ("/exit", "退出类-确认"),
            ("/nosuchcmd", "未知命令"),
            ("/?", "别名-help"),
            ("/x", "别名-exit"),
    };

    /// <summary>探单命令 — 提交 → 等终态 → 分类（OK=有 assistant 输出 / EMPTY=空回合 /
    /// ERROR=Error 事件 / TIMEOUT=超时未终态）；detail 附输出长度与首部预览。</summary>
    private static async Task<(string Verdict, string Detail)> ProbeOneCommandAsync(EngineSession session, string cmd) {
        session.Client.Submit(cmd);
        var texts = new List<string>();
        string? error = null;
        var finished = false;
        using var cts = new CancellationTokenSource(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.CancelAfterMs"));
        try {
            while (!cts.Token.IsCancellationRequested && !finished) {
                await Task.Delay(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.Delay1Ms"), cts.Token).ConfigureAwait(false);
                foreach (var evt in session.Client.DrainEvents()) {
                    switch (evt) {
                        case BridgeEvent.AssistantMessage(var text, _, _, _, _, _):
                            texts.Add(text);
                            break;
                        case BridgeEvent.Error(var message):
                            error = message;
                            finished = true;
                            break;
                        case BridgeEvent.TurnCompleted or BridgeEvent.TurnInterrupted:
                            finished = true;
                            break;
                    }
                }
            }
        } catch (OperationCanceledException) {
        }

        if (error is not null)
            return ("ERROR", Truncate(error, 70));
        if (!finished)
            return ("TIMEOUT", "25s 无终态");
        var joined = string.Join("\n", texts).Trim();
        if (joined.Length == 0)
            return ("EMPTY", "回合完成但零输出（断层疑似：退出类/交互类降级）");
        return ("OK", $"len={joined.Length} | {Truncate(joined.Replace("\n", "⏎"), 50)}");
    }

    /// <summary>截断预览（单行化）。</summary>
    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    /// <summary>后台任务与蜂群快照链路真机自检（ADR 0080）— 真实 <see cref="EngineSession"/>（真实泵 + 进程内消费者）：
    /// ① 经 IEventConsumer 接口投递一条后台任务事件，断言 <c>background_task</c> 到达回合事件队列
    /// （消费者缺显式实现时接口调用静默落入空实现 — 回归即表现为零事件）；
    /// ② 影子蜂群（不跑蜂、不落盘）同一份记录，开关 <c>SwarmFormationTuiSnapshot</c> 关闭 → 开启各推一轮，
    /// 原样打印两次事件数与内容，关闭为 0、开启为 1 才通过；
    /// ③ 经接口投递 OnStatus("compacting") / OnStatus(null)，断言 2 条 <c>status</c> 事件到达（压缩进行中可见的数据源）。</summary>
    public static async Task<int> RunSelftestBackgroundAsync() {
        using var logLevelScope = EnvVarScope.Set("JCC_LOG_LEVEL", "Error");
        using var formationScope = EnvVarScope.Set("JCC_SWARM_FORMATION", "1");
        TestEnvironmentDetector.ForceNonInteractive = true;
        await using var session = await EngineSession.CreateAsync().ConfigureAwait(false);
        _ = session.Client.DrainEvents();

        session.Client.Consumer.OnBackgroundTask("shell", TaskId.From("selftest-shell-1"), "ping -n 30", "running", "已运行 3s");
        var shellEvents = session.Client.DrainEvents().OfType<BridgeEvent.BackgroundTask>().ToList();
        Console.WriteLine($"[bg] 接口投递 background_task → 收到 {shellEvents.Count} 条");
        foreach (var e in shellEvents)
            Console.WriteLine($"[bg]   kind={e.Kind} id={e.TaskId} desc={e.Description} state={e.State} detail={e.Detail}");

        session.Client.Consumer.OnStatus("compacting");
        session.Client.Consumer.OnStatus(null);
        var statusEvents = session.Client.DrainEvents().OfType<BridgeEvent.StatusChanged>().ToList();
        Console.WriteLine($"[bg] 接口投递 OnStatus(compacting)/(null) → 收到 status {statusEvents.Count} 条: [{string.Join(", ", statusEvents.Select(e => e.Status ?? "null"))}]");

        var swarmService = session.Services.GetService<ISwarmService>();
        if (swarmService is null) {
            Console.WriteLine("[bg] FAIL — ISwarmService 未在 TUI 会话容器注册，蜂群快照链路无数据源");
            return 1;
        }
        var submit = await swarmService.SubmitAsync(new AtomicTaskSpec {
            ScopeItems = ["TUI 蜂群快照链路自检"],
            Boundaries = new SwarmBoundaries { AllowedPaths = ["non_deliverables_tools/**"] },
            AcceptanceItems = ["自检事件数符合预期"],
            Nodes = [new BeeNodeSpec { Id = "bee-1", Objective = "自检占位节点", Verification = "无需验证", Variant = "explore" }],
        }, session.SessionId).ConfigureAwait(false);
        Console.WriteLine($"[bg] 影子蜂群提交 accepted={submit.Accepted} shadow={submit.Shadow} state={submit.State} | {submit.Message}");
        if (!submit.Accepted)
            return 1;

        var counts = new Dictionary<string, int>();
        foreach (var flag in new[] { "0", "1" }) {
            using var snapshotScope = EnvVarScope.Set("JCC_SWARM_FORMATION_TUI_SNAPSHOT", flag);
            _ = session.Client.DrainEvents();
            await session.PublishBackgroundSnapshotAsync().ConfigureAwait(false);
            var swarmEvents = session.Client.DrainEvents().OfType<BridgeEvent.SwarmUpdated>().ToList();
            counts[flag] = swarmEvents.Count;
            Console.WriteLine($"[bg] SwarmFormationTuiSnapshot={flag} → swarm_updated {swarmEvents.Count} 条");
            foreach (var e in swarmEvents)
                Console.WriteLine($"[bg]   swarm={e.SwarmId} formation={e.Formation} nodes=[{string.Join(", ", e.Nodes.Select(n => $"{n.NodeId}:{n.Role}:{n.State}"))}] elapsedMs={e.ElapsedMs}");
        }

        var pass = shellEvents.Count == 1 && statusEvents.Count == 2 && counts["0"] == 0 && counts["1"] == 1;
        Console.WriteLine(pass
            ? "[bg] BACKGROUND SELFTEST OK — 后台任务事件 1 条；阶段状态 2 条；蜂群快照 关=0 / 开=1"
            : "[bg] BACKGROUND SELFTEST FAIL — 见上方原样输出");
        return pass ? 0 : 1;
    }

    /// <summary>真实回合计时探针（ADR 0080 — 诊断 TUI 链路回复延迟）— 提交一个真实回合
    /// （走用户交互同链：EngineTurnClient → SessionController(mainAgent) → QueryEngine），
    /// 逐事件打印相对时间戳（turn_started/首思考/首 token/完成/错误），60s 超时兜底。</summary>
    public static async Task<int> RunSelftestTurnAsync() {
        using var logLevelScope = EnvVarScope.Set("JCC_LOG_LEVEL", "Error");
        TestEnvironmentDetector.ForceNonInteractive = true;
        await using var session = await EngineSession.CreateAsync().ConfigureAwait(false);
        _ = session.Client.DrainEvents();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        session.Client.Submit("只回复两个字母: ok");
        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms 提交 /btw");

        string? firstThinking = null;
        string? firstToken = null;
        var tokenTotal = 0;
        var assistantMessages = new List<string>();
        while (sw.ElapsedMilliseconds < 60_000) {
            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.Delay2Ms")).ConfigureAwait(false);
            foreach (var evt in session.Client.DrainEvents()) {
                switch (evt) {
                    case BridgeEvent.TurnStarted:
                        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms turn_started");
                        break;
                    case BridgeEvent.ThinkingStarted:
                        if (firstThinking is null) {
                            firstThinking = $"{sw.ElapsedMilliseconds}ms";
                            Console.WriteLine($"[probe] t={firstThinking} 首思考");
                        }
                        break;
                    case BridgeEvent.TokenDelta(var delta, _):
                        if (firstToken is null) {
                            firstToken = $"{sw.ElapsedMilliseconds}ms";
                            Console.WriteLine($"[probe] t={firstToken} 首 token");
                        }
                        tokenTotal += delta;
                        break;
                    case BridgeEvent.AssistantMessage(var text, var markdown, var msgId, var thinkMs, var cot, var redacted):
                        assistantMessages.Add(text);
                        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms assistant_message #{assistantMessages.Count} | id={msgId} thinkMs={thinkMs} cotLen={cot?.Length ?? 0} redacted={redacted} | textLen={text.Length} markdown={(markdown is not null ? "有" : "null")} | 首部: {text[..Math.Min(60, text.Length)]}");
                        break;
                    case BridgeEvent.TurnCompleted:
                        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms turn_completed | 首思考={firstThinking} 首 token={firstToken} | token总长={tokenTotal} | assistant_message数={assistantMessages.Count}");
                        foreach (var (msg, idx) in assistantMessages.Select((m, i) => (m, i + 1)))
                            Console.WriteLine($"[probe] 消息#{idx} 长度={msg.Length} 双倍检测={(msg.Length > 2 && msg[..(msg.Length / 2)] == msg[(msg.Length / 2)..] ? "前半==后半（内容双倍）" : "无")}");
                        return 0;
                    case BridgeEvent.Error(var message):
                        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms ERROR: {message}");
                        return 1;
                }
            }
        }

        Console.WriteLine($"[probe] t={sw.ElapsedMilliseconds}ms 超时（60s 无 turn_completed）| 首思考={firstThinking} 首 token={firstToken}");
        return 1;
    }

    /// <summary>等待当前回合终态（turn_completed/interrupted/error — 排空事件循环）。</summary>
    private static async Task WaitTurnCompleteAsync(EngineSession session, TimeSpan timeout) {
        using var cts = new CancellationTokenSource(timeout);
        try {
            while (!cts.Token.IsCancellationRequested) {
                await Task.Delay(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.Delay3Ms"), cts.Token).ConfigureAwait(false);
                foreach (var evt in session.Client.DrainEvents()) {
                    if (evt is BridgeEvent.TurnCompleted or BridgeEvent.TurnInterrupted or BridgeEvent.Error) {
                        return;
                    }
                }
            }
        } catch (OperationCanceledException) {
        }
    }

    /// <summary>交互模式 — TTY 检查 → UTF-8 → raw mode → 引擎组装（Console.Out 重定向 stderr 防引擎污染渲染）→ REPL 主循环。
    /// ADR 0149：改为 public 供 jcc 宿主默认调用（NativeTui.Host 已改为 Library）。</summary>
    public static async Task<int> RunInteractiveAsync(bool useRawStdinPump = false) {
        if (!ValidateInteractiveEnvironment()) {
            return 1;
        }
        ConfigureConsoleEncoding();
        using var raw = (Environment.GetEnvironmentVariable(JccEnvVar.ForceTty.ToValue()) == "1" ? (IDisposable?)null : new RawConsoleMode());
        // DSG070：启动时刷新 ~/.jcc/README.md 配置地图（内容未变不写盘；失败不阻塞启动）
        try {
            await ConfigSurfaceDocumenter.EnsureReadmeAsync(new IO.FileSystem.PhysicalFileSystem()).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diag.WriteLine($"[NativeTui.Host] 刷新配置地图 README 失败（忽略）: {ex.Message}");
        }
        // TASK077 — 启动诊断行保存（纫入 TUI 渲染 — 应用内选区覆盖，不写 Console.Error 避免 scrollback 重复）
        // TASK108 P12 — 携带语义：状态行 dim、诊断行 Warning（首帧「引擎启动中…」不再画成错误红）
        var startupLines = BuildStartupLines(TuiDisplayFlags.StartupSummaryVerbose);
        using var logLevelScope = EnvVarScope.Set("JCC_LOG_LEVEL", "Error");
        TestEnvironmentDetector.ForceNonInteractive = true;

        // TUI 渲染独占 writer — 闸门换装前捕获（换装后 Console.Out 是环形缓冲 writer，不可用作渲染通道）
        var tuiOutput = Console.Out;
        // TASK077 控制台抑制闸门 — 会话期 Console.Out/Error 全部导入环形缓冲（替换旧 SetOut(Console.Error) 拦截）
        using var consoleSuppression = ConsoleSuppressionGate.Begin("TUI 会话");
        // E1 崩溃兜底 — 运行期内异常/信号退出统一补发硬件光标 Show + bracketed paste Disable
        var kittyKeyboard = KittyKeyboardProtocol.ShouldEnable(Environment.GetEnvironmentVariable("WT_SESSION"));
        using var restoreGuard = new TerminalRestoreGuard(tuiOutput, kittyKeyboard ? KittyKeyboardProtocol.Disable : null);
        // earlyInput — 引擎组装窗口期按键捕获（基准 earlyInput.ts:29-67 — 启动期输入不丢失）
        var earlyKeys = Environment.GetEnvironmentVariable(JccEnvVar.ForceTty.ToValue()) == "1"
            ? new List<ConsoleKeyInfo>()
            : EarlyInputBuffer.CaptureAvailable(() => Console.KeyAvailable, Console.ReadKey);
        // 终端查询路由器（TASK067 批4 — 探测链路地基）
        using var terminalQuerier = new TerminalQuerier(tuiOutput);
        // TASK078 — 首帧最小集：不依赖引擎的工作（~10ms），先构造 ReplShell 渲染首帧
        var banner = new BannerItem("0.0.0", "当前模型未设置", "API 按量计费", Environment.CurrentDirectory);
        var inputPump = CreateInputPump(useRawStdinPump, terminalQuerier);
        // TASK066 板块A — 终端状态三路装配（首帧必需 — 标题/tab/进度）
        var terminalStatus = CreateTerminalStatus(tuiOutput);
        // TASK066 板块B — 用户键位装配（不依赖引擎，首帧加载）
        var keybindingLoad = LoadKeybindingsAndReport();

        // TASK078 — 闭包包装的 lazy 委托引用（引擎就绪后填充，ReplShell 构造时用闭包捕获）
        var refs = new InteractiveHostRefs();
        // TASK416 — 终端查询器交给宿主引用：引擎加载完成后 OSC 11 探测背景色（主题 auto 跟随终端）
        refs.TerminalQuerier = terminalQuerier;

        // TASK078 — LazyEngine 占位 IReplEngine（首帧用，后台引擎就绪后 AttachReal 注入）
        var lazyEngine = new LazyEngine();

        // TASK078 — 首帧：用 LazyEngine + null/no-op/闭包委托构造 ReplShell（~60ms）
        var shell = await CreateConfiguredShellAsync(
            banner, tuiOutput, keybindingLoad, inputPump, terminalStatus, kittyKeyboard,
            lazyEngine, refs, startupLines, earlyKeys).ConfigureAwait(false);

        // TASK078 — 后台预热引擎（fire-and-forget — 不阻塞首帧主循环）
        var engineLoadTask = StartEngineLoadAsync(shell, lazyEngine, refs);

        // TASK078 — 主循环（首帧已渲染，后台引擎预热中 — LazyEngine 占位 DrainEvents 返回空）
        shell.Run();
        shell.WriteExit();
        await CleanupInteractiveHostAsync(engineLoadTask, refs, inputPump).ConfigureAwait(false);
        return 0;
    }

    private sealed class InteractiveHostRefs {
        public EngineSession? LoadedSession;
        public Action<string>? Clipboard;
        public Action<string>? CopySelection;
        public Action<string, string>? OnStopTask;
        public Func<string, Task>? SaveThemeAsync;
        public Func<string?>? StatusLineModelProvider;
        public Func<string, bool>? GitignorePredicate;
        /// <summary>TASK416 — 终端查询器（引擎加载完成后探测 OSC 11 背景色 → 主题 auto 跟随终端深浅色）。</summary>
        public TerminalQuerier? TerminalQuerier;
        /// <summary>TASK416 — 最近一次 OSC 11 探测结果（true = 浅色背景；null = 未知回退按小时）。</summary>
        public bool? LightTerminalBackground;
        /// <summary>TASK416 — /reload-tui 主题重读委托（宿主绑定：重读 theme 设置并重新探测终端背景）。</summary>
        public Func<Task<string?>>? ReloadTuiAsync;

        public void OnAuthSettled(bool success) {
            if (!success) return;
            if (LoadedSession is { } session)
                _ = Task.Run(() => session.RefreshHubSessionAsync(waitForModels: true, announce: true));
        }
    }

    private static KeybindingLoadResult LoadKeybindingsAndReport() {
        var keybindingLoad = KeybindingLoader.Load();
        foreach (var keybindingError in keybindingLoad.Errors) {
            Console.Error.WriteLine(keybindingError.ToString());
        }
        return keybindingLoad;
    }

    private static async Task<ReplShell> CreateConfiguredShellAsync(
        BannerItem banner, TextWriter tuiOutput, KeybindingLoadResult keybindingLoad, IInputPump? inputPump,
        TerminalStatusCoordinator terminalStatus, bool kittyKeyboard, LazyEngine lazyEngine, InteractiveHostRefs refs,
        List<(string Text, StartupLineKind Kind)> startupLines, List<ConsoleKeyInfo> earlyKeys) {
        var issueOwnerRepo = await ResolveIssueOwnerRepoAsync().ConfigureAwait(false);
        var currentBranch = await ResolveCurrentBranchAsync().ConfigureAwait(false);
        var highlighter = Environment.GetEnvironmentVariable("JCC_NO_SYNTAX_HIGHLIGHT") is null ? new TextMateCodeHighlighter(dark: true) : null;
        var shell = new ReplShell(engine: lazyEngine, banner: banner, output: tuiOutput, new ReplShellOptions { Commands = null, Keybindings = keybindingLoad.Profile, InputPump = inputPump, TerminalStatus = terminalStatus, AlternateScreen = new AlternateScreenController(tuiOutput.Write), Clipboard = text => refs.Clipboard?.Invoke(text), CopySelection = text => refs.CopySelection?.Invoke(text), OpenUrl = OpenUrlInBrowser, OpenFile = path => _ = ExternalEditorLauncher.EditAsync(path), OnStopTask = (kind, taskId) => refs.OnStopTask?.Invoke(kind, taskId), OnAuthSettled = refs.OnAuthSettled, SaveThemeAsync = name => refs.SaveThemeAsync?.Invoke(name) ?? Task.CompletedTask, StatusLineModelProvider = () => refs.StatusLineModelProvider?.Invoke(), StatusLineCwdProvider = () => Environment.CurrentDirectory, StatusLineBranchProvider = () => currentBranch, GitignorePredicate = path => refs.GitignorePredicate?.Invoke(path) ?? false, LaunchExternalEditor = text => ExternalEditorLauncher.EditAsync(text), SaveExportAsync = text => SaveConversationExportAsync(text), SearchSource = new RipgrepSearcher(), LoadImageFromFile = LoadImageFromFile, ReadClipboardImage = ReadClipboardImage, WheelBaseLines = WheelSpeedTracker.ParseScrollSpeedBase(
                Environment.GetEnvironmentVariable("CLAUDE_CODE_SCROLL_SPEED")), IssueOwnerRepo = issueOwnerRepo, ShellTimeoutSeconds = 120, WorkspaceRoot = Environment.CurrentDirectory, KittyKeyboard = kittyKeyboard, CodeHighlighter = highlighter, StreamingProjector = new StreamingMarkdownProjector(), SlashArgumentCompletion = JccFeatureFlags.SlashArgCompletionEnabled, SlashArgumentEnterTyped = JccFeatureFlags.SlashArgEnterTypedEnabled, ComposerUndoRedo = JccFeatureFlags.ComposerUndoRedoEnabled, ComposerUndoAttachments = JccFeatureFlags.ComposerUndoAttachmentsEnabled, VimExtraBindings = JccFeatureFlags.VimExtraBindingsEnabled, VimRedoKey = JccFeatureFlags.VimRedoKeyEnabled, TuiFocusMode = JccFeatureFlags.TuiFocusEnabled, TuiFocusHidePanels = JccFeatureFlags.TuiFocusHidePanelsEnabled, TuiTranscriptSelect = JccFeatureFlags.TuiTranscriptSelectEnabled, TuiTranscriptYank = JccFeatureFlags.TuiTranscriptYankEnabled, TuiWorkspace = JccFeatureFlags.TuiWorkspaceEnabled, TuiWorkspacePreview = JccFeatureFlags.TuiWorkspacePreviewEnabled, TuiWorkspaceSubagent = JccFeatureFlags.TuiWorkspaceSubagentEnabled, WorkspaceFileLoader = WorkspaceFileLoader.Load, IsLightTerminalBackground = () => refs.LightTerminalBackground, ReloadTuiAsync = () => refs.ReloadTuiAsync?.Invoke() ?? Task.FromResult<string?>(null), KeybindingConfigPath = KeybindingLoader.DefaultPath, FooterHint = TuiDisplayFlags.StartupSummaryVerbose ? null : ConfigSurfaceCatalog.BuildStartupFooterHint() });
        foreach (var (line, kind) in startupLines) {
            shell.AddStartupLine(line, kind);
        }
        foreach (var earlyKey in earlyKeys) {
            shell.HandleKey(earlyKey);
        }
        return shell;
    }

    private static async Task CleanupInteractiveHostAsync(Task engineLoadTask, InteractiveHostRefs refs, IInputPump? inputPump) {
        await WaitEngineLoadAsync(engineLoadTask).ConfigureAwait(false);
        if (refs.LoadedSession is not null) {
            await refs.LoadedSession.DisposeAsync().ConfigureAwait(false);
        }
        if (inputPump is IDisposable d) {
            d.Dispose();
        }
        Console.WriteLine("NativeTui.Host 已退出。");
    }

    private static bool ValidateInteractiveEnvironment() {
        if (Environment.GetEnvironmentVariable(JccEnvVar.ForceTty.ToValue()) == "1" || (!Console.IsInputRedirected && !Console.IsOutputRedirected)) {
            return true;
        }
        Console.Error.WriteLine("交互模式需要真实终端（stdin/stdout 被重定向）。请直接在终端运行 jcc，或用 --selftest 跑非交互冒烟。");
        return false;
    }

    private static void ConfigureConsoleEncoding() {
        Console.OutputEncoding = Encoding.UTF8;
        // RawStdinPump 按 UTF-8 读取原始字节；重定向 stdin 的探针场景设置可能抛 IOException，保持静默降级。
        try {
            Console.InputEncoding = Encoding.UTF8;
        } catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException) {
            Diag.WriteLine($"[NativeTui.Host] 设置 UTF-8 输入编码失败（可能为管道/重定向输入）: {ex.Message}");
        }
    }

    private static void AppendStartupLine(List<(string Text, StartupLineKind Kind)> startupLines, string line, StartupLineKind kind = StartupLineKind.Status) {
        foreach (var part in line.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)) {
            startupLines.Add((part, kind));
        }
    }

    internal static List<(string Text, StartupLineKind Kind)> BuildStartupLines(bool verboseStartup) {
        var startupLines = new List<(string Text, StartupLineKind Kind)>();
        AppendStartupLine(startupLines, ReplShell.EngineStartingLine);
        // DSG070 → TASK417：启动摘要收编 —— 默认不再把配置路径说明压在 LOGO 上方（首屏还给品牌与对话）；
        // 配置/地图入口改为 footer 右下常驻提示（见 CreateConfiguredShellAsync.FooterHint）。
        // JCC_TUI_VERBOSE_STARTUP=1 时保留完整 4 行摘要（唯一来源 ConfigSurfaceCatalog），列在 banner 下方。
        if (verboseStartup) {
            foreach (var summaryLine in ConfigSurfaceCatalog.BuildStartupSummary())
                AppendStartupLine(startupLines, summaryLine);
        }
        // 字形能力探测 —— legacy console 缺 ❯ 等字形时降级为 ASCII 等价字形
        Figures.AsciiFallback = !TerminalCapabilities.IsUnicodeSupported();
        if (JccFeatureFlags.DebugLogEnabled) {
            AppendStartupLine(startupLines, HyperlinkEmitter.FormatDiagnostic(), StartupLineKind.Diagnostic);
            AppendStartupLine(startupLines, $"[diag] 字形: Unicode={!Figures.AsciiFallback} 提示符={Figures.Pointer}", StartupLineKind.Diagnostic);
            AppendStartupLine(startupLines, $"[diag] 开关: MouseTracking={TuiDisplayFlags.MouseTrackingEnabled} Hover={TuiDisplayFlags.HoverHighlightEnabled} ClickExpand={TuiDisplayFlags.ClickExpandEnabled} (JCC_NO_MOUSE_TRACKING={Environment.GetEnvironmentVariable(JccEnvVar.NoMouseTracking.ToValue()) ?? "(未设置)"})", StartupLineKind.Diagnostic);
            AppendStartupLine(startupLines, $"[diag] 开关: SlashArgCompletion={JccFeatureFlags.SlashArgCompletionEnabled} SlashArgEnterTyped={JccFeatureFlags.SlashArgEnterTypedEnabled} ComposerUndoRedo={JccFeatureFlags.ComposerUndoRedoEnabled} ComposerUndoAttachments={JccFeatureFlags.ComposerUndoAttachmentsEnabled} VimExtraBindings={JccFeatureFlags.VimExtraBindingsEnabled} VimRedoKey={JccFeatureFlags.VimRedoKeyEnabled} TuiFocusMode={JccFeatureFlags.TuiFocusEnabled} TuiFocusHidePanels={JccFeatureFlags.TuiFocusHidePanelsEnabled} TuiTranscriptSelect={JccFeatureFlags.TuiTranscriptSelectEnabled} TuiTranscriptYank={JccFeatureFlags.TuiTranscriptYankEnabled} TuiWorkspace={JccFeatureFlags.TuiWorkspaceEnabled} TuiWorkspacePreview={JccFeatureFlags.TuiWorkspacePreviewEnabled} TuiWorkspaceSubagent={JccFeatureFlags.TuiWorkspaceSubagentEnabled}", StartupLineKind.Diagnostic);
        }
        return startupLines;
    }

    private static IInputPump? CreateInputPump(bool useRawStdinPump, TerminalQuerier terminalQuerier) {
        return useRawStdinPump || OperatingSystem.IsWindows() ? new RawStdinPump(terminalQuerier) : null;
    }

    private static TerminalStatusCoordinator CreateTerminalStatus(TextWriter tuiOutput) {
        var titleTracker = new TerminalTitleTracker(
            "JoinCode",
            OperatingSystem.IsWindows()
                ? title => Console.Title = title
                : title => tuiOutput.Write(Osc.SetTitle(title)),
            disabled: Environment.GetEnvironmentVariable("CLAUDE_CODE_DISABLE_TERMINAL_TITLE") is not null
                and not ("0" or "false"),
            cwd: Environment.CurrentDirectory);
        var tabStatusEnabled = Environment.GetEnvironmentVariable(JccEnvVar.TuiTabStatus.ToValue()) != "0";
        return new TerminalStatusCoordinator(
            tuiOutput, titleTracker, tabStatusEnabled,
            progressEnabled: TerminalCapabilities.IsProgressReportingAvailable());
    }

    private static void OpenUrlInBrowser(string url) {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
            return;
        }
        try {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) {
            Diag.WriteLine($"[NativeTui.Host] 打开链接失败 ({url}): {ex.Message}");
        }
    }

    private static void ReportEngineStartupFailure(LazyEngine engine, string failure) {
        engine.EnqueueError(failure);
        Console.Error.WriteLine($"{failure}。请检查 jcc 引擎配置（settings.json / providers）后重试。");
    }

    private static Task StartEngineLoadAsync(ReplShell shell, LazyEngine lazyEngine, InteractiveHostRefs refs) {
        return Task.Run(async () => {
            try {
                await LoadAndAttachEngineAsync(shell, lazyEngine, refs).ConfigureAwait(false);
            } catch (ConfigurationException ex) {
                // 配置异常冒泡给 Main 之前必须先上屏：主循环不退出就没人 await 这个任务，
                // 原先直接重抛等于异常彻底蒸发 —— 真机实测界面永远停在「引擎启动中…」。
                ReportEngineStartupFailure(lazyEngine, $"引擎启动失败: {ChatCommandBase.FormatUserError(ex)}");
                throw;
            } catch (Exception ex) {
                ReportEngineStartupFailure(lazyEngine, $"引擎启动失败: {ChatCommandBase.FormatUserError(ex)}");
            }
        });
    }

    private static async Task LoadAndAttachEngineAsync(ReplShell shell, LazyEngine lazyEngine, InteractiveHostRefs refs) {
        refs.LoadedSession = await EngineSession.CreateAsync().ConfigureAwait(false);
        var session = refs.LoadedSession;
        var argumentCompletion = JccFeatureFlags.SlashArgCompletionEnabled
            ? await ArgumentCompletionAssembly.LoadAsync(session.Services).ConfigureAwait(false)
            : null;
        var commands = WithTuiLocalCommands(ApplyPickerHints(
            SlashCommandSource.Load(session.Services),
            ModelPickerAssembly.LoadModelArgumentValues(session.Services),
            argumentCompletion));
        // TASK214 — /model 参数值域随供应商/模型切换刷新（否则补全停留在启动时清单）
        var pickerEngine = BuildPickerEngine(session, shell, argumentCompletion);
        var preferences = await LoadHostPreferencesAsync(session, refs).ConfigureAwait(false);
        await BindLoadedSessionUiAsync(shell, session, lazyEngine, refs, commands, pickerEngine, preferences).ConfigureAwait(false);
        ApplyLoadedSessionStartupHints(session, shell);
    }

    private static void RefreshModelArguments(ReplShell shell, EngineSession session, ArgumentCompletionValues? argumentCompletion) {
        shell.AttachEngineServices(
            WithTuiLocalCommands(
                ApplyPickerHints(
                    SlashCommandSource.Load(session.Services),
                    ModelPickerAssembly.LoadModelArgumentValues(session.Services),
                    argumentCompletion)),
            themeName: null, commandUsage: null, statusLineTemplate: null);
    }

    /// <summary>TASK416 — 追加 TUI 本地拦截命令到补全清单（由 ReplShell SubmitController 本地消费，不过引擎）：
    /// find = /find [关键词] 会话内查找（Kimi 2.9）；reload-tui = /reload-tui 重载键位/主题/@ 索引（Kimi 2.12）。
    /// 仅当对应 TuiParam 开关开启（默认开）时加入 — 关闭时命令按普通文本透传引擎，不应出现在建议里。</summary>
    private static IReadOnlyList<CommandSuggestion> WithTuiLocalCommands(IReadOnlyList<CommandSuggestion> commands) {
        var extras = new List<CommandSuggestion>(2);
        if (TuiParams.GetInt("ReplShell.FindCommand") != 0) {
            extras.Add(new CommandSuggestion("find", "搜索会话内容（详细转录内高亮匹配）", [], IsHidden: false,
                ArgumentHint: "关键词", IsAvailableWithoutLogin: true));
        }
        if (TuiParams.GetInt("ReplShell.ReloadTuiCommand") != 0) {
            extras.Add(new CommandSuggestion("reload-tui", "重新加载 TUI 配置（键位 / 主题 / @ 文件索引）", [], IsHidden: false,
                IsAvailableWithoutLogin: true));
        }
        return extras.Count == 0 ? commands : [.. commands, .. extras];
    }

    private static CommandPickerEngine BuildPickerEngine(EngineSession session, ReplShell shell, ArgumentCompletionValues? argumentCompletion) {
        // M7-6 模型选择器 + TASK058 供应商选择器
        return new CommandPickerEngine(
            new CommandPickerEngine(
                session.Client,
                "/model",
                "模型",
                () => ModelPickerAssembly.LoadItems(session.Services),
                id => {
                    ModelPickerAssembly.ApplyModel(session.Services, id);
                    session.RefreshSessionInfo();
                    RefreshModelArguments(shell, session, argumentCompletion);
                },
                () => ModelPickerAssembly.LoadEffortConfig(session.Services),
                level => ModelPickerAssembly.ApplyEffort(session.Services, level),
                emptyHint: "当前供应商没有可用模型清单 — 用 /vendor 切换供应商，或用 /model <模型ID> 直接指定"),
            "/vendor",
            "供应商",
            () => VendorPickerAssembly.LoadItems(session.Services),
            vendor => {
                VendorPickerAssembly.ApplyVendor(session.Services, vendor);
                session.RefreshSessionInfo();
                RefreshModelArguments(shell, session, argumentCompletion);
            });
    }

    private sealed record SessionUiPreferences(
        string? ThemeName, CommandUsageMemory? CommandUsage, bool VimMode, string? StatusLineTemplate,
        string? DefaultShell, Func<string, bool>? GitignorePredicate, StatusLineAlign StatusLineAlignment);

    private static async Task<SessionUiPreferences> LoadHostPreferencesAsync(EngineSession session, InteractiveHostRefs refs) {
        // TASK416 — 先经 OSC 11 探测终端背景深浅色（Kimi 2.11 主题 auto 跟随终端）：无应答/开关关 → null 回退按小时
        refs.LightTerminalBackground = await DetectLightTerminalBackgroundAsync(refs.TerminalQuerier).ConfigureAwait(false);
        var themeName = await LoadThemeNameAsync(session.Services, refs.LightTerminalBackground).ConfigureAwait(false);
        var commandUsage = await CommandUsageMemory.LoadAsync(CommandUsageMemory.DefaultFilePath).ConfigureAwait(false);
        var vimMode = await LoadVimModeAsync(session.Services).ConfigureAwait(false);
        var statusLineTemplate = await LoadStatusLineTemplateAsync(session.Services).ConfigureAwait(false);
        var statusLineAlignment = StatusLineRowLayout.Parse(await LoadSettingAsync(session.Services, "statusline.align").ConfigureAwait(false));
        var defaultShell = await LoadSettingAsync(session.Services, "defaultShell").ConfigureAwait(false);
        var gitignorePredicate = await LoadGitignorePredicateAsync(session.Services, Environment.CurrentDirectory).ConfigureAwait(false);
        return new SessionUiPreferences(themeName, commandUsage, vimMode, statusLineTemplate, defaultShell, gitignorePredicate, statusLineAlignment);
    }

    private static async Task BindLoadedSessionUiAsync(
        ReplShell shell, EngineSession session, LazyEngine lazyEngine, InteractiveHostRefs refs,
        IReadOnlyList<CommandSuggestion> commands, CommandPickerEngine pickerEngine, SessionUiPreferences preferences) {
        var clipboardService = session.Services.GetService<IClipboardService>();
        // TASK078 — /?? //ask 拦截为正常回合
        var clarifyEngine = new ClarifyModeEngine(pickerEngine, JoinCode.ChatCommands.AskClarifyPrompts.SystemPrompt);
        var transparencyEngine = new PromptTransparencyEngine(clarifyEngine);

        // TASK078 — 填充闭包委托引用（ReplShell 构造时传入的闭包现在生效）
        refs.Clipboard = text => _ = clipboardService?.SetTextAsync(text);
        refs.CopySelection = text => _ = clipboardService?.SetTextAsync(text);
        refs.OnStopTask = (kind, taskId) => session.Client.StopBackgroundTask(kind, TaskId.From(taskId));
        refs.SaveThemeAsync = name => SaveThemeAsync(session.Services, name);
        refs.StatusLineModelProvider = () => session.Services.GetService<IFastModeService>()?.PrimaryModelId;
        refs.GitignorePredicate = preferences.GitignorePredicate;
        // TASK416 — /reload-tui 主题重读：重新探测终端背景色 + 重读 settings theme
        refs.ReloadTuiAsync = () => ReloadTuiThemeAsync(session, refs);

        // TASK078 — 注入真实引擎 + 引擎服务
        lazyEngine.AttachReal(transparencyEngine);
        shell.AttachEngineServices(commands, preferences.ThemeName, preferences.CommandUsage, preferences.StatusLineTemplate,
            preferences.DefaultShell, preferences.VimMode, preferences.StatusLineAlignment);
        transparencyEngine.Attach(shell);

        // 绑定回调
        session.PermissionBridge.Bind(shell);
        session.AskBridge.Bind(shell);
        shell.AskQuestionInterruptProbe = () => session.AskBridge.HasPendingNotification;
        // TASK220 — 权限确认对话框真机诊断（默认关闭；走真实桥/渲染/按键链路，不调 LLM）
        TuiPermissionProbe.Start(session);
        // P4 — 权限解释接线（侧查询能力由引擎 DI 提供，映射在宿主侧做）
        PermissionExplainerAssembly.Attach(shell, session.Services);
        session.CommandCallbacks.Bind(
            clearScreen: shell.ClearMessagesExceptBannerAndSpinner,
            onExitRequested: () => shell.RequestExit("exit"));
        session.CommandCallbacks.BindInteractions(
            confirm: shell.ConfirmCommand,
            prompt: shell.PromptCommand,
            readPassword: shell.ReadPasswordCommand,
            beginSessionPicker: (request, ct) => shell.BeginSessionPickerCoreAsync(
                request.Entries.Select(e => new SessionPickerItem(e.SessionId.Value, e.Preview, e.Metadata)).ToList(),
                request.Title));
        await HistorySeeder.SeedAsync(shell, session.Services, session.SessionId).ConfigureAwait(false);
    }

    private static void ApplyLoadedSessionStartupHints(EngineSession session, ReplShell shell) {
        // TASK188 — 首跑未登录给一条可照做的步骤说明（footer 的「未登录」只是状态）
        if (session.NeedsFirstRunHint && string.IsNullOrWhiteSpace(session.CredentialShortHint)) {
            session.Client.Enqueue(new BridgeEvent.SystemNotice(string.IsNullOrWhiteSpace(session.CredentialHint)
                ? "首次使用：输入 /login 选择供应商并粘贴 API Key（登录凭据保存在本机，仅当前用户可读）"
                : session.CredentialHint));
        }
        // TASK188 — Hub 已登录但启动时目录还没模型（Hub 拉取慢/网络抖动）：后台补拉，避免必须重启
        if (session.ShouldRefreshModelsAtStartup) {
            _ = Task.Run(() => session.RefreshHubSessionAsync(waitForModels: true));
        }
        // ADR 0226 — 启动后台更新检查（CLI 主入口已启动）：完成后以系统旁白提示
        if (IO.Services.Update.UpdateStartupCheck.CurrentBackgroundTask is { } updateTask) {
            _ = NotifyUpdateCheckAsync(session, updateTask);
        }
    }

    private static async Task NotifyUpdateCheckAsync(EngineSession session, Task<IO.Services.Update.UpdateCheckOutcome> task) {
        try {
            var outcome = await task.ConfigureAwait(false);
            if (!string.IsNullOrEmpty(outcome.Message)) {
                session.Client.Enqueue(new BridgeEvent.SystemNotice(outcome.Message));
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[UPDATE] 提示展示失败: {ex.Message}");
        }
    }

    private static async Task WaitEngineLoadAsync(Task engineLoadTask) {
        // TASK078 — 等待后台引擎加载完成（5s 超时 — 引擎卡住时不阻塞退出）
        try {
            await Task.WhenAny(engineLoadTask, Task.Delay(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.DelayMs"))).ConfigureAwait(false);
        } catch { }
        try {
            await engineLoadTask.ConfigureAwait(false);
        } catch (ConfigurationException) {
            throw;
        } catch {
            // 引擎加载失败已在 Task 内打印错误，此处吞掉
        }
    }

    /// <summary>加载主题配置名（S9 接线 — 引擎 settings.json 的 theme 键经 IConfigurationService 读取）：
    /// auto 经 ThemeSelection.ResolveAutoName 唯一数据源解析（S11 遗留#3 收编 — 小时判定不再本地重写）；
    /// 未配置/读取失败返回 null（ReplShell 侧 ThemeSelection.Resolve 回退 dark）。</summary>
    /// <summary>图片文件读取（TASK066 板块E — 粘贴图片路径→附件委托宿主实现）：
    /// 字节读入 + magic 嗅探 mime（PNG/JPEG/GIF/WebP 四类，基准 imagePaste.ts:270 扩展名集）；
    /// 尺寸解析不做（DTO 可空 — 引擎侧按需降级）；任何失败 null（Core 层降级回退纯文本粘贴）。</summary>
    /// <param name="path">清理后的图片文件路径。</param>
    /// <returns>附件实例；不可读/非图片 null。</returns>
    private static ImageAttachment? LoadImageFromFile(string path) {
        try {
            if (!File.Exists(path)) {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) {
                return null;
            }

            var mediaType = bytes.Length >= 12 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                ? "image/png"
                : bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF
                    ? "image/jpeg"
                    : bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46
                        ? "image/gif"
                        : bytes.Length >= 12 && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50
                            ? "image/webp"
                            : null;
            if (mediaType is null) {
                return null;
            }

            return ImageAttachment.Of(Convert.ToBase64String(bytes), mediaType, Path.GetFileName(path), path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
            return null;
        }
    }

    /// <summary>读取剪贴板图片（TASK066 板块 E 收尾 — chat:imagePaste 委托宿主实现，
    /// 基准 imagePaste.ts:72-78 win32 命令形态）：PowerShell Get-Clipboard -Format Image →
    /// 临时 PNG 落盘 → 字节读入 base64 附件（mediaType 恒 image/png — Save 指定
    /// ImageFormat::Png 已归一，基准 WSL2 BMP 转换分支 :211-218 不触发；resize 降采样
    /// :221-225 与尺寸解析不做 — DTO dimensions 可空，LoadImageFromFile 同简化先例）；
    /// 非 Windows 返回 null（基准 darwin native NSPasteboard 路径 w2 无对应、linux
    /// xclip/wl-paste 形态首版不实现 — w2 主场景 win32，Unix 降级通知反馈）；
    /// 基准 check+save 两进程（:189-204）合并为单进程等价（save 命令内 if ($img)
    /// 守卫即 check — 无图时不落盘，进程启动一次省 ~1s；15s 超时守卫防大位图挂起）。</summary>
    /// <returns>附件实例（filename 基准默认 'Pasted image' — PromptInput.tsx:1161）；
    /// 剪贴板无图/非 Windows/启动失败/超时 null。</returns>
    private static async Task<ImageAttachment?> ReadClipboardImage() {
        if (!OperatingSystem.IsWindows()) {
            return null;
        }

        var path = Path.Combine(Path.GetTempPath(), "claude_cli_latest_screenshot.png");
        try {
            using var timeout = new CancellationTokenSource(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.CancelAfter1Ms"));
            using var process = new System.Diagnostics.Process();
            process.StartInfo = new System.Diagnostics.ProcessStartInfo {
                FileName = "powershell",
                Arguments = $"-NoProfile -Command \"$img = Get-Clipboard -Format Image; if ($img) {{ $img.Save('{path.Replace("'", "''")}', [System.Drawing.Imaging.ImageFormat]::Png) }}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            if (!process.Start()) {
                return null;
            }

            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            // 无图时 if ($img) 守卫不落盘 — 文件不存在即 check 失败（基准 :189-195 checkImage null 语义）
            if (!File.Exists(path)) {
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
            return bytes.Length == 0
                ? null
                : ImageAttachment.Of(Convert.ToBase64String(bytes), ImageAttachment.DefaultMediaType, ImageAttachment.DefaultFilename);
        } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
            or IOException or OperationCanceledException) {
            // PowerShell 不存在/超时/读盘失败 — null 降级（ReplShell 侧通知反馈）
            return null;
        } finally {
            // 临时文件清理（基准 :231-232 fire-and-forget deleteFile — 同步 finally 收口，
            // temp 归位清理是进程资源卫生 — ExternalEditorLauncher 同先例；失败静默 OS 兜底）
            try {
                File.Delete(path);
            } catch (IOException) {
            }
        }
    }

    /// <summary>TASK416 — 经 OSC 11 探测终端背景色是否浅色（Kimi 2.11 主题 auto 跟随终端）：
    /// ThemeSelection.AutoFollowTerminal 关闭或查询器缺失 → null；超时/无应答/非法负载由 QueryLightBackgroundAsync 返回 null，
    /// 调用方回退按小时解析。任何异常均降级 null（探测失败绝不影响启动与交互）。</summary>
    private static async Task<bool?> DetectLightTerminalBackgroundAsync(TerminalQuerier? querier) {
        if (querier is null || !ThemeSelection.AutoFollowTerminal) {
            return null;
        }

        try {
            var timeoutMs = ThemeSelection.BackgroundQueryTimeoutMs;
            return await querier.QueryLightBackgroundAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
        } catch (Exception ex) when (ex is ObjectDisposedException or IOException or InvalidOperationException) {
            return null;
        }
    }

    /// <summary>TASK416 — /reload-tui 主题重读：重新探测终端背景色并写回 refs（供之后 /theme auto 解析用），
    /// 再重读 settings theme（auto 按最新探测结果解析）；返回解析后的主题名（null = 未配置/读取失败 → 主题不变）。</summary>
    private static async Task<string?> ReloadTuiThemeAsync(EngineSession session, InteractiveHostRefs refs) {
        refs.LightTerminalBackground = await DetectLightTerminalBackgroundAsync(refs.TerminalQuerier).ConfigureAwait(false);
        return await LoadThemeNameAsync(session.Services, refs.LightTerminalBackground).ConfigureAwait(false);
    }

    private static async Task<string?> LoadThemeNameAsync(IServiceProvider services, bool? terminalIsLight = null) {
        try {
            var config = services.GetService<IConfigurationService>();
            if (config is null) {
                return null;
            }

            var theme = await config.GetAsync("theme").ConfigureAwait(false);
            if (string.IsNullOrEmpty(theme)) {
                return null;
            }

            // TASK416 — auto：终端背景探测结果优先（浅色 → light / 深色 → dark），未知时回退按小时（6-18 light）
            return theme == "auto"
                ? ThemeSelection.ResolveAutoName(DateTime.Now.Hour, terminalIsLight)
                : theme;
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            return null;
        }
    }

    /// <summary>加载 vim 编辑模式开关（B类 editorMode 键接线 — theme 先例同模式）：
    /// settings.current.editorMode 经 IConfigurationService 读取 → EditorModeResolver 判定
    ///（settings="vim" 或 JCC_TUI_VIM 灰度 OR 语义）；读取失败 false（默认关，对齐 TS 'normal'）。</summary>
    private static async Task<bool> LoadVimModeAsync(IServiceProvider services) {
        try {
            var config = services.GetService<IConfigurationService>();
            if (config is null) {
                return EditorModeResolver.ResolveVimMode(null, Environment.GetEnvironmentVariable(EditorModeResolver.VimEnvVar));
            }

            var editorMode = await config.GetAsync("editorMode").ConfigureAwait(false);
            return EditorModeResolver.ResolveVimMode(editorMode, Environment.GetEnvironmentVariable(EditorModeResolver.VimEnvVar));
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            return false;
        }
    }

    /// <summary>加载 statusline 模板（statusline 键激活 — theme 先例同模式）：
    /// statusline.enabled=true 且 statusline.format 非空 → 返回模板；否则 null（未启用零行为变化）。</summary>
    private static async Task<string?> LoadStatusLineTemplateAsync(IServiceProvider services) {
        try {
            var config = services.GetService<IConfigurationService>();
            if (config is null) {
                return null;
            }

            var enabled = await config.GetAsync("statusline.enabled").ConfigureAwait(false);
            if (enabled != "true") {
                return null;
            }

            var format = await config.GetAsync("statusline.format").ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(format) ? null : format;
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            return null;
        }
    }

    /// <summary>通用单键读取（theme/vim/statusline/defaultShell 先例同模式）：
    /// 经 IConfigurationService 读取键值；服务缺失/读取失败返回 null。</summary>
    private static async Task<string?> LoadSettingAsync(IServiceProvider services, string key) {
        try {
            return services.GetService<IConfigurationService>() is { } config
                ? await config.GetAsync(key).ConfigureAwait(false)
                : null;
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            return null;
        }
    }

    /// <summary>加载 gitignore 过滤委托（respectGitignore 键激活 — settings.current.respectGitignore 默认 true）：
    /// 从 workspaceRoot/.gitignore 加载 GitignoreMatcher → 返回 IsIgnored 闭包；
    /// respectGitignore=false 或无 .gitignore 文件 → null（仅硬编码忽略目录生效零行为变化）。
    /// 单层 .gitignore（多层父目录链登记差异 — 对齐 SearchService.LoadGitignoreMatchers 的完整链后续批次）。</summary>
    private static async Task<Func<string, bool>?> LoadGitignorePredicateAsync(IServiceProvider services, string? workspaceRoot) {
        if (string.IsNullOrEmpty(workspaceRoot))
            return null;

        try {
            var respectRaw = await LoadSettingAsync(services, "respectGitignore").ConfigureAwait(false);
            var respect = respectRaw != "false"; // 默认 true（null/空/true/其他 → true，仅 "false" → false）
            if (!respect)
                return null;

            var gitignorePath = Path.Combine(workspaceRoot, ".gitignore");
            if (!File.Exists(gitignorePath))
                return null;

            var content = await File.ReadAllTextAsync(gitignorePath).ConfigureAwait(false);
            var matcher = GitignoreMatcher.Parse(content);
            return rel => matcher.IsIgnored(rel);
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            return null;
        }
    }

    /// <summary>解析 issue 引用短形态上下文（DSG043 尾批）— cwd 下 `git remote get-url origin`
    /// → GitHub owner/repo（ParseGitHub 纯函数）；git 缺失/无 origin/非 GitHub/进程失败 = null
    ///（短形态 #NNN 不展开，完整形态 owner/repo#NNN 不受影响）。5s 超时守卫防启动挂起。</summary>
    private static async Task<string?> ResolveIssueOwnerRepoAsync() {
        try {
            using var timeout = new CancellationTokenSource(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.CancelAfter2Ms"));
            using var process = new System.Diagnostics.Process();
            process.StartInfo = new System.Diagnostics.ProcessStartInfo {
                FileName = "git",
                Arguments = "remote get-url origin",
                WorkingDirectory = Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            if (!process.Start()) {
                return null;
            }

            var url = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return GitRemoteResolver.ParseGitHub(url.Trim());
        } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
            or IOException or OperationCanceledException) {
            // git 不存在/无 remote/超时 — null 降级（短形态不展开）
            return null;
        }
    }

    /// <summary>解析当前 git 分支（TASK418 statusline {branch}）— cwd 下 `git branch --show-current`；
    /// git 缺失/非仓库/超时/进程失败 = null（{branch} 渲染空串）；进程仅在装配期调用一次并缓存，
    /// 不阻塞渲染帧；超时守卫复用 issue remote 先例的 5s 参数键。</summary>
    private static async Task<string?> ResolveCurrentBranchAsync() {
        try {
            using var timeout = new CancellationTokenSource(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.CancelAfter2Ms"));
            using var process = new System.Diagnostics.Process();
            process.StartInfo = new System.Diagnostics.ProcessStartInfo {
                FileName = "git",
                Arguments = "branch --show-current",
                WorkingDirectory = Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            if (!process.Start()) {
                return null;
            }

            var branch = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(branch) ? null : branch.Trim();
        } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
            or IOException or OperationCanceledException) {
            // git 不存在/非仓库/超时 — null 降级（{branch} 空串）
            return null;
        }
    }

    /// <summary>持久化主题配置（S11 遗留#1 — /theme 合法切换后写回引擎 settings.json 的 theme 键，
    /// 下次启动 LoadThemeNameAsync 读回同一值形成闭环）。配置服务缺失/写盘失败静默
    ///（ReplShell 侧 PersistThemeAsync 已有同形态容错，此处兜底委托链路上其他 IO 异常）。</summary>
    private static async Task SaveThemeAsync(IServiceProvider services, string themeName) {
        try {
            var config = services.GetService<IConfigurationService>();
            if (config is null) {
                return;
            }

            await config.SetAsync("theme", themeName).ConfigureAwait(false);
        } catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
            // 写盘失败静默降级 — 会话级主题仍生效，下次启动回退原配置
        }
    }

    /// <summary>导出对话写盘（S12 四域接线 — ExportDialog File 目标宿主实现）：
    /// conversation-{yyyyMMdd-HHmmss}.md 写入当前目录（同刻冲突递增 -2/-3 后缀防覆盖 —
    /// 对话框模态串行无并发导出，存在性检查即足够）；返回写入文件名（ReplShell 通知反馈
    /// 含文件名），写盘异常向上传播（ReplShell 侧容错降级错误反馈）。</summary>
    private static async Task<string?> SaveConversationExportAsync(string exportText) {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var fileName = $"conversation-{stamp}.md";
        var suffix = 1;
        while (File.Exists(fileName)) {
            suffix++;
            fileName = $"conversation-{stamp}-{suffix}.md";
        }

        await File.WriteAllTextAsync(fileName, exportText).ConfigureAwait(false);
        return fileName;
    }

    /// <summary>采样真实 Windows 终端的输入事件，不启动引擎或发送模型请求。</summary>
    public static Task<int> RunTerminalInputProbeAsync() => TerminalInputProbe.RunAsync();

    /// <summary>输入泵探针（DSG042 P2 — 真实 stdin 路径实测）：管道喂 VT 字节流
    ///（printf '|' 形态 — 终端即往 stdin 写这些字节，管道字节流与终端形态一致）→
    /// RawStdinPump 读线程全链（UTF-8 增量解码/前缀攒齐/paste 整块/修饰组合）→ 键位全表逐位断言。
    /// stdin 经管道输入（探针通道 — 不经交互模式重定向守卫）；EOF 后读线程退出收敛。</summary>
    public static async Task<int> RunSelftestInputAsync() {
        using var pump = new RawStdinPump();
        var keys = new List<KeyPress>();
        var timeoutAt = Environment.TickCount64 + 5000;
        // 收敛 = 读线程退出（stdin EOF — 半截序列残留 pending 属解析器正确语义不产出，不阻塞收敛）
        while (pump.IsReaderAlive) {
            if (Environment.TickCount64 > timeoutAt) {
                Console.Error.WriteLine($"INPUT SELFTEST FAIL — 收敛超时：已收 {keys.Count} 键，pending {pump.PendingCount} 字符");
                return 1;
            }

            pump.Drain(keys.Add);
            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("NativeTuiHostProgram.Delay4Ms")).ConfigureAwait(false);
        }

        pump.Drain(keys.Add);

        var failures = new List<string>();
        AssertInputKey(keys, 0, k => k.Kind == KeyKind.Char && k.Input == "a", "字符键 a", failures);
        AssertInputKey(keys, 1, k => k.Kind == KeyKind.Char && k.Input == "b", "字符键 b", failures);
        AssertInputKey(keys, 2, k => k.Ctrl && k.Input == "u", "Ctrl+U（0x15）", failures);
        AssertInputKey(keys, 3, k => k.Kind == KeyKind.LeftArrow, "方向键 ESC[D → LeftArrow", failures);
        AssertInputKey(keys, 4, k => k is { Kind: KeyKind.LeftArrow, Ctrl: true }, "修饰组合 ESC[1;5D → Ctrl+LeftArrow（ReadKey 通道不可得形态）", failures);
        AssertInputKey(keys, 5, k => k.Kind == KeyKind.Paste && k.Input == "中文粘贴内容", "bracketed paste 整块（UTF-8 多字节）", failures);
        AssertInputKey(keys, 6, k => k.Ctrl && k.Input == "_", "undo 键 0x1F → Ctrl+_", failures);
        AssertInputKey(keys, 7, k => k.Kind == KeyKind.Char && k.Input == "你", "中文字符键（多字节解码）", failures);
        AssertInputKey(keys, 8, k => k.Kind == KeyKind.Return, "回车 CR", failures);
        if (keys.Count != 9) {
            failures.Add($"键总数：期望 9 实际 {keys.Count}（多余键：{string.Join("、", keys.Skip(9).Select(k => $"{k.Kind}:{k.Input}"))}）");
        }

        if (failures.Count > 0) {
            Console.Error.WriteLine("INPUT SELFTEST FAIL：");
            foreach (var failure in failures) {
                Console.Error.WriteLine($"  ✖ {failure}");
            }

            return 1;
        }

        Console.WriteLine("INPUT SELFTEST OK — stdin 原始流 VT 全链（解码/前缀攒齐/paste 整块/修饰组合）全部通过");
        return 0;
    }

    /// <summary>单键断言辅助（越界/不匹配记失败带索引诊断）。</summary>
    private static void AssertInputKey(List<KeyPress> keys, int index, Func<KeyPress, bool> predicate, string label, List<string> failures) {
        if (index >= keys.Count) {
            failures.Add($"{label}：越界（仅收 {keys.Count} 键）");
            return;
        }

        if (!predicate(keys[index])) {
            var k = keys[index];
            failures.Add($"{label}：实际 {k.Kind}:{(k.Input ?? string.Empty)}{(k.Ctrl ? " Ctrl" : string.Empty)}{(k.Meta ? " Meta" : string.Empty)}");
        }
    }

    /// <summary>非交互冒烟（ADR 0080 真实组装非 mock）— 真实引擎会话组装 + session_info 握手断言 +
    /// 权限模式真实回执（PermissionChecker 安全闸链路）+ 无效模式 Error 诱导；不提交回合（不调 LLM）。</summary>
    public static async Task<int> RunSelftestAsync() {
        using var logLevelScope = EnvVarScope.Set("JCC_LOG_LEVEL", "Error");
        TestEnvironmentDetector.ForceNonInteractive = true;
        await using var session = await EngineSession.CreateAsync().ConfigureAwait(false);

        var failures = new List<string>();
        var events = session.Client.DrainEvents();
        AssertEvent(events, e => e is BridgeEvent.SessionInfo { Version.Length: > 0, PermissionMode.Length: > 0, Cwd.Length: > 0 }, "session_info 握手（版本/权限模式/cwd）", failures);

        session.Client.SetPermissionMode("plan");
        events = session.Client.DrainEvents();
        AssertEvent(events, e => e is BridgeEvent.PermissionModeChanged { Mode: "plan" }, "权限模式切换回执 plan（真实 PermissionChecker）", failures);

        session.Client.SetPermissionMode("no-such-mode");
        events = session.Client.DrainEvents();
        AssertEvent(events, e => e is BridgeEvent.Error err && err.Message.Contains("plan"), "无效模式 Error 诱导（含合法值提示）", failures);

        // M7-6 — 模型选择器后端获取链路：引擎 DI 必须可解析 IModelCatalog（GUI 会话模块链注册验证）
        var catalog = session.Services.GetService<IModelCatalog>();
        if (catalog is null)
            failures.Add("IModelCatalog 未在引擎 DI 注册（模型选择器将降级单条项）");
        else
            AssertModelItems(ModelPickerAssembly.LoadItems(session.Services), failures);

        // DSG041 集成验收第②项 — 子代理事件链冒烟（真实 spawn 路径；MockServer 未构建时跳过非失败）
        var subagentResult = await SubagentSelftest.RunAsync().ConfigureAwait(false);
        switch (subagentResult.Status) {
            case SubagentSelftest.Result.Failed:
                failures.AddRange(subagentResult.Failures);
                break;
            case SubagentSelftest.Result.Skipped:
                Console.WriteLine("SKIP: " + subagentResult.Failures[0]);
                break;
        }

        if (failures.Count > 0) {
            foreach (var failure in failures)
                Console.Error.WriteLine("FAIL: " + failure);
            return 1;
        }

        Console.WriteLine("HOST SELFTEST OK — 引擎进程内组装 + session_info 握手 + 权限模式真实回执 全部通过");
        return 0;
    }

    /// <summary>断言事件序列存在满足谓词的事件（失败记录收到的类型清单，便于定位）。</summary>
    private static void AssertEvent(IReadOnlyList<BridgeEvent> events, Func<BridgeEvent, bool> predicate, string what, List<string> failures) {
        if (!events.Any(predicate))
            failures.Add($"断言失败: {what}（收到：{string.Join(", ", events.Select(e => e.GetType().Name))}）");
    }

    /// <summary>断言模型选择器清单有效（M7-6 — 非空 + 含当前模型标记 + 显示名非空）。</summary>
    private static void AssertModelItems(IReadOnlyList<ModelPickerItem> items, List<string> failures) {
        if (items.Count == 0)
            failures.Add("模型清单为空（GetModelsForProvider 返回空且降级项未生效）");
        else if (items.All(m => !m.IsCurrent))
            failures.Add($"模型清单无当前模型标记（{items.Count} 项，EnsureCurrentModelInList 语义失效）");
        if (items.Any(m => string.IsNullOrWhiteSpace(m.DisplayName)))
            failures.Add("模型清单存在空 DisplayName");
    }

    /// <summary>TASK065 F7 — 无参选择器拦截命令的参数提示对齐：/model 无参被下方 CommandPickerEngine
    /// 拦截走选择器模态，静态 ArgumentHint "[model-id|default|info]" 诱导用户走带参路径与拦截行为失配 →
    /// 装配 commands 清单时改写为无参选择器诱导（与拦截声明同点维护；GUI 宿主不拦截 /model，
    /// 其 hint 保持引擎真值不受影响）。record with 纯投影 — 源清单不可变。internal — 装配策略测试面。
    /// TASK214 — modelArguments 非空时同时注入参数值域（引擎目录实时模型 ID + default/info）：
    /// 有真实值清单时参数模式列出可选模型 ID（ArgumentValues 优先于 ArgumentHint），
    /// 缺省保持原 hint 提示（目录缺失不伪装成「无可选值」）。
    /// TASK407 — completion 非空时补充动态/二级参数值域（模型动词与 set 后模型名、advisor 模型名、
    /// mcp 服务器名/events 子动作、plugin 插件名、config 配置键、effort xhigh 别名）。</summary>
    internal static IReadOnlyList<CommandSuggestion> ApplyPickerHints(
        IReadOnlyList<CommandSuggestion> commands, string[]? modelArguments = null,
        ArgumentCompletionValues? completion = null) =>
        ArgumentCompletionAssembly.ApplyCommands(commands, modelArguments, completion);
}
