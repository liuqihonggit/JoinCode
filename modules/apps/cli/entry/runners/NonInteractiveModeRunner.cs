namespace JoinCode.Entry;


internal static class NonInteractiveModeRunner {
    /// <summary>
    /// 排空预算环境变量 — 0 表示不等待（立即取消在途工作）。
    /// </summary>
    private const string DrainBudgetEnvVar = "JCC_BACKGROUND_DRAIN_MS";

    /// <summary>
    /// 退出前排空「回合结束后才开始干活」的后台工作（TASK159）。
    /// <para>
    /// 为什么必须在退出前等：回合钩子的契约是「别拖慢回合」，实现类因此只投递不等待（dream 的
    /// 自动整合就是这样）。基准跑在 Node 上时这不是问题 —— 有 pending 的 socket 时 event loop
    /// 不会退出，进程自然会等 HTTP 请求回来。.NET 没有这个性质：<c>-p</c> 回合返回即退出，
    /// 整合刚发起的请求被掐断，而它占住的锁还留着「刚占住」的时刻戳。
    /// </para>
    /// <para>
    /// 预算默认 30 秒（<c>JCC_BACKGROUND_DRAIN_MS</c> 可覆盖）：真实整合要跑几分钟，让
    /// <c>jcc -p hi</c> 变成几分钟是不可接受的产品行为。等不到就取消 —— 实现类负责回滚锁，
    /// 语义是「这次不算，下次再来」，不会让时间门被假值挡住。
    /// </para>
    /// </summary>
    /// <param name="sp">宿主服务提供者。</param>
    internal static async Task DrainBackgroundWorkAsync(IServiceProvider sp) {
        var works = sp.GetServices<Core.Query.StopHooks.IStopHookBackgroundWork>().ToList();
        if (works.Count == 0) return;

        var budgetMs = 30_000;
        var raw = Environment.GetEnvironmentVariable(DrainBudgetEnvVar);
        if (int.TryParse(raw, out var parsed) && parsed >= 0) budgetMs = parsed;

        var budget = TimeSpan.FromMilliseconds(budgetMs);
        Diag.WriteLine($"[RUN] drain background work: {works.Count} hook(s), budget={budgetMs}ms");
        foreach (var work in works) {
            try {
                await work.DrainAsync(budget).ConfigureAwait(false);
            } catch (Exception ex) {
                // 退出路径：一个后台工作收不干净不该改变退出码，也不该拦住其它工作。
                Diag.WriteLine($"[RUN] drain failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    internal static async Task<int> RunAsync(WorkflowConfig config, CommandLineOptions options, IHost host) {
        Cli.TerminalHelper.Init();
        Diag.WriteLine("[RUN] NonInteractiveModeRunner entry");
        var context = CreateStartupContext(config, options, host);
        ConfigureStructuredOutput(options, context);

        var sp = host.Services;

        // 控制台 Ctrl+C / Ctrl+Break 必须接到回合令牌上：此前 -p 路径没有任何 CancelKeyPress 处理器，
        // 信号只能等运行时默认处理 —— 真机实测流式回合中途按 Ctrl+Break，进程拖 24 秒才以
        // STATUS_CONTROL_C_EXIT 终止，回合一律被硬杀。接上之后取消走正常收尾路径，以 130 退出。
        using var cancelScope = new ConsoleCancelScope(CancellationToken.None);
        var consoleCt = cancelScope.Token;

        // TASK138 — SDK 流式输入：stdin 每行一条 user 消息 = 一次查询，初始化只跑一次，回合循环复用会话
        if (options.IsStreamJsonInputMode) {
            Diag.WriteLine("[RUN] stream-json input mode enabled (--input-format stream-json)");
            var streamExit = await RunStreamJsonInputAsync(context, sp, consoleCt).ConfigureAwait(false);
            Cli.TerminalHelper.SuppressStdout = false; // 恢复 stdout（测试可重入）
            return streamExit;
        }

        var pipeline = new PipelineBuilder<StartupContext>()
            .Use(sp.GetRequiredService<StartupLoggingMiddleware>())
            .Use(sp.GetRequiredService<NonInteractiveApiKeyCheckStep>())
            .Use(sp.GetRequiredService<DebugDumpPromptStep>())
            .Use(sp.GetRequiredService<SessionInitStep>())
            .Use(sp.GetRequiredService<SessionResumeStep>())
            .Use(sp.GetRequiredService<SystemPromptApplyStep>())
            .Use(sp.GetRequiredService<InitDebugDumpStep>())
            .Use(sp.GetRequiredService<NonInteractivePromptStep>())
            .Use(sp.GetRequiredService<NonInteractiveExecuteStep>())
            .Use(sp.GetRequiredService<NonInteractiveExitCleanupStep>())
            .OnError(OnPipelineError)
            .Build();

        Diag.WriteLine("[RUN] pipeline built, executing...");
        await pipeline.ExecuteAsync(context, consoleCt).ConfigureAwait(false);
        // 引擎可能把取消吞成「正常结束」（见 RunStreamJsonInputAsync 的同款说明）：
        // 只要控制台取消已触发，就不能让截断的结果以 0 退出。
        if (consoleCt.IsCancellationRequested && context.ExitCode == 0)
            MarkInterrupted(context, "控制台 Ctrl+C");
        Diag.WriteLine($"[RUN] pipeline done, exitCode={context.ExitCode}");

        WriteFinalOutput(options, context);

        Cli.TerminalHelper.SuppressStdout = false; // 恢复 stdout（测试可重入）
        return context.ExitCode;
    }

    private static StartupContext CreateStartupContext(WorkflowConfig config, CommandLineOptions options, IHost host) =>
        new() {
            Config = config,
            Options = options,
            Host = host,
            FileSystem = IO.FileSystem.FileSystemFactory.Create(),
            IsNonInteractive = true
        };

    private static void ConfigureStructuredOutput(CommandLineOptions options, StartupContext context) {
        // 结构化输出模式: JSON/NDJSON 非交互模式下抑制 stdout 信息输出
        if (!options.IsStructuredOutputMode) return;

        if (options.IsJsonMode) {
            var jsonContext = Cli.Output.CliOutputJsonContext.Default;
            context.OutputContract = new Cli.Output.CliOutputContract(jsonMode: true, jsonContext: jsonContext);
            Diag.WriteLine("[RUN] JSON output mode enabled (--json or --format json)");
        } else if (options.IsNdjsonMode) {
            Diag.WriteLine("[RUN] NDJSON stream mode enabled (--format ndjson / --output-format stream-json)");
        }
        Cli.TerminalHelper.SuppressStdout = true; // Bug 12: 抑制 stdout 信息输出，确保只有结构化输出
    }

    private static void WriteFinalOutput(CommandLineOptions options, StartupContext context) {
        // JSON 模式: 输出统一结果信封 — 同时包含 data 和 error（Bug 16: 统一 JSON 信封返回格式）
        if (options.IsJsonMode && context.OutputContract is not null) {
            var result = new Cli.Output.CliNonInteractiveResult(context.ExitCode, context.FullResponse ?? string.Empty);
            var ok = context.ExitCode == 0;
            var error = ok ? null : (context.StructuredError ?? ((ExitCode)context.ExitCode).ToStructuredError());
            context.OutputContract.WriteResult(result, ok, error, new Cli.Output.CliOutputMeta {
                DurationMs = context.ElapsedMs,
            });
        } else if (options.IsNdjsonMode) {
            // NDJSON 模式: 事件已由 CliEventConsumer 流式输出，此处输出最终 result 消息（对齐基准 SDK result message）
            WriteResultMessage(context);
        }
    }

    /// <summary>
    /// SDK 流式输入主循环（TASK138，<c>--input-format stream-json</c>）：
    /// 启动管道（日志/API Key/会话初始化/会话恢复/系统提示词）只跑一次，之后 stdin 每行 user 消息驱动一次
    /// <see cref="NonInteractiveExecuteStep"/>，每回合结束输出一条 <c>result</c>（带 query_id）；
    /// EOF 或取消即收尾。单回合失败不终止进程（SDK 侧按 result.is_error 判定），
    /// 进程退出码 = 至少有一回合成功则 0，否则最后一回合的退出码。
    /// </summary>
    private static async Task<int> RunStreamJsonInputAsync(StartupContext context, IServiceProvider sp, CancellationToken ct) {
        var initPipeline = new PipelineBuilder<StartupContext>()
            .Use(sp.GetRequiredService<StartupLoggingMiddleware>())
            .Use(sp.GetRequiredService<NonInteractiveApiKeyCheckStep>())
            .Use(sp.GetRequiredService<DebugDumpPromptStep>())
            .Use(sp.GetRequiredService<SessionInitStep>())
            .Use(sp.GetRequiredService<SessionResumeStep>())
            .Use(sp.GetRequiredService<SystemPromptApplyStep>())
            .Use(sp.GetRequiredService<InitDebugDumpStep>())
            .OnError(OnPipelineError)
            .Build();
        var turnPipeline = new PipelineBuilder<StartupContext>()
            .Use(sp.GetRequiredService<NonInteractiveExecuteStep>())
            .OnError(OnPipelineError)
            .Build();
        var cleanupPipeline = new PipelineBuilder<StartupContext>()
            .Use(sp.GetRequiredService<NonInteractiveExitCleanupStep>())
            .OnError(OnPipelineError)
            .Build();

        await initPipeline.ExecuteAsync(context, ct).ConfigureAwait(false);
        if (context.ExitCode != 0) {
            // 初始化失败（缺 API Key / 会话建不起来）→ 与单发模式同样直接退出，不进回合循环
            Diag.WriteLine($"[RUN] stream-json init failed, exitCode={context.ExitCode}");
            WriteResultMessage(context);
            return context.ExitCode;
        }

        using var stdin = new StreamReader(Console.OpenStandardInput(), System.Text.Encoding.UTF8);
        using var turnCancellation = new TurnCancellation();
        // TASK143：权限模式应用器 — 与 bridge_serve 共用同一份解析/应用/失败文案。
        // 解析失败（引擎未注册 IPermissionChecker）时为 null，控制行会回 error 而不是静默成功。
        var permissionModeApplier = PermissionModeApplierFactory.Create(
            await PermissionModeApplierFactory.ResolveAsync(sp).ConfigureAwait(false));
        // TASK148 Phase 1：控制行统一走控制面 —— subtype 分派、缺字段判定、未实现拒绝、
        // 「必须回包」兜底都在 SdkControlPlane 内，读循环只负责取消在途回合与写出。
        // TASK150：set_model 与 /model 共用同一条写回通道（FastModeService.SetPrimaryModel
        // 原地改内核持有的 ProviderConfig.ModelId），所以下一轮请求直接生效。
        var controlPlane = Cli.Output.SdkControlPlane.CreateDefault(
            permissionModeApplier is null ? null : mode => permissionModeApplier(mode)?.ToValue(),
            Cli.Output.SdkModelSwitchApplier.Create(sp));
        // 有界邮箱：SDK 客户端连发多条时背压到 stdin 读取，避免无限堆积（S5 门禁亦禁止 unbounded）。
        var lines = System.Threading.Channels.Channel.CreateBounded<Cli.Output.SdkStreamInputLine>(
            new System.Threading.Channels.BoundedChannelOptions(256) {
                SingleReader = true,
                SingleWriter = true,
                FullMode = System.Threading.Channels.BoundedChannelFullMode.Wait,
            });

        // TASK142-B：stdin 读取必须独立于回合执行 —— 否则 interrupt 要等当前回合跑完才被读到，
        // "打断在途查询"就成了空话。控制行在生产端直接取消当前 CTS 并回 control_response；
        // 用户行入 Channel，由消费端逐回合串行执行（SDK 的 batch 语义不在此引入并发）。
        var readerTask = Task.Run(async () => {
            try {
                while (!ct.IsCancellationRequested) {
                    var line = await stdin.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null)
                        break;

                    var parsed = Cli.Output.SdkStreamInputParser.Interpret(line);
                    // 控制行：一次分发决定「取消 / 诊断 / 应答」三种副作用，应答必定写出
                    // （outcome.Response 为 required，协议不变量由类型兜住）。
                    if (parsed.Control is { } control) {
                        var outcome = controlPlane.Dispatch(control);
                        if (outcome.CancelActiveTurn)
                            turnCancellation.CancelActive();
                        if (outcome.Diagnostic is { } rejection)
                            Console.Error.WriteLine($"[INPUT] {rejection}");
                        WriteControlResponse(outcome.Response);
                        Diag.WriteLine(
                            $"[RUN] control {control.Subtype} -> {outcome.Response.Response.Subtype} ({control.RequestId})");
                        continue;
                    }
                    if (parsed.Diagnostic is { } diagnostic) {
                        // 诊断走 stderr：stdout 是纯协议流
                        Console.Error.WriteLine(diagnostic);
                        continue;
                    }
                    if (parsed.Text is null)
                        continue;
                    await lines.Writer.WriteAsync(parsed, ct).ConfigureAwait(false);
                }
            } catch (OperationCanceledException) {
                // 正常收尾
            } finally {
                lines.Writer.TryComplete();
            }
        }, ct);

        var sawSuccess = false;
        var lastExit = 0;
        await foreach (var parsed in lines.Reader.ReadAllAsync(ct).ConfigureAwait(false)) {
            if (parsed.Text is not { } text)
                continue;

            // TASK142-A：bridge 父进程靠 stdout 的 type=user 行派生会话标题（OnFirstUserMessage）。
            // 回显必须是「真人消息」形状 —— 不能带 isReplay（基准侧 extractUserMessageText 会跳过它）。
            if (context.Options.ReplayUserMessages)
                WriteReplayUserMessage(context, text);

            ResetTurnState(context, text);
            using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            turnCancellation.SetActive(turnCts);
            Diag.WriteLine("[RUN] stream-json turn start");
            try {
                await turnPipeline.ExecuteAsync(context, turnCts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (turnCts.IsCancellationRequested) {
                MarkInterrupted(context);
            } finally {
                turnCancellation.ClearActive(turnCts);
            }
            // 引擎把任务取消吞成「正常结束」（CliSession.StreamResponseAsync 的 WasCancelled 分支只记录不抛，
            // 单发模式 Ctrl+C 不该算错误），所以只有 CTS 能证明本回合其实被打断。
            // 不补这一步，SDK 客户端会把截断结果当成功 —— 真机实测：30 个 chunk 只发 2 个就断开，
            // result 却是 success / is_error=false，客户端无法归因。
            if (turnCts.IsCancellationRequested)
                MarkInterrupted(context);

            WriteResultMessage(context);
            lastExit = context.ExitCode;
            sawSuccess |= context.ExitCode == 0;
        }

        await readerTask.ConfigureAwait(false);
        await cleanupPipeline.ExecuteAsync(context, ct).ConfigureAwait(false);
        Diag.WriteLine($"[RUN] stream-json loop done, sawSuccess={sawSuccess}, lastExit={lastExit}");
        // 控制台取消打断的是整个进程：此时不再适用「至少一回合成功则 0」，以被打断回合的结果退出。
        if (ct.IsCancellationRequested && !sawSuccess && lastExit == 0) return (int)ExitCode.Interrupted;
        return sawSuccess ? 0 : lastExit;
    }

    /// <summary>
    /// 回显一条真实用户消息到 stdout（TASK142-A，<c>--replay-user-messages</c>）。
    /// <para>形状固定为 <c>type=user, message.role=user, message.content=[{type:"text",text:…}]</c>，
    /// 不写 <c>isReplay</c> —— bridge 父进程的 <c>ExtractUserMessageText</c> 与基准侧一致，
    /// 遇到 isReplay / isSynthetic / parent_tool_use_id 会判定为「不是真人输入」而跳过。</para>
    /// </summary>
    /// <param name="context">启动上下文（取 session_id）</param>
    /// <param name="text">本回合用户文本</param>
    private static void WriteReplayUserMessage(StartupContext context, string text) {
        var echo = Cli.Output.SdkUserMessage.Create(
            new Cli.Output.SdkMessageBody {
                Role = "user",
                Content = [new Cli.Output.SdkTextBlock { Text = text }],
            },
            context.SessionId);
        Console.WriteLine(RelaxedJsonSerializer.Serialize(echo, Cli.Output.CliOutputJsonContext.Default));
    }

    /// <summary>回合间复位启动上下文（TASK138）— 每回合独立的输入、耗时、用量、错误与查询身份。</summary>
    /// <param name="context">启动上下文（会话与配置跨回合保留）。</param>
    /// <param name="prompt">本回合用户输入。</param>
    private static void ResetTurnState(StartupContext context, string prompt) {
        context.NonInteractivePrompt = prompt;
        context.ExitCode = 0;
        context.StructuredError = null;
        context.FullResponse = null;
        context.ElapsedMs = null;
        context.ApiDurationMs = 0;
        context.NumTurns = 0;
        context.TotalCostUsd = 0;
        context.StopReason = null;
        context.StructuredOutput = null;
        context.Usage = null;
        context.QueryId = null;
        context.PermissionDenials.Clear();
    }

    /// <summary>
    /// 输出 NDJSON 结果消息（对齐基准 SDK result message）— 单发与流式输入共用；
    /// TASK137 — 带 <c>query_id</c>（失败路径同样有，查询身份在回合开始即生成）。
    /// </summary>
    private static void WriteResultMessage(StartupContext context) {
        var ok = context.ExitCode == 0;
        var resultMessage = Cli.Output.SdkResultMessage.Create(context.SessionId) with {
            QueryId = context.QueryId,
            Subtype = ok ? "success" : "error_during_execution",
            DurationMs = context.ElapsedMs ?? 0,
            DurationApiMs = context.ApiDurationMs,
            IsError = !ok,
            Result = ok ? (context.FullResponse ?? string.Empty) : null,
            NumTurns = context.NumTurns,
            TotalCostUsd = context.TotalCostUsd,
            StopReason = context.StopReason,
            StructuredOutput = ok ? context.StructuredOutput : null,
            Usage = context.Usage,
            ModelUsage = BuildModelUsage(context),
            PermissionDenials = context.PermissionDenials,
            Errors = ok ? [] : [context.StructuredError?.Message ?? $"Exit code {context.ExitCode}"],
        };
        var json = RelaxedJsonSerializer.Serialize(resultMessage, Cli.Output.CliOutputJsonContext.Default);
        Console.WriteLine(json);
    }

    /// <summary>管道异常兜底 — 翻译为结构化错误并落退出码（单发与流式输入共用同一策略）。</summary>
    private static void OnPipelineError(StartupContext ctx, Exception ex) {
        Diag.WriteLine($"[RUN] OnError: {ex.GetType().Name}: {ex.Message}");
        ctx.StructuredError = new Cli.Output.CliStructuredError(
            "RUNTIME_ERROR", ex.Message,
            hint: "请检查错误日志获取详细信息",
            retryable: false);
        ctx.ExitCode = (int)ExitCode.GeneralError;
    }

    /// <summary>
    /// 标记本回合被 SDK interrupt 打断（TASK148 真机补）— 幂等：catch 路径与「取消被引擎吞掉」路径都会调用。
    /// <para>退出码用 <see cref="ExitCode.Interrupted"/>（130）而不是 GeneralError：
    /// 中断不是失败，客户端/脚本可据此区分「被打断」与「跑错了」。</para>
    /// </summary>
    /// <param name="context">启动上下文</param>
    /// <param name="cause">中断来源文案（SDK interrupt 或控制台 Ctrl+C）</param>
    private static void MarkInterrupted(StartupContext context, string cause = "SDK control_request/interrupt") {
        context.StructuredError = new Cli.Output.CliStructuredError(
            "INTERRUPTED", $"查询已被 {cause} 取消",
            hint: "确认取消后可用 type=user 提交下一回合", retryable: true);
        context.ExitCode = (int)ExitCode.Interrupted;
    }

    /// <summary>写一条控制应答（单次写 + LF，stdout 为纯协议流）。</summary>
    /// <param name="response">应答消息</param>
    private static void WriteControlResponse(Cli.Output.SdkStreamControlResponse response) {
        Console.WriteLine(RelaxedJsonSerializer.Serialize(response, Cli.Output.CliOutputJsonContext.Default));
    }

    /// <summary>
    /// 在途回合的取消句柄（TASK142-B）— 生产端（stdin 读循环）调 <see cref="CancelActive"/>，
    /// 消费端（回合循环）在回合开始/结束时登记与清除；用锁保护引用交接，避免 CTS 被释放时的竞态。
    /// </summary>
    internal sealed class TurnCancellation : IDisposable {
        /// <summary>不可变快照 — 一次 CAS 换整个句柄，锁内状态为零。</summary>
        private sealed record ActiveTurn(CancellationTokenSource Cts);

        private ActiveTurn? _active;
        private int _disposed;

        /// <summary>登记当前回合的 CTS。</summary>
        /// <param name="cts">回合 CTS</param>
        public void SetActive(CancellationTokenSource cts) {
            if (Volatile.Read(ref _disposed) != 0) {
                cts.Dispose();
                return;
            }
            Interlocked.Exchange(ref _active, new ActiveTurn(cts));
        }

        /// <summary>回合结束，仅当仍是同一个 CTS 才清除（避免清掉下一回合）。</summary>
        /// <param name="cts">回合 CTS</param>
        public void ClearActive(CancellationTokenSource cts) {
            var current = Volatile.Read(ref _active);
            if (current is not null && ReferenceEquals(current.Cts, cts))
                Interlocked.CompareExchange(ref _active, null, current);
        }

        /// <summary>取消当前回合；命中已收尾的 CTS 时记诊断后忽略。</summary>
        public void CancelActive() {
            try {
                Volatile.Read(ref _active)?.Cts.Cancel();
            } catch (ObjectDisposedException) {
                Diag.WriteLine("[RUN] interrupt 命中已收尾的回合 CTS，忽略");
            }
        }

        /// <summary>幂等释放仍登记的 CTS。</summary>
        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            Interlocked.Exchange(ref _active, null)?.Cts.Dispose();
        }
    }

    /// <summary>从 Usage + TotalCostUsd 构造按模型分组的用量字典</summary>
    private static System.Collections.Generic.Dictionary<string, Cli.Output.SdkModelUsage> BuildModelUsage(StartupContext context) {
        var modelId = context.Config.Provider.ModelId;
        if (string.IsNullOrEmpty(modelId) || context.Usage is null)
            return new();
        return new() {
            [modelId] = new Cli.Output.SdkModelUsage {
                InputTokens = context.Usage.InputTokens,
                OutputTokens = context.Usage.OutputTokens,
                CacheReadInputTokens = context.Usage.CacheReadInputTokens ?? 0,
                CacheCreationInputTokens = context.Usage.CacheCreationInputTokens ?? 0,
                CostUSD = context.TotalCostUsd,
            }
        };
    }
}
