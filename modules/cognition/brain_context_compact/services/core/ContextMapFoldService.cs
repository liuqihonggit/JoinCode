namespace Core.Context.Compact;

/// <summary>
/// MapReduce 上下文折叠服务（DSG084）— 切块 → 每块结构化 map → reduce 成 8 字段交接文档 →
/// 落会话索引 →（正式臂）切窗并注入 map 指针；影子模式只写索引与台账，任何失败 fail-safe 回退 Legacy。
/// </summary>
public sealed partial class ContextMapFoldService : ServiceEntity, IContextMapFoldService {
    private const string ChunkPromptMarker = "CTX_MAP_CHUNK";
    private const string ReducePromptMarker = "CTX_MAP_REDUCE";

    private readonly IMicrocompactService _microcompactService;
    private readonly IChatClient _kernel;
    private readonly IContextMapIndexStore _indexStore;
    private readonly IChatService _chatService;
    private readonly ContextMapFoldOptions _options;
    private readonly SessionChunkPartitioner _partitioner;
    private readonly IContextHandoffWindowSwitcher _windowSwitcher;
    private readonly ContextMapLedger _ledger;
    private readonly ILogger<ContextMapFoldService>? _logger;

    /// <inheritdoc />
    public ContextMapFoldMode Mode => JccAiContextMapMode.MapFoldMode;

    /// <summary>初始化 MapReduce 上下文折叠服务。</summary>
    /// <param name="microcompactService">token 估算服务。</param>
    /// <param name="kernel">聊天客户端（分块 map / reduce 调用）。</param>
    /// <param name="indexStore">上下文 map 索引存储。</param>
    /// <param name="chatService">聊天服务（安装替换历史）。</param>
    /// <param name="fileSystem">文件系统抽象（台账落盘）。</param>
    /// <param name="options">可选配置快照；null 时在构造期从参数目录读取。</param>
    /// <param name="windowSwitcher">可选窗口切换计划器；null 时用默认参数构造。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextMapFoldService(
        IMicrocompactService microcompactService,
        IChatClient kernel,
        IContextMapIndexStore indexStore,
        IChatService chatService,
        IFileSystem fileSystem,
        ContextMapFoldOptions? options = null,
        IContextHandoffWindowSwitcher? windowSwitcher = null,
        ILogger<ContextMapFoldService>? logger = null) {
        _microcompactService = microcompactService ?? throw new ArgumentNullException(nameof(microcompactService));
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _indexStore = indexStore ?? throw new ArgumentNullException(nameof(indexStore));
        _chatService = chatService ?? throw new ArgumentNullException(nameof(chatService));
        ArgumentNullException.ThrowIfNull(fileSystem);
        _options = options ?? ContextMapFoldOptions.FromCatalog();
        _windowSwitcher = windowSwitcher ?? new ContextHandoffWindowSwitcher(microcompactService);
        _partitioner = new SessionChunkPartitioner(microcompactService);
        _ledger = new ContextMapLedger(fileSystem);
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ContextMapFoldOutcome> ExecuteAsync(
        ContextMapFoldRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        var machine = new ContextMapFoldStateMachine();
        var mode = Mode;
        if (mode == ContextMapFoldMode.Legacy) {
            machine.TryTransitionTo(ContextMapFoldState.LegacyCompacted);
            return new ContextMapFoldOutcome { FallbackReason = "legacy" };
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var run = new FoldRun(RootMapId.From("map-root-" + Guid.NewGuid().ToString("N")[..8]), mode.ToString());
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(Math.Max(1, _options.WriteTimeoutMs));
        try {
            return await ExecuteCoreAsync(request, machine, run, sw, mode, timeoutCts.Token, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            return await FallbackAsync(machine, request, "write_timeout", run, sw).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-MAP] MapReduce 折叠失败，回退 Legacy");
            return await FallbackAsync(machine, request, $"{ex.GetType().Name}: {ex.Message}", run, sw).ConfigureAwait(false);
        }
    }

    private async Task<ContextMapFoldOutcome> ExecuteCoreAsync(
        ContextMapFoldRequest request,
        ContextMapFoldStateMachine machine,
        FoldRun run,
        System.Diagnostics.Stopwatch sw,
        ContextMapFoldMode mode,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken) {
        if (request.Messages.Count == 0)
            return await FallbackAsync(machine, request, "empty_history", run, sw).ConfigureAwait(false);
        var plan = _windowSwitcher.BuildPlan(request.Messages, "handoff");
        if (plan.ArchivedMessages.Count == 0)
            return await FallbackAsync(machine, request, "nothing_to_archive", run, sw).ConfigureAwait(false);
        var chunks = _partitioner.Partition(plan.ArchivedMessages, _options.ChunkTokenBudget);
        if (chunks.Count == 0)
            return await FallbackAsync(machine, request, "no_chunks", run, sw).ConfigureAwait(false);
        run.ChunkCount = chunks.Count;
        LogOversizedChunks(chunks);

        var (nodes, summaries, mapError) = await BuildMapNodesAsync(request, chunks, run.RootId, timeoutToken).ConfigureAwait(false);
        if (mapError is not null || nodes is null || summaries is null)
            return await FallbackAsync(machine, request, mapError ?? "map_failed", run, sw).ConfigureAwait(false);
        var (reduceDocument, reduceTokens, reduceError) = await ReduceAndValidateAsync(request, summaries, timeoutToken).ConfigureAwait(false);
        if (reduceError is not null)
            return await FallbackAsync(machine, request, reduceError, run, sw).ConfigureAwait(false);

        var rootNode = BuildRootNode(request, run.RootId, reduceDocument, reduceTokens, plan.ArchivedMessages.Count, nodes);
        await _indexStore.SaveSessionIndexAsync(request.SessionId, rootNode, nodes, timeoutToken).ConfigureAwait(false);
        await _ledger.SaveDocumentAsync(request.SessionId, reduceDocument, CancellationToken.None).ConfigureAwait(false);
        if (mode == ContextMapFoldMode.Shadow)
            return await CompleteShadowAsync(request, machine, run, sw, nodes.Count).ConfigureAwait(false);
        return await CompleteSwitchAsync(request, plan, machine, run, sw, mode, reduceDocument, nodes.Count, timeoutToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ContextMapFoldOutcome> CompleteShadowAsync(
        ContextMapFoldRequest request,
        ContextMapFoldStateMachine machine,
        FoldRun run,
        System.Diagnostics.Stopwatch sw,
        int chunkCount) {
        machine.TryTransitionTo(ContextMapFoldState.ShadowRecorded);
        sw.Stop();
        await AppendLedgerAsync(request, run.Arm, "shadow_recorded", chunkCount, run.RootId,
            pointerInjected: false, fallbackReason: "shadow", sw, CancellationToken.None).ConfigureAwait(false);
        Diag.WriteLine($"[CTX-MAP] shadow=recorded chunks={chunkCount} rootMapId={run.RootId.Value} arm={run.Arm} session={request.SessionId.Value}");
        return new ContextMapFoldOutcome {
            ShadowRecorded = true,
            FallbackReason = "shadow",
            ChunkCount = chunkCount,
            RootMapId = run.RootId,
        };
    }

    private async Task<ContextMapFoldOutcome> CompleteSwitchAsync(
        ContextMapFoldRequest request,
        ContextHandoffWindowPlan plan,
        ContextMapFoldStateMachine machine,
        FoldRun run,
        System.Diagnostics.Stopwatch sw,
        ContextMapFoldMode mode,
        string reduceDocument,
        int chunkCount,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken) {
        var pointer = mode == ContextMapFoldMode.MapFold
            ? $"[context-map: root={run.RootId.Value} — use recall_map(map_id=\"{run.RootId.Value}\") to drill down; archivedMessages={plan.ArchivedMessages.Count}]"
            : null;
        await _chatService.SwitchMapFoldWindowAsync(reduceDocument, pointer, plan.PreservedMessages, timeoutToken).ConfigureAwait(false);
        machine.TryTransitionTo(ContextMapFoldState.Switched);
        var finalState = mode == ContextMapFoldMode.MapFold
            ? ContextMapFoldState.ActiveWithMap
            : ContextMapFoldState.ActiveNoMap;
        machine.TryTransitionTo(finalState);
        var postTokens = _microcompactService.EstimateMessageTokens([
            new ApiMessage(MessageRole.User, reduceDocument),
            .. plan.PreservedMessages,
        ]);
        sw.Stop();
        await AppendLedgerAsync(request, run.Arm, "window_switched", chunkCount, run.RootId,
            pointerInjected: pointer is not null, fallbackReason: string.Empty, sw, CancellationToken.None).ConfigureAwait(false);
        Diag.WriteLine($"[CTX-MAP] window_switched rootMapId={run.RootId.Value} chunks={chunkCount} removed={plan.ArchivedMessages.Count} " +
            $"preserved={plan.PreservedMessages.Count} postTokens={postTokens} pointer={pointer is not null} state={finalState} session={request.SessionId.Value}");
        cancellationToken.ThrowIfCancellationRequested();
        return new ContextMapFoldOutcome {
            WindowSwitched = true,
            RootMapId = run.RootId,
            ChunkCount = chunkCount,
            MessagesRemoved = plan.ArchivedMessages.Count,
            MessagesPreserved = plan.PreservedMessages.Count,
            PostCompactTokens = postTokens,
        };
    }

    private async Task<(List<ContextMapNode>? Nodes, List<ChunkSummary>? Summaries, string? Error)> BuildMapNodesAsync(
        ContextMapFoldRequest request,
        IReadOnlyList<ContextMessageChunk> chunks,
        RootMapId rootId,
        CancellationToken cancellationToken) {
        var nodes = new List<ContextMapNode>(chunks.Count);
        var summaries = new List<ChunkSummary>(chunks.Count);
        foreach (var chunk in chunks) {
            var raw = await SummarizeChunkAsync(request, chunk, cancellationToken).ConfigureAwait(false);
            var summary = ParseSummary(raw);
            if (string.IsNullOrWhiteSpace(summary.Brief) || string.IsNullOrWhiteSpace(summary.KeyFacts))
                return (null, null, $"map_invalid:{chunk.Index}");
            var summaryTokens = _microcompactService.EstimateMessageTokens([new ApiMessage(MessageRole.User, raw)]);
            if (summaryTokens > _options.MapSummaryMaxTokens)
                return (null, null, $"map_too_large:{chunk.Index}:{summaryTokens}");
            var nodeId = ContextNodeId.From($"map-{chunk.Index:D2}-{Guid.NewGuid().ToString("N")[..8]}");
            nodes.Add(new ContextMapNode {
                NodeId = nodeId,
                SessionId = request.SessionId,
                ParentId = ContextNodeId.From(rootId.Value),
                Kind = "map",
                RangeStart = chunk.StartMessageIndex,
                RangeEnd = chunk.EndMessageIndex,
                TokenCount = chunk.TokenCount,
                Timestamp = DateTimeOffset.UtcNow.ToString("O"),
                Summary = summary,
                Messages = MapMessages(chunk.Messages),
            });
            summaries.Add(new ChunkSummary(nodeId, chunk, raw));
        }
        return (nodes, summaries, null);
    }

    private async Task<(string Document, int Tokens, string? Error)> ReduceAndValidateAsync(
        ContextMapFoldRequest request,
        IReadOnlyList<ChunkSummary> summaries,
        CancellationToken cancellationToken) {
        var document = await ReduceAsync(request, summaries, cancellationToken).ConfigureAwait(false);
        var tokens = _microcompactService.EstimateMessageTokens([new ApiMessage(MessageRole.User, document)]);
        if (tokens > _options.ReduceMaxTokens)
            return (document, tokens, $"reduce_too_large:{tokens}");
        var report = ContextHandoffFields.Parse(document);
        if (report.FieldsComplete < ContextHandoffFields.Names.Count)
            return (document, tokens, $"reduce_incomplete_fields:{string.Join(',', report.MissingFields)}");
        return (document, tokens, null);
    }

    private static ContextMapNode BuildRootNode(
        ContextMapFoldRequest request,
        RootMapId rootId,
        string reduceDocument,
        int reduceTokens,
        int archivedCount,
        IReadOnlyList<ContextMapNode> nodes) => new() {
            NodeId = ContextNodeId.From(rootId.Value),
            SessionId = request.SessionId,
            ParentId = ContextNodeId.Empty,
            Kind = "root",
            RangeStart = 0,
            RangeEnd = archivedCount,
            TokenCount = reduceTokens,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            Summary = new ContextMapSummary { Brief = reduceDocument },
            ChildIds = [.. nodes.Select(static n => n.NodeId)],
        };

    private void LogOversizedChunks(IReadOnlyList<ContextMessageChunk> chunks) {
        foreach (var chunk in chunks.Where(static c => c.OversizedSingleGroup)) {
            Diag.WriteLine($"[CTX-MAP] oversized_single_group chunk={chunk.Index} tokens={chunk.TokenCount} budget={_options.ChunkTokenBudget}");
        }
    }

    private async Task<ContextMapFoldOutcome> FallbackAsync(
        ContextMapFoldStateMachine machine,
        ContextMapFoldRequest request,
        string reason,
        FoldRun run,
        System.Diagnostics.Stopwatch sw) {
        machine.TryTransitionTo(ContextMapFoldState.LegacyCompacted);
        sw.Stop();
        await AppendLedgerAsync(request, run.Arm, "fallback_legacy", run.ChunkCount, run.RootId,
            pointerInjected: false, fallbackReason: reason, sw, CancellationToken.None).ConfigureAwait(false);
        Diag.WriteLine($"[CTX-MAP] fallback_legacy reason={reason} chunks={run.ChunkCount} rootMapId={run.RootId.Value} arm={run.Arm} session={request.SessionId.Value}");
        return new ContextMapFoldOutcome {
            FallbackReason = reason,
            ChunkCount = run.ChunkCount,
            RootMapId = run.RootId,
        };
    }

    private async Task AppendLedgerAsync(
        ContextMapFoldRequest request,
        string arm,
        string state,
        int chunkCount,
        RootMapId rootId,
        bool pointerInjected,
        string fallbackReason,
        System.Diagnostics.Stopwatch sw,
        CancellationToken cancellationToken) {
        var entry = new ContextMapLedgerEntry {
            RunId = CompactRunId.From($"{DateTime.UtcNow:yyyyMMddHHmmss}-{Environment.ProcessId}"),
            Arm = arm,
            SessionId = request.SessionId,
            Trigger = request.Trigger.ToValue(),
            State = state,
            ChunkCount = chunkCount,
            RootMapId = rootId,
            PointerInjected = pointerInjected,
            FallbackReason = fallbackReason,
            ElapsedMs = sw.ElapsedMilliseconds,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        };
        await _ledger.AppendAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> SummarizeChunkAsync(ContextMapFoldRequest request, ContextMessageChunk chunk, CancellationToken cancellationToken) {
        var transcript = BuildTranscript(chunk.Messages);
        var prompt = $"{ChunkPromptMarker}\n请为以下会话块（索引 {chunk.StartMessageIndex}-{chunk.EndMessageIndex}，tokens={chunk.TokenCount}）生成结构化摘要，保留具体口令、文件路径、错误码、命令与结论：\n<chunk>\n{transcript}\n</chunk>";
        var guidance = CompactionProposalPolicy.BuildPromptGuidance(request.Proposal);
        if (guidance.Length > 0) prompt += "\n" + guidance;
        return await CallLlmAsync(MapSystemPrompt, prompt, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ReduceAsync(ContextMapFoldRequest request, IReadOnlyList<ChunkSummary> summaries, CancellationToken cancellationToken) {
        var sb = new StringBuilder();
        foreach (var item in summaries) {
            sb.Append('[').Append(item.NodeId.Value).Append("] 范围 ").Append(item.Chunk.StartMessageIndex)
                .Append('-').Append(item.Chunk.EndMessageIndex).AppendLine();
            sb.AppendLine(item.Raw);
            sb.AppendLine();
        }
        var prompt = $"{ReducePromptMarker}\n以下是会话各块的 map 摘要（带 map id 与消息范围）：\n{sb}\n请归并输出 8 字段交接文档：\n{ReduceFormatHint}";
        var guidance = CompactionProposalPolicy.BuildPromptGuidance(request.Proposal);
        if (guidance.Length > 0) prompt += "\n" + guidance;
        return await CallLlmAsync(ReduceSystemPrompt, prompt, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> CallLlmAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken) {
        var history = new MessageList {
            new(MessageRole.System, systemPrompt),
            new(MessageRole.User, userPrompt),
        };
        var completion = _kernel.GetChatCompletionService();
        var results = await completion.GetApiMessageContentsAsync(history, cancellationToken: cancellationToken).ConfigureAwait(false);
        var content = results.FirstOrDefault()?.Content;
        if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException("MapReduce LLM 返回空");
        return content.Trim();
    }

    private static string BuildTranscript(IReadOnlyList<ApiMessage> messages) {
        var sb = new StringBuilder();
        foreach (var message in messages) {
            sb.Append('[').Append(message.Role.ToValue()).Append("] ").AppendLine(message.Content ?? string.Empty);
            var toolName = ReadMetadataString(message, "ToolName");
            if (toolName.Length > 0) sb.AppendLine("  tool=" + toolName);
            var toolCalls = ReadMetadataString(message, "ToolCalls");
            if (toolCalls.Length > 0) sb.AppendLine("  tool_calls=" + toolCalls);
        }
        return sb.ToString();
    }

    private static List<ContextMapMessageRecord> MapMessages(IReadOnlyList<ApiMessage> messages) {
        var records = new List<ContextMapMessageRecord>(messages.Count);
        foreach (var message in messages) {
            records.Add(new ContextMapMessageRecord {
                Role = message.Role.ToValue(),
                Content = message.Content ?? string.Empty,
                ToolName = ReadMetadataString(message, "ToolName"),
                ToolArguments = ReadMetadataString(message, "ToolCalls"),
            });
        }
        return records;
    }

    private static string ReadMetadataString(ApiMessage message, string key) {
        if (message.Metadata.TryGetValue(key, out var element)) {
            return element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : element.GetRawText();
        }
        return string.Empty;
    }

    private static ContextMapSummary ParseSummary(string raw) {
        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var markers = new[] { "【摘要】", "【关键事实】", "【文件与命令】", "【错误与修复】", "【未决问题】" };
        var found = new List<(string Marker, int Index)>();
        foreach (var marker in markers) {
            var index = text.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0) found.Add((marker, index));
        }
        found.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        string Section(string marker) {
            var position = found.FindIndex(item => item.Marker == marker);
            if (position < 0) return string.Empty;
            var start = found[position].Index + marker.Length;
            var end = position + 1 < found.Count ? found[position + 1].Index : text.Length;
            return end > start ? text[start..end].Trim() : string.Empty;
        }
        return new ContextMapSummary {
            Brief = Section("【摘要】"),
            KeyFacts = Section("【关键事实】"),
            FilesAndCommands = Section("【文件与命令】"),
            ErrorsAndFixes = Section("【错误与修复】"),
            OpenQuestions = Section("【未决问题】"),
        };
    }

    private sealed record FoldRun(RootMapId RootId, string Arm) {
        /// <summary>已切出的 chunk 数（异常回退时用于台账/诊断）。</summary>
        public int ChunkCount { get; set; }
    }

    private sealed record ChunkSummary(ContextNodeId NodeId, ContextMessageChunk Chunk, string Raw);

    private const string ReduceFormatHint = """
        ## 1. 当前目标
        ## 2. 已完成项
        ## 3. 关键决策与理由
        ## 4. 失败/否决方案
        ## 5. 工作集（改动文件/命令/结果）
        ## 6. 风险与注意事项
        ## 7. 待验证项
        ## 8. 下一步
        """;

    private const string MapSystemPrompt = """
        你是会话块摘要器。阅读给定会话块后，必须按以下五个标记各起一段输出，且【摘要】【关键事实】不得为空：
        【摘要】
        【关键事实】
        【文件与命令】
        【错误与修复】
        【未决问题】
        只输出以上五段，保留具体口令、文件路径、错误码、命令与结论。
        """;

    private const string ReduceSystemPrompt = """
        你是交接文档归并器。只根据给定的 map 摘要归并，不臆造未出现的事实。
        必须输出 8 个固定编号字段（## 1. 当前目标 到 ## 8. 下一步），每段内容非空：
        ## 1. 当前目标
        ## 2. 已完成项
        ## 3. 关键决策与理由
        ## 4. 失败/否决方案
        ## 5. 工作集（改动文件/命令/结果）
        ## 6. 风险与注意事项
        ## 7. 待验证项
        ## 8. 下一步
        """;
}
