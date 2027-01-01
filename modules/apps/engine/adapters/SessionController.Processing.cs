namespace JoinCode.Adapters;

public sealed partial class SessionController {
    /// <summary>缺省上下文窗口兜底（对齐 ChatContextManager.DefaultContextWindowResolver 的 200K）。</summary>
    private static readonly int DefaultContextWindowTokens = FeatureFlagCatalog.GetInt("SessionController.Processing.DefaultContextWindowTokens"); // yaml默认 200_000

    /// <summary>
    /// 回合耗时显示判定 — WorkflowConfig.ShowTurnDuration（对齐 TS 默认 true）；
    /// sp 不可用或未注册 WorkflowConfig 时默认 true，debuglog 开启时强制显示。
    /// </summary>
    private bool ShouldShowTurnDuration() =>
        _deps.ServiceProvider?.GetService<WorkflowConfig>()?.ShowTurnDuration ?? true;

    /// <summary>
    /// 发射上下文余量事件（M8-7 — Done 权威 usage 快照口径）：PromptTokens 即当前上下文窗口占用；
    /// 窗口优先 IContextWindowResolver（不可达兜底 200K），percentLeft 走 ICompactService.CalculateWarningState
    /// 权威阈值算法（不可达时朴素窗口百分比兜底）→ _deps.Consumer.OnContextUsage。
    /// usage 为 null 或 PromptTokens=0（mock/无计量路径）不发射，防消费侧噪音。
    /// </summary>
    private void EmitContextUsage(TokenUsage? usage) {
        if (usage is not { PromptTokens: > 0 })
            return;

        var promptTokens = usage.PromptTokens;
        var contextWindowTokens = _deps.ServiceProvider?.GetService<IContextWindowResolver>()?.ResolveCurrentContextWindow()
            ?? DefaultContextWindowTokens;
        var percentLeft = _deps.ServiceProvider?.GetService<ICompactService>() is { } compact
            ? compact.CalculateWarningState(promptTokens, contextWindowTokens).PercentLeft
            : Math.Max(0, (int)Math.Round((contextWindowTokens - promptTokens) * 100.0 / contextWindowTokens));
        _deps.Consumer.OnContextUsage(promptTokens, contextWindowTokens, percentLeft);
    }

    /// <summary>
    /// 自动压缩判定与触发（TASK070 C4/DSG046 — AutoCompactService.ShouldAutoCompact 首个生产调用方）：
    /// usage 缺失 / ICompactService 不可达 / 阈值未达 三重门控静默跳过；命中后压缩后台异步执行
    /// （LLM 摘要含网络调用，不阻塞回合终态返回 — 对齐 DSG046"CompactAsync 异步防阻塞 idle"）。
    /// </summary>
    private void TryTriggerAutoCompact(TokenUsage? usage) {
        if (usage is not { PromptTokens: > 0 })
            return;

        var compact = _deps.ServiceProvider?.GetService<ICompactService>();
        if (compact is null)
            return;

        var contextWindowTokens = _deps.ServiceProvider?.GetService<IContextWindowResolver>()?.ResolveCurrentContextWindow()
            ?? DefaultContextWindowTokens;
        if (!compact.ShouldAutoCompact(usage.PromptTokens, contextWindowTokens))
            return;

        LastAutoCompactTask = RunAutoCompactAsync(usage.PromptTokens, contextWindowTokens);
    }

    /// <summary>
    /// DSG084 — 自动压缩优先尝试 MapReduce 折叠；未开启/影子/失败返回 false 交由原链路继续。
    /// </summary>
    private async Task<bool> TryRunMapFoldCompactAsync(int promptTokens, int contextWindowTokens) {
        if (!JccAiContextMapMode.MapFoldEnabled) return false;
        var services = _deps.ServiceProvider;
        if (services is null) return false;
        var mapFold = services.GetService<IContextMapFoldService>();
        if (mapFold is null) return false;
        var contextManager = services.GetService<IChatContextManager>();
        IReadOnlyList<ApiMessage> mapHistory = contextManager is not null
            ? await contextManager.GetMessageListAsync(CancellationToken.None).ConfigureAwait(false)
            : [];
        var outcome = await mapFold.ExecuteAsync(new ContextMapFoldRequest {
            SessionId = _sessionId,
            TriggerTokens = promptTokens,
            ContextWindowTokens = contextWindowTokens,
            Trigger = CompactTrigger.Auto,
            Messages = mapHistory,
        }, CancellationToken.None).ConfigureAwait(false);
        if (!outcome.WindowSwitched) return false;
        _deps.Consumer.OnCompactCompleted(outcome.MessagesRemoved, promptTokens, outcome.PostCompactTokens, isAuto: true);
        _deps.Consumer.OnStatus(null);
        services.GetService<ILogger<SessionController>>()?.LogInformation(
            "[SessionController] MapReduce 上下文折叠切窗完成: chunks={Chunks} 移出 {Removed} 条，保留 {Preserved} 条，{Original} → {Post} tokens，rootMapId={RootMapId}",
            outcome.ChunkCount, outcome.MessagesRemoved, outcome.MessagesPreserved, promptTokens, outcome.PostCompactTokens, outcome.RootMapId);
        return true;
    }

    /// <summary>
    /// DSG085 — 组合式持久化压缩：按生效策略解析预设链并执行持久化算子；未切窗/主机兜底返回 false 交由旧链路继续。
    /// </summary>
    private async Task<bool> TryRunComposableCompactAsync(int promptTokens, int contextWindowTokens) {
        var services = _deps.ServiceProvider;
        var orchestrator = services?.GetService<IComposableCompactionService>();
        if (services is null || orchestrator is null) return false;
        var strategy = JccCompactionMode.EffectiveStrategy;
        if (strategy == CompactionStrategy.ClaudeCode) return false;
        var contextManager = services.GetService<IChatContextManager>();
        if (contextManager is null) return false;
        var fullHistory = await GetCanonicalHistoryAsync(contextManager).ConfigureAwait(false);
        if (fullHistory.Count == 0) return false;
        var result = await orchestrator.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = strategy,
            SessionId = _sessionId,
            Messages = fullHistory,
            Trigger = CompactTrigger.Auto,
            TriggerTokens = promptTokens,
            ContextWindowTokens = contextWindowTokens,
        }, CancellationToken.None).ConfigureAwait(false);
        if (!result.State.WindowSwitched) return false;
        _deps.Consumer.OnCompactCompleted(result.State.MessagesRemoved, promptTokens, result.State.PostCompactTokens, isAuto: true);
        _deps.Consumer.OnStatus(null);
        services.GetService<ILogger<SessionController>>()?.LogInformation(
            "[SessionController] 组合式持久化压缩完成: plan={Plan} 移出 {Removed} 条，保留 {Preserved} 条，{Original} → {Post} tokens，rootMapId={RootMapId} handoffId={HandoffId}",
            result.PlanId, result.State.MessagesRemoved, result.State.MessagesPreserved, promptTokens,
            result.State.PostCompactTokens, result.State.RootMapId, result.State.HandoffId);
        return true;
    }

    /// <summary>旧 DI（未注册组合式服务）保留 DSG084/DSG082 路由，兼容既有测试与局部宿主。</summary>
    private async Task<bool> TryRunLegacyPersistedAsync(int promptTokens, int contextWindowTokens) {
        if (_deps.ServiceProvider?.GetService<IComposableCompactionService>() is not null) return false;
        if (await TryRunMapFoldCompactAsync(promptTokens, contextWindowTokens).ConfigureAwait(false)) return true;
        return await TryRunLegacyHandoffAsync(promptTokens, contextWindowTokens).ConfigureAwait(false);
    }

    private async Task<bool> TryRunLegacyHandoffAsync(int promptTokens, int contextWindowTokens) {
        var handoff = _deps.ServiceProvider?.GetService<IContextHandoffService>();
        if (handoff is null || JccContextHandoffMode.Mode == ContextHandoffMode.Legacy) return false;
        var contextManager = _deps.ServiceProvider?.GetService<IChatContextManager>();
        IReadOnlyList<ApiMessage> fullHistory = contextManager is not null
            ? await contextManager.GetMessageListAsync(CancellationToken.None).ConfigureAwait(false)
            : [];
        var outcome = await handoff.ExecuteAsync(new ContextHandoffRequest {
            SessionId = _sessionId,
            TriggerTokens = promptTokens,
            ContextWindowTokens = contextWindowTokens,
            Trigger = CompactTrigger.Auto,
            Messages = fullHistory,
        }, CancellationToken.None).ConfigureAwait(false);
        if (!outcome.WindowSwitched) return false;
        _deps.Consumer.OnCompactCompleted(outcome.MessagesRemoved, promptTokens, outcome.PostCompactTokens, isAuto: true);
        _deps.Consumer.OnStatus(null);
        _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogInformation(
            "[SessionController] 上下文交接切窗完成: 移出 {Removed} 条，保留 {Preserved} 条，{Original} → {Post} tokens，档案 {ArchiveId}",
            outcome.MessagesRemoved, outcome.MessagesPreserved, promptTokens, outcome.PostCompactTokens, outcome.ArchiveId);
        return true;
    }

    /// <summary>读取规范历史快照；旧实现/mock 不返回时回落模型视图，保持测试与兼容。</summary>
    private static async Task<IReadOnlyList<ApiMessage>> GetCanonicalHistoryAsync(IChatContextManager contextManager) {
        var canonical = await contextManager.GetCanonicalMessageListAsync(CancellationToken.None).ConfigureAwait(false);
        if (canonical is { Count: > 0 }) return canonical;
        var assembled = await contextManager.GetMessageListAsync(CancellationToken.None).ConfigureAwait(false);
        return assembled ?? [];
    }

    /// <summary>
    /// DSG084 — 回合结束后消费模型通过通用入口排队的 AI 斜杠命令（活会话 in-process 执行）。
    /// 工具调用栈内只入队不执行，避免清空历史拆散 tool-call/result 配对；失败只落台账不影响已成功回合。
    /// </summary>
    /// <returns>本回合是否实际执行过至少一条命令（用于跳过一次阈值自动压缩）。</returns>
    private async Task<bool> DrainPendingAiSlashAsync(SessionId sessionId, CancellationToken cancellationToken) {
        var services = _deps.ServiceProvider;
        if (services is null) return false;
        var queue = services.GetService<IAiSlashInvokeQueue>();
        if (queue is null || !JccAiContextMapMode.AiSlashEnabled) return false;
        var pending = await queue.DrainAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (pending.Count == 0) return false;

        var executed = false;
        foreach (var request in pending) {
            try {
                var input = string.IsNullOrWhiteSpace(request.Arguments)
                    ? "/" + request.Command
                    : "/" + request.Command + " " + request.Arguments;
                var result = await JoinCode.Cli.Commands.SlashCommandRunner.RunAsync(
                    input, services, eventConsumer: _deps.Consumer, cancellationToken: cancellationToken).ConfigureAwait(false);
                var success = result.Handled;
                if (success) executed = true;
                await queue.RecordOutcomeAsync(sessionId, request, success,
                    success ? null : result.Output, CancellationToken.None).ConfigureAwait(false);
            } catch (Exception ex) {
                await queue.RecordOutcomeAsync(sessionId, request, false,
                    ex.GetType().Name, CancellationToken.None).ConfigureAwait(false);
                services.GetService<ILogger<SessionController>>()?.LogWarning(ex, "[AI-SLASH] 执行排队斜杠命令失败");
            }
        }
        return executed;
    }

    /// <summary>
    /// 后台执行自动压缩 — 摘要生成（CompactPromptTemplate 结构化 9 段式，与 CompactCommand 手动路径同链）
    /// → CompactHistoryAsync 历史压实 → OnCompactCompleted(isAuto:true) 事件上屏；失败仅记日志（回合已成功，不回滚）。
    /// </summary>
    private async Task RunAutoCompactAsync(int promptTokens, int contextWindowTokens) {
        try {
            _deps.Consumer.OnStatus("compacting");
            var history = await _deps.ChatService.GetMessageListAsync(CancellationToken.None).ConfigureAwait(false);
            if (history.Count == 0) {
                _deps.Consumer.OnStatus(null);
                return;
            }

            // DSG085：组合式持久化管线优先（MapReduce/Handoff 共用预设算子链）；主机兜底/影子/失败继续旧链路。
            if (await TryRunComposableCompactAsync(promptTokens, contextWindowTokens).ConfigureAwait(false)) return;
            if (await TryRunLegacyPersistedAsync(promptTokens, contextWindowTokens).ConfigureAwait(false)) return;

            var compactPrompt = Core.Prompts.Templates.Memory.CompactPromptTemplate.GetCompactPrompt(customInstructions: null);
            var rawSummary = await _deps.ChatService.SendMessageAsync(compactPrompt, CancellationToken.None).ConfigureAwait(false);
            var summary = Core.Prompts.Templates.Memory.CompactPromptTemplate.FormatCompactSummary(rawSummary ?? "[无摘要]");
            var compressedTokens = summary.Length / 4;

            await _deps.ChatService.CompactHistoryAsync(summary, CancellationToken.None).ConfigureAwait(false);

            _deps.Consumer.OnCompactCompleted(history.Count, promptTokens, compressedTokens, isAuto: true);
            _deps.Consumer.OnStatus(null);
            _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogInformation(
                "[SessionController] 自动压缩完成: {Messages} 条消息, {Original} → {Compressed} tokens",
                history.Count, promptTokens, compressedTokens);
        } catch (Exception ex) {
            _deps.Consumer.OnStatus(null);
            _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogWarning(ex, "[SessionController] 自动压缩失败（回合产出不受影响）");
        }
    }

    /// <summary>
    /// 子代理活动事件前置分流（DSG041 批1 — AgentId 非 null 即子代理事件，路由到三子代理回调）：
    /// AgentStarted → OnSubagentStarted（身份三元组）、AgentFinished → OnSubagentFinished（成败）、
    /// 带 AgentId 的工具事件 → OnSubagentToolUse（工具名 + 摘要；tokenGain 批2 通道接通后填充）。
    /// 返回 true = 已消费（主 Switch 跳过）；false = 主对话事件走既有路径。
    /// </summary>
    private bool RouteSubagentEvent(ChatStreamEvent evt) {
        if (evt.AgentId is not { } agentId) {
            return false;
        }

        switch (evt.Type) {
            case ChatStreamEventType.AgentStarted:
                _deps.Consumer.OnSubagentStarted(
                    new AgentCoreIdentity(agentId, evt.AgentName, AgentRoleExtensions.FromValue(evt.AgentRole)),
                    evt.AgentDescription ?? string.Empty);
                return true;
            case ChatStreamEventType.AgentFinished:
                _deps.Consumer.OnSubagentFinished(agentId, isError: evt.AgentSuccess is not true, tokenTotal: evt.Usage?.TotalTokens ?? 0, usage: evt.Usage);
                return true;
            case ChatStreamEventType.ToolCallStart:
                _deps.Consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ToolArguments ?? string.Empty, tokenGain: 0);
                return true;
            case ChatStreamEventType.ToolCallEnd:
                _deps.Consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ToolResultText ?? string.Empty, tokenGain: 0);
                return true;
            case ChatStreamEventType.ToolProgress:
                _deps.Consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ProgressMessage ?? string.Empty, tokenGain: 0);
                return true;
            default:
                // 子代理的其他事件类型（Content/Thinking 等）暂不投影 — 消费面仅三回调
                return false;
        }
    }

    /// <summary>
    /// 主代理预处理结果 — 包含预处理结果和注入文本
    /// </summary>
    private sealed record MainAgentPreprocess(
        PreprocessResult? PreprocessResult,
        string? PromptInjection,
        string? ModalityInjection,
        bool Blocked = false);

    /// <summary>
    /// 主代理链的会话级 SessionStart hook — 每会话只执行一次（TASK130-A6）。
    /// </summary>
    /// <remarks>
    /// 先置位再执行：hook 跑的是外部命令，失败或取消都不重试，避免每回合重复产生副作用。
    /// </remarks>
    private async Task EnsureSessionStartHookAsync(SessionId sessionId, CancellationToken ct) {
        if (_deps.ServiceProvider is null) return;
        if (!_deps.SessionStartHookState.TryBegin(sessionId)) return;

        var manager = _deps.ServiceProvider.GetService<ISessionStartHookManager>();
        if (manager is null) return;

        var store = _deps.ServiceProvider.GetService<ISessionStartContextStore>();
        await SessionStartHookRunner.RunAsync(manager, store, sessionId, "tui", logger: null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 主代理路径预处理 — 对齐 PreChatMiddleware + ModalityValidationMiddleware：
    /// 文件上下文 + prompt injection + context 准备 + prompt 状态记录 + 模态验证
    /// </summary>
    private async Task<MainAgentPreprocess> PreProcessMainAgentAsync(string input, SessionId sessionId, CancellationToken ct) {
        if (_deps.ServiceProvider is null) return new MainAgentPreprocess(null, null, null);

        var fileContextService = _deps.ServiceProvider.GetService<IChatFileContextService>();
        fileContextService?.UpdateFileContext(input);

        var preprocessor = _deps.ServiceProvider.GetService<IChatPreprocessor>();
        PreprocessResult? preprocessResult = null;
        if (preprocessor is not null) {
            preprocessResult = await preprocessor.AnalyzeAndInjectAsync(input, ct).ConfigureAwait(false);
            await preprocessor.PrepareContextAsync(input, false, ct).ConfigureAwait(false);
        }

        var contextManager = _deps.ServiceProvider.GetService<IChatContextManager>();
        if (contextManager is not null) {
            await contextManager.RecordPromptStateAsync(cancellationToken: ct).ConfigureAwait(false);
            // TASK145 — 预处理完成后读取本轮真实注入的 System 消息（静态前缀 + 动态后缀）与
            // 请求 tools 字段的基础工具清单，供提示词透明化 UI 逐轮展示；读取失败不阻断回合（透明化是旁路能力）
            var messageList = await contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
            var systemPrompt = string.Join("\n\n", messageList
                .Where(static m => m.Role == MessageRole.System && !string.IsNullOrWhiteSpace(m.Content))
                .Select(static m => m.Content));
            if (!string.IsNullOrWhiteSpace(systemPrompt)) {
                var (toolInventory, toolCount) = BuildToolInventory(_deps.MainAgent?.QueryEngine);
                _deps.Consumer.OnPromptInjected(new PromptInjectionSnapshot(systemPrompt, toolInventory, toolCount));
            }
        }

        // TASK130-A5 — 主代理路径此前完全不执行 UserPromptSubmit hook（那条 hook 只在无主代理的
        // 回落管道 ChatTelemetryPreHook 里跑），故 additionalContext / systemMessage 在生产主链上从未生效。
        // 这里复用同一执行器：阻断即中止回合，additionalContext 追加到注入文本，systemMessage 走旁白通道。
        var runtime = JoinCode.App.Middlewares.UserPromptSubmitHookRunner.ResolveRuntimeContext(_deps.ServiceProvider);
        var hookOutcome = await JoinCode.App.Middlewares.UserPromptSubmitHookRunner.RunAsync(
            _deps.ServiceProvider.GetService<IHookOrchestrator>(), input, sessionId, ct,
            attachments: null, runtime.EngineName, runtime.WindowSpan).ConfigureAwait(false);
        if (hookOutcome.Blocked) {
            return new MainAgentPreprocess(preprocessResult, null, null, Blocked: true);
        }

        foreach (var notice in hookOutcome.SystemNotices) {
            _deps.Consumer.OnSystemNotice(notice);
        }

        var modalityInjection = DetectModalityMismatch(input);
        var promptInjection = hookOutcome.AdditionalContext is { Length: > 0 } hookContext
            ? string.Join("\n\n", new[] { preprocessResult?.PromptInjectionInfo, hookContext }.Where(s => !string.IsNullOrEmpty(s)))
            : preprocessResult?.PromptInjectionInfo;

        return new MainAgentPreprocess(
            preprocessResult,
            promptInjection,
            modalityInjection);
    }

    /// <summary>
    /// 本轮请求 tools 字段清单（TASK145）— 与 LLM 适配层 BuildBaseTools 同源同过滤：
    /// kernel 插件分组里能在 BaseToolRegistry（请求 tools 字段唯一来源）命中的工具才纳入。
    /// </summary>
    private static (string? Inventory, int Count) BuildToolInventory(IQueryEngine? queryEngine) {
        var kernel = queryEngine?.GetKernel();
        if (kernel is null) return (null, 0);
        var registry = BaseToolRegistry.LoadDefault();
        var sb = new StringBuilder();
        var count = 0;
        foreach (var pluginName in kernel.Plugins.GetPluginNames().OrderBy(static n => n, StringComparer.Ordinal)) {
            if (kernel.Plugins.GetPlugin(pluginName) is not IToolGroup group) continue;
            foreach (var function in group.Functions.OrderBy(static f => f.Name, StringComparer.Ordinal)) {
                var descriptor = registry.Get(function.Name);
                if (descriptor is null) continue;
                sb.AppendLine($"  {function.Name}: {descriptor.Summary}");
                foreach (var parameter in function.Parameters) {
                    var required = parameter.IsRequired ? "必填" : "可选";
                    sb.AppendLine($"    - {parameter.Name} ({ParameterTypeName(parameter.ParameterType)}, {required}): {parameter.Description}");
                }
                count++;
            }
        }
        return count == 0 ? (null, 0) : (sb.ToString(), count);
    }

    /// <summary>参数类型名投影（与 LLM 适配层 JSON Schema 映射同口径；null 视为 string）。</summary>
    private static string ParameterTypeName(Type? type) {
        if (type is null) return "string";
        return Type.GetTypeCode(type) switch {
            TypeCode.Int32 or TypeCode.Int64 => "integer",
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal => "number",
            TypeCode.Boolean => "boolean",
            _ => "string",
        };
    }

    /// <summary>
    /// 检测模态不匹配 — 对齐 ModalityValidationMiddleware
    /// </summary>
    private string? DetectModalityMismatch(string input) {
        if (_deps.ServiceProvider is null) return null;

        var modelConfigLoader = _deps.ServiceProvider.GetService<IModelConfigLoader>();
        var workflowConfig = _deps.ServiceProvider.GetService<WorkflowConfig>();
        if (modelConfigLoader is null || workflowConfig is null) return null;

        var detector = new MediaIntentDetector();
        var detection = detector.Detect(input);
        if (detection.DetectedModalities == ModelModalityKind.None) return null;

        var vendor = workflowConfig.Provider.Vendor;
        var modelId = workflowConfig.Provider.ModelId;
        var modelModalities = modelConfigLoader.GetModalities(vendor, modelId);

        var missing = detection.DetectedModalities & ~modelModalities;
        if (missing == ModelModalityKind.None) return null;

        var missingDesc = ModalityMismatchMessageBuilder.FormatMissingModalities(missing);
        var keywordsDesc = string.Join(", ", detection.MatchedKeywords);
        return ModalityMismatchMessageBuilder.Build(modelId, missing, missingDesc, keywordsDesc);
    }

    /// <summary>
    /// 主代理路径后处理 — 对齐 SaveContextMiddleware + CleanupInjectionsMiddleware：
    /// 回写 assistant 响应 → 持久化上下文 → 清理注入
    /// </summary>
    private async Task PostProcessMainAgentAsync(PreprocessResult? preprocessResult, string assistantResponse, int startCount, string? modelId, SessionId sessionId, CancellationToken ct) {
        if (_deps.ServiceProvider is null) return;

        var contextManager = _deps.ServiceProvider.GetService<IChatContextManager>();
        if (contextManager is not null)
            await PersistContextAsync(contextManager, assistantResponse, ct).ConfigureAwait(false);

        if (preprocessResult is not null)
            await CleanupInjectionsAsync(preprocessResult, ct).ConfigureAwait(false);

        // transcript 增量持久化 — 对齐 TranscriptPersistMiddleware（mainAgent 路径绕过 ChatService 管道，需手动补；
        // 取快照差量 → 过滤空 content → AppendEntriesAsync，含 Worker 进程守卫）
        if (contextManager is null)
            return;
        await AppendTranscriptAsync(contextManager, startCount, modelId, sessionId, ct).ConfigureAwait(false);
    }

    private async Task PersistContextAsync(IChatContextManager contextManager, string assistantResponse, CancellationToken ct) {
        try {
            // 工具轮次回写 — mainAgent 路径此前只回写最终文本，跨轮历史与 transcript 因此丢失
            // assistant(tool_call)/tool(result)（P0/P1）。对齐 QueryLoopMiddleware 按角色回写完整增量。
            var turn = _deps.MainAgent?.LastTurn;
            if (turn is not null) {
                await PersistTurnDeltaAsync(contextManager, turn, ct).ConfigureAwait(false);
            } else if (!string.IsNullOrWhiteSpace(assistantResponse)) {
                await contextManager.AddAssistantMessageAsync(assistantResponse, ct).ConfigureAwait(false);
            }
            await contextManager.SaveContextAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] 上下文保存失败");
        }
    }

    private async Task CleanupInjectionsAsync(PreprocessResult preprocessResult, CancellationToken ct) {
        var preprocessor = _deps.ServiceProvider?.GetService<IChatPreprocessor>();
        if (preprocessor is null)
            return;
        try {
            await preprocessor.CleanupInjectionsAsync(
                preprocessResult.KeywordResult,
                preprocessResult.SynonymInjectionIds, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] 清理注入失败");
        }
    }

    private async Task AppendTranscriptAsync(IChatContextManager contextManager, int startCount, string? modelId, SessionId sessionId, CancellationToken ct) {
        var transcriptService = _deps.ServiceProvider?.GetService<ITranscriptService>();
        if (transcriptService is null)
            return;
        var agentRole = Environment.GetEnvironmentVariable(JccEnvVar.AgentRole.ToValue());
        if (string.Equals(agentRole, "worker", StringComparison.OrdinalIgnoreCase))
            return;
        try {
            var snapshot = await contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
            // 差量构建统一走 TranscriptDeltaBuilder（排除 System 后的对话消息索引，避免动态 System 插入错位）。
            var entries = TranscriptDeltaBuilder.Build(snapshot, startCount, modelId);
            if (entries.Count > 0) {
                // ADR 0167 — 落盘目标钉住本回合的会话代次（作用域优先，其次构造时快照），
                // 不读 contextManager.SessionId：回合中途 /clear 换指针会把本回合写到新代。
                await transcriptService.AppendEntriesAsync(sessionId, entries, ct).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] transcript 写入失败（会话 {SessionId}）", contextManager.SessionId);
        }
    }

    /// <summary>
    /// 回写本回合增量 — 丢弃后台现状/感知摘要（ADR 0198 / ADR 0217：摘要只服务当轮，
    /// 落库会让过期快照在历史与 transcript 里逐轮累积）。
    /// </summary>
    private static async Task PersistTurnDeltaAsync(IChatContextManager contextManager, AgentTurnSnapshot turn, CancellationToken ct) {
        foreach (var message in turn.EnumerateDelta()) {
            if (message.Role == MessageRole.User && ChatMessagePersister.IsTransientProjection(message.Content)) {
                Diag.WriteLine("[TRANSIENT-PROJECTION] 持久化增量跳过临时感知/后台摘要（不落库）");
                continue;
            }
            await ChatMessagePersister.PersistAsync(contextManager, message, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 持久化思考内容 — 等待完成并记录失败，避免 fire-and-forget 静默丢失
    /// </summary>
    private async Task StoreThinkingIfAnyAsync(StringBuilder thinkingContent, string? modelId, SessionId sessionId, CancellationToken ct) {
        if (thinkingContent.Length == 0) return;
        var thinkingStore = _deps.ServiceProvider?.GetService<IThinkingStore>();
        if (thinkingStore is null) return;
        try {
            await thinkingStore.StoreAsync(sessionId, thinkingContent.ToString(), modelId, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            var logger = _deps.ServiceProvider?.GetService<ILogger<SessionController>>();
            logger?.LogError(ex, "[SessionController] 思考内容持久化失败");
        }
    }

    private static int ParseApiTimeoutMs() {
        var env = EnvHelper.Get(JccEnvVar.ApiTimeoutMs);
        if (int.TryParse(env, out var ms) && ms > 0)
            return ms;
        // 默认 120s（修复：原 10s 对慢推理模型过短 — 巨型请求时代曾在重试后被掐致空回复；
        // 推理型/长思考模型首包常 > 10s，120s 对齐主流 CLI 惯例，
        // 超时兜底已有空回合防御 + Timeout 诱导呈现，不怕过长等待）
        return 120_000;
    }

    private void LogApiTimeoutOnce(int apiTimeoutMs) {
        if (Interlocked.Exchange(ref _run.ApiTimeoutLogged, 1) != 0) return;
        var logger = _deps.ServiceProvider?.GetService<ILogger<SessionController>>();
        logger?.LogDebug("[SessionController] API timeout: {Ms}ms (JCC_API_TIMEOUT_MS={Env})", apiTimeoutMs, EnvHelper.Get(JccEnvVar.ApiTimeoutMs) ?? "(未设置)");
    }

    private void RecordToolCallForTurnDiff(string toolName, string? resultText, StructuredPatchHunk[]? structuredPatch) {
        var isFileEdit = toolName is FileToolNameEnumConstants.FileWrite or FileToolNameEnumConstants.FileEdit
            or FileToolNameEnumConstants.FileEditRegex or FileToolNameEnumConstants.FileBatchEdit
            or FileToolNameEnumConstants.FileInsertLines or FileToolNameEnumConstants.FileDeleteLines;
        if (!isFileEdit) return;

        var filePath = ExtractFilePathFromResult(resultText);
        if (filePath is null) return;
        var isNewFile = toolName == FileToolNameEnumConstants.FileWrite;

        if (structuredPatch is not null && structuredPatch.Length > 0)
            _deps.TurnDiffService.RecordFileEditWithPatch(filePath, structuredPatch, isNewFile);
        else
            _deps.TurnDiffService.RecordFileEdit(filePath, resultText, isNewFile);
    }

    private static string? ExtractFilePathFromResult(string? resultText) {
        if (string.IsNullOrWhiteSpace(resultText)) return null;
        foreach (var line in resultText.AsSpan().EnumerateLines()) {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("File:")) return trimmed.Slice(5).Trim().ToString();
            if (trimmed.StartsWith("filePath:")) return trimmed.Slice(9).Trim().ToString();
        }
        var firstLine = resultText.AsSpan();
        var newlineIdx = firstLine.IndexOf('\n');
        if (newlineIdx > 0) firstLine = firstLine.Slice(0, newlineIdx);
        firstLine = firstLine.Trim();
        if (firstLine.Length > 0 && (firstLine.Contains('/') || firstLine.Contains('\\') || firstLine.EndsWith(".cs")))
            return firstLine.ToString();
        return null;
    }
}
