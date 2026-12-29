
namespace JoinCode.ChatCommands;

/// <summary>
/// /compact 命令 - 上下文压缩
/// 对齐 TS: src/commands/compact/compact.ts
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Compact, Description = "压缩对话上下文以节省 Token，可选自定义摘要指令", Usage = "/compact [自定义摘要指令]", Aliases = ["comp"], ArgumentHint = "<可选：自定义摘要指令>", Category = ChatCommandCategory.Session, ExposeToMcp = true)]
[ChatCommandArg("instructions", Type = "string", Description = "自定义压缩摘要指令")]
public sealed class CompactCommand : ChatCommandBase {
    /// <summary>命令名称。</summary>
    public override string Name => ChatCommandNameEnumConstants.Compact;
    /// <summary>命令描述。</summary>
    public override string Description => "压缩对话上下文以节省 Token，可选自定义摘要指令";
    /// <summary>命令用法提示。</summary>
    public override string Usage => "/compact [自定义摘要指令]";
    /// <summary>命令别名列表。</summary>
    public override string[] Aliases => new[] { "comp" };
    /// <summary>命令参数提示文本。</summary>
    public override string ArgumentHint => "<可选：自定义摘要指令>";

    /// <summary>
    /// 执行 /compact 命令，生成对话摘要并压缩上下文，遇到 prompt_too_long 自动回滚重试。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>表示异步操作的任务，承载命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        // 对齐 TS: customInstructions = args.trim()
        var normalizedArgs = ChatCommandBase.Unquote(GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(normalizedArgs) || ChatCommandBase.IsHelpFlag(ChatCommandBase.Unquote(context.Arguments.Trim()))) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("压缩对话上下文；可选自定义摘要指令，例如 /compact 聚焦代码变更要点");
            TerminalHelper.WriteLine("也可传 JSON 压缩提案：{\"goal\":\"...\",\"focus\":[\"...\"],\"preserve\":[\"...\"],\"strategy\":\"auto\"}");
            return ChatCommandResult.Continue();
        }
        var parsedInstruction = CompactionProposalParser.Parse(context.Arguments);
        if (parsedInstruction.Error is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}压缩提案参数无效: {parsedInstruction.Error}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        var proposal = parsedInstruction.Proposal;
        var customInstructions = parsedInstruction.IsStructured ? parsedInstruction.CustomInstructions : normalizedArgs;
        var eventConsumer = context.GetCommandServices().EventConsumer;

        var history = await context.GetCommandServices().ChatService.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
        var (messageCount, originalTokens) = CalculateOriginalMetrics(history);

        // 先判断再宣告进行中 —— 空会话不应先喊「正在压缩」再立刻告知无事可做
        if (messageCount == 0) {
            TerminalHelper.WriteLine("没有对话内容可压缩");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine("正在压缩上下文...");

        // 对齐 TS: truncateHeadForPTLRetry — compact 自身 PTL 时丢弃最旧消息重试（最多 3 次）
        var maxPtRetries = FeatureFlagCatalog.GetInt("CompactCommand.MaxPtRetries"); // yaml默认 3
        var contextManager = context.Services?.GetService(typeof(IChatContextManager)) as IChatContextManager;

        // 对齐基准侧 commands/compact/compact.ts:153 — 压缩开始时触发 system/status 事件
        eventConsumer?.OnStatus("compacting");
        try {
            var persistedResult = await TryPersistedCompactionAsync(context, proposal, messageCount, originalTokens, renderSummary: true).ConfigureAwait(false);
            if (persistedResult is not null) return persistedResult;
            return await RunLegacySummaryAsync(
                history, context, contextManager, customInstructions, messageCount, originalTokens, maxPtRetries).ConfigureAwait(false);
        } finally {
            // 对齐基准侧 commands/compact/compact.ts:226 — 压缩结束时清除 status
            eventConsumer?.OnStatus(null);
        }
    }

    /// <summary>单发摘要主链：PTL 自动回滚重试，重试耗尽后走最终兜底。</summary>
    private async Task<ChatCommandResult> RunLegacySummaryAsync(
        IReadOnlyList<ApiMessageRecord> history,
        ChatCommandContext context,
        IChatContextManager? contextManager,
        string customInstructions,
        int messageCount,
        int originalTokens,
        int maxPtRetries) {
        for (var attempt = 0; attempt < maxPtRetries; attempt++) {
            try {
                var result = await TryCompactAndReportAsync(
                    history, context, customInstructions, messageCount, originalTokens, renderSummary: true).ConfigureAwait(false);
                return result ?? ChatCommandResult.Continue();
            } catch (Exception ex) when (IsPromptTooLongError(ex.Message)) {
                // 对齐 TS: truncateHeadForPTLRetry — 无管理器可回滚或重试耗尽时进入最终失败。
                if (contextManager is null || attempt >= maxPtRetries - 1) break;
                var rewindResult = await contextManager.RewindLastTurnAsync(context.CancellationToken).ConfigureAwait(false);
                if (rewindResult.RemovedCount == 0) break;
                TerminalHelper.WriteLine($"上下文过长，自动精简后重试... ({attempt + 1}/{maxPtRetries})");
                // 回滚后必须重取消息：沿用旧快照会让重试仍按原历史判断空/算指标，回执的压缩数也对不上
                history = await context.GetCommandServices().ChatService.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
                (messageCount, originalTokens) = CalculateOriginalMetrics(history);
            }
        }
        return await TryFinalCompactAsync(history, context, customInstructions, messageCount, originalTokens).ConfigureAwait(false);
    }

    /// <summary>
    /// DSG085 — 优先走组合式压缩编排服务（预设持久化算子链）；旧 DI 未注册编排服务时保留 MapReduce/Handoff 直连回退。
    /// </summary>
    private static async Task<ChatCommandResult?> TryPersistedCompactionAsync(
        ChatCommandContext context,
        CompactionProposal proposal,
        int messageCount,
        int originalTokens,
        bool renderSummary) {
        var composable = context.Services?.GetService(typeof(IComposableCompactionService)) as IComposableCompactionService;
        if (composable is not null) {
            return await TryComposableAsync(context, composable, proposal, messageCount, originalTokens, renderSummary).ConfigureAwait(false);
        }
        var mapFoldResult = await TryMapFoldAsync(context, messageCount, originalTokens, renderSummary).ConfigureAwait(false);
        if (mapFoldResult is not null) return mapFoldResult;
        return await TryHandoffAsync(context, messageCount, originalTokens, renderSummary).ConfigureAwait(false);
    }

    /// <summary>执行组合式持久化管线；未切窗（宿主兜底/影子/失败）返回 null 继续单发摘要。</summary>
    private static async Task<ChatCommandResult?> TryComposableAsync(
        ChatCommandContext context,
        IComposableCompactionService composable,
        CompactionProposal proposal,
        int messageCount,
        int originalTokens,
        bool renderSummary) {
        var contextManager = context.Services?.GetService(typeof(IChatContextManager)) as IChatContextManager;
        if (contextManager is null) return null;
        try {
            var fullHistory = await GetCanonicalHistoryAsync(contextManager, context.CancellationToken).ConfigureAwait(false);
            var result = await composable.ExecuteAsync(new ComposableCompactionRequest {
                Strategy = JccCompactionMode.EffectiveStrategy,
                SessionId = context.SessionId,
                Messages = fullHistory,
                Trigger = CompactTrigger.Manual,
                TriggerTokens = originalTokens,
                ContextWindowTokens = 0,
                Proposal = proposal,
            }, context.CancellationToken).ConfigureAwait(false);
            foreach (var warning in result.Warnings) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}{warning}{AnsiStyleEnumConstants.Reset}");
            }
            if (!result.State.WindowSwitched) return null;
            var data = new CompactSummaryData {
                MessagesSummarized = result.State.MessagesRemoved > 0 ? result.State.MessagesRemoved : messageCount,
                Direction = CompactDirection.UpTo,
                OriginalTokens = originalTokens,
                CompressedTokens = result.State.PostCompactTokens,
            };
            if (renderSummary) TerminalHelper.WriteLine(new CompactSummaryRenderer().Render(data));
            return ChatCommandResult.ContinueWith(data);
        } catch (Exception ex) {
            HandleError("组合式压缩", ex);
            return null;
        }
    }

    private static async Task<IReadOnlyList<ApiMessage>> GetCanonicalHistoryAsync(
        IChatContextManager contextManager,
        CancellationToken cancellationToken) {
        var canonical = await contextManager.GetCanonicalMessageListAsync(cancellationToken).ConfigureAwait(false);
        if (canonical is { Count: > 0 }) return canonical;
        var assembled = await contextManager.GetMessageListAsync(cancellationToken).ConfigureAwait(false);
        return assembled ?? [];
    }

    /// <summary>
    /// DSG084 — 旧 DI 回退：手动 /compact 与 AI 排队的 /compact 共用 MapReduce 折叠入口；
    /// 未开启或失败回退时返回 null，调用方继续原单次摘要链路。
    /// </summary>
    private static async Task<ChatCommandResult?> TryMapFoldAsync(
        ChatCommandContext context, int messageCount, int originalTokens, bool renderSummary) {
        var mapService = context.Services?.GetService(typeof(IContextMapFoldService)) as IContextMapFoldService;
        if (mapService is null || mapService.Mode == ContextMapFoldMode.Legacy) return null;
        var contextManager = context.Services?.GetService(typeof(IChatContextManager)) as IChatContextManager;
        if (contextManager is null) return null;
        try {
            var fullHistory = await contextManager.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
            var outcome = await mapService.ExecuteAsync(new ContextMapFoldRequest {
                SessionId = context.SessionId,
                TriggerTokens = originalTokens,
                ContextWindowTokens = 0,
                Trigger = CompactTrigger.Manual,
                Messages = fullHistory,
            }, context.CancellationToken).ConfigureAwait(false);
            if (!outcome.WindowSwitched) return null;

            var data = new CompactSummaryData {
                MessagesSummarized = outcome.MessagesRemoved > 0 ? outcome.MessagesRemoved : messageCount,
                Direction = CompactDirection.UpTo,
                OriginalTokens = originalTokens,
                CompressedTokens = outcome.PostCompactTokens,
            };
            if (renderSummary) TerminalHelper.WriteLine(new CompactSummaryRenderer().Render(data));
            return ChatCommandResult.ContinueWith(data);
        } catch (Exception ex) {
            HandleError("map 压缩", ex);
            return null;
        }
    }

    /// <summary>
    /// 手动 /compact 与 AI 排队的 /compact 共用 Handoff 入口（摘要 + 硬切窗口）；未开启/失败返回 null 继续单次摘要。
    /// </summary>
    private static async Task<ChatCommandResult?> TryHandoffAsync(
        ChatCommandContext context, int messageCount, int originalTokens, bool renderSummary) {
        var handoff = context.Services?.GetService(typeof(IContextHandoffService)) as IContextHandoffService;
        if (handoff is null || handoff.Mode == ContextHandoffMode.Legacy) return null;
        var contextManager = context.Services?.GetService(typeof(IChatContextManager)) as IChatContextManager;
        if (contextManager is null) return null;
        try {
            var fullHistory = await contextManager.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
            var outcome = await handoff.ExecuteAsync(new ContextHandoffRequest {
                SessionId = context.SessionId,
                TriggerTokens = originalTokens,
                ContextWindowTokens = 0,
                Trigger = CompactTrigger.Manual,
                Messages = fullHistory,
            }, context.CancellationToken).ConfigureAwait(false);
            if (!outcome.WindowSwitched) return null;

            var data = new CompactSummaryData {
                MessagesSummarized = outcome.MessagesRemoved > 0 ? outcome.MessagesRemoved : messageCount,
                Direction = CompactDirection.UpTo,
                OriginalTokens = originalTokens,
                CompressedTokens = outcome.PostCompactTokens,
            };
            if (renderSummary) TerminalHelper.WriteLine(new CompactSummaryRenderer().Render(data));
            return ChatCommandResult.ContinueWith(data);
        } catch (Exception ex) {
            HandleError("handoff 压缩", ex);
            return null;
        }
    }

    private async Task<ChatCommandResult> TryFinalCompactAsync(
        IReadOnlyList<ApiMessageRecord> history, ChatCommandContext context,
        string customInstructions, int messageCount, int originalTokens) {
        try {
            var result = await TryCompactAndReportAsync(history, context, customInstructions, messageCount, originalTokens, renderSummary: false).ConfigureAwait(false);
            return result ?? ChatCommandResult.Continue();
        } catch (Exception ex) {
            HandleError("生成摘要", ex);
            return ChatCommandResult.Continue();
        }
    }

    private async Task<ChatCommandResult?> TryCompactAndReportAsync(
        IReadOnlyList<ApiMessageRecord> history,
        ChatCommandContext context,
        string customInstructions,
        int messageCount,
        int originalTokens,
        bool renderSummary) {
        var summary = await GenerateSummaryFromHistoryAsync(history, context, customInstructions).ConfigureAwait(false);
        if (summary is null) return null;

        await context.GetCommandServices().ChatService.CompactHistoryAsync(summary, context.CancellationToken).ConfigureAwait(false);

        var fallbackData = new CompactSummaryData {
            MessagesSummarized = messageCount,
            Direction = CompactDirection.UpTo,
            OriginalTokens = originalTokens,
            CompressedTokens = summary.Length / 4,
        };

        if (renderSummary) {
            TerminalHelper.WriteLine(new CompactSummaryRenderer().Render(fallbackData));
        }
        // TASK070 C6 — 数据随结果透传宿主投影层（TUI bridge 发 compact_completed 事件；
        // CLI 直连路径忽略 Data，输出已由上方 Renderer 自渲染）
        return ChatCommandResult.ContinueWith(fallbackData);
    }

    internal static (int Count, int EstimatedTokens) CalculateOriginalMetrics(IReadOnlyList<ApiMessageRecord> history) {
        var messageCount = history.Count;
        var totalChars = 0;
        foreach (var msg in history) {
            totalChars += msg.Content?.Length ?? 0;
        }
        var estimatedTokens = totalChars / 4;
        return (messageCount, estimatedTokens);
    }

    /// <summary>
    /// 使用结构化 Prompt 生成摘要 — 对齐 TS compactConversation
    /// </summary>
    private async Task<string?> GenerateSummaryFromHistoryAsync(IReadOnlyList<ApiMessageRecord> history, ChatCommandContext context, string? customInstructions) {
        if (history.Count == 0) {
            return "[无对话内容可压缩]";
        }

        // 对齐 TS: 使用 9 段式结构化 prompt，替代简化 prompt
        var compactPrompt = Core.Prompts.Templates.Memory.CompactPromptTemplate.GetCompactPrompt(customInstructions);

        try {
            var rawSummary = await context.GetCommandServices().ChatService.SendMessageAsync(compactPrompt, context.CancellationToken).ConfigureAwait(false);
            if (ChatCommandBase.IsEmptyResponseFallback(rawSummary)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成摘要（模型或网络不可用），未执行压缩；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
                return null;
            }
            return Core.Prompts.Templates.Memory.CompactPromptTemplate.FormatCompactSummary(rawSummary);
        } catch (Exception ex) {
            HandleError("生成摘要", ex);
            return null;
        }
    }

    private static bool IsPromptTooLongError(string errorMessage) {
        return !string.IsNullOrEmpty(errorMessage)
            && (errorMessage.Contains("prompt_too_long", StringComparison.OrdinalIgnoreCase)
                || errorMessage.Contains("prompt too long", StringComparison.OrdinalIgnoreCase)
                || errorMessage.StartsWith("API Error: prompt_too_long", StringComparison.OrdinalIgnoreCase));
    }
}