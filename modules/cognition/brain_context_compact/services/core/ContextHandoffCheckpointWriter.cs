namespace Core.Context.Compact;

/// <summary>
/// 交接文档写入器 — 用现有摘要调用链生成交接文档，并校验 8 字段完整率与 token 上限（DSG082）。
/// </summary>
public sealed partial class ContextHandoffCheckpointWriter : ServiceEntity, IContextHandoffCheckpointWriter {
    private readonly IChatService _chatService;
    private readonly IMicrocompactService _microcompactService;
    private readonly ContextHandoffOptions _options;
    private readonly ILogger<ContextHandoffCheckpointWriter>? _logger;

    /// <summary>
    /// 初始化 <see cref="ContextHandoffCheckpointWriter"/> 实例。
    /// </summary>
    /// <param name="chatService">聊天服务（复用现有摘要调用链）。</param>
    /// <param name="microcompactService">微压缩服务（token 估算）。</param>
    /// <param name="options">交接配置快照；null 时在构造期从参数目录读取。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextHandoffCheckpointWriter(
        IChatService chatService,
        IMicrocompactService microcompactService,
        ContextHandoffOptions? options = null,
        ILogger<ContextHandoffCheckpointWriter>? logger = null) {
        _chatService = chatService ?? throw new ArgumentNullException(nameof(chatService));
        _microcompactService = microcompactService ?? throw new ArgumentNullException(nameof(microcompactService));
        _options = options ?? ContextHandoffOptions.FromCatalog();
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ContextHandoffCheckpointResult> WriteAsync(
        ContextHandoffRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);

        string raw;
        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Max(1, _options.WriteTimeoutMs));
            var prompt = ContextHandoffPromptTemplate.GetHandoffPrompt();
            var guidance = CompactionProposalPolicy.BuildPromptGuidance(request.Proposal);
            if (guidance.Length > 0) prompt = $"{prompt}\n\n{guidance}";
            raw = await _chatService.SendMessageAsync(prompt, timeoutCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            return Fail("write_timeout", null, 0, 0);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-HANDOFF] 生成交接文档失败");
            return Fail($"write_failed: {ex.GetType().Name}: {ex.Message}", null, 0, 0);
        }

        var document = Normalize(raw);
        if (string.IsNullOrWhiteSpace(document)) {
            return Fail("empty_document", null, 0, 0);
        }

        var report = ContextHandoffFields.Parse(document);
        var tokens = _microcompactService.EstimateMessageTokens([new ApiMessage(MessageRole.User, document)]);
        if (tokens > _options.CheckpointMaxTokens) {
            return Fail("checkpoint_too_large", document, tokens, report.FieldsComplete);
        }

        if (report.FieldsComplete < ContextHandoffFields.Names.Count) {
            return Fail($"incomplete_fields: {string.Join(',', report.MissingFields)}", document, tokens, report.FieldsComplete);
        }

        return new ContextHandoffCheckpointResult {
            Success = true,
            Document = document,
            CheckpointTokens = tokens,
            FieldsComplete = report.FieldsComplete,
        };
    }

    private static ContextHandoffCheckpointResult Fail(string reason, string? document, int tokens, int fieldsComplete) => new() {
        Success = false,
        Document = document,
        CheckpointTokens = tokens,
        FieldsComplete = fieldsComplete,
        FailureReason = reason,
    };

    private static string Normalize(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = raw.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal)) {
            var firstLineEnd = text.IndexOf('\n');
            if (firstLineEnd >= 0) text = text[(firstLineEnd + 1)..];
            var fenceIndex = text.LastIndexOf("```", StringComparison.Ordinal);
            if (fenceIndex >= 0) text = text[..fenceIndex];
        }
        return text.Trim();
    }
}
