namespace NativeTui.Core.Bridge;

/// <summary>Bridge 应用器依赖 — 视图/Spinner/Banner、高亮、投影、记账与尺寸源的单一持有者。</summary>
internal sealed class ReplBridgeDeps {
    /// <summary>REPL 视图。</summary>
    public required ReplView View { get; init; }
    /// <summary>Spinner 项。</summary>
    public required SpinnerItem Spinner { get; init; }
    /// <summary>Banner 项。</summary>
    public required BannerItem Banner { get; init; }
    /// <summary>权限请求挂起钩子。</summary>
    public Action<string, string>? OnPermissionRequest { get; init; }
    /// <summary>认证结算钩子（TASK188 — /login 成功/失败后触发宿主刷新模型与会话信息）。</summary>
    public Action<bool>? OnAuthSettled { get; init; }
    /// <summary>代码高亮器。</summary>
    public ICodeHighlighter? CodeHighlighter { get; init; }
    /// <summary>流式 Markdown 投影器。</summary>
    public IStreamingMarkdownProjector? StreamingProjector { get; init; }
    /// <summary>issue 引用 owner/repo 上下文。</summary>
    public string? IssueOwnerRepo { get; init; }
    /// <summary>工作区根目录（用于识别 AI 回复中可点击的文件路径）。</summary>
    public string? WorkspaceRoot { get; init; }
    /// <summary>令牌用量记账器。</summary>
    public TokenUsageTracker? TokenUsageTracker { get; init; }
    /// <summary>终端尺寸源。</summary>
    public ITerminalSizeSource? SizeSource { get; init; }
}

/// <summary>Bridge 应用器运行态 — 工具聚合、流式项、正文段缓冲与回合序号。</summary>
internal sealed class ReplBridgeState {
    /// <summary>活动工具聚合组。</summary>
    public ToolGroupAggregator? ActiveToolGroup { get; set; }
    /// <summary>蜂群编队卡片表（按 SwarmId 原地 upsert）。</summary>
    public Dictionary<string, SwarmGroupItem> SwarmGroups { get; } = new(StringComparer.Ordinal);
    /// <summary>活动聚合组渲染项。</summary>
    public CollapsedToolGroupItem? ActiveGroupItem { get; set; }
    /// <summary>小终端塌缩进度项。</summary>
    public CondensedToolProgressItem? CondensedProgressItem { get; set; }
    /// <summary>进行中工具调用计数。</summary>
    public int InProgressToolCallCount { get; set; }
    /// <summary>活动子代理组。</summary>
    public SubagentGroupCoordinator? ActiveSubagentGroup { get; set; }
    /// <summary>活动流式正文项。</summary>
    public StreamingTextItem? StreamingItem { get; set; }
    /// <summary>本轮已定格正文段。</summary>
    public List<IScrollItem> TurnSegments { get; } = [];
    /// <summary>禁用逐字流式时的正文缓冲。</summary>
    public StringBuilder BufferedSegment { get; } = new();
    /// <summary>是否允许逐字流式预览。</summary>
    public required bool AllowStreamingText { get; init; }
    /// <summary>当前逐条工具行。</summary>
    public ToolCallItem? ActiveToolCallItem { get; set; }
    /// <summary>活动工具流式输出项。</summary>
    public ToolStreamingItem? ToolStreamingItem { get; set; }
    /// <summary>进行中工具信息文本。</summary>
    public string? PendingToolInfo { get; set; }
    /// <summary>限时工具超时秒数。</summary>
    public required int ShellTimeoutSeconds { get; init; }
    /// <summary>注入轮次序号。</summary>
    public int PromptRound { get; set; }
}
