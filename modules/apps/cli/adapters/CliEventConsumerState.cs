namespace JoinCode.Adapters;

/// <summary>响应累积器 — 完整响应/思考内容/首 token 标记的单一状态源。</summary>
internal sealed class ResponseAccumulator {
    /// <summary>完整响应文本。</summary>
    public StringBuilder FullResponse { get; } = new();

    /// <summary>思考内容。</summary>
    public StringBuilder ThinkingContent { get; } = new();

    /// <summary>是否已收到首个 token。</summary>
    public bool IsFirstToken { get; set; } = true;

    /// <summary>重置新一轮状态。</summary>
    public void Reset() {
        FullResponse.Clear();
        ThinkingContent.Clear();
        IsFirstToken = true;
    }
}

/// <summary>SDK 会话信息 — system/init 消息所需的一次性会话描述。</summary>
internal sealed class SdkSessionInfo {
    /// <summary>会话 ID（恢复会话时更新）。</summary>
    public SessionId? SessionId { get; set; }

    /// <summary>system/init 是否已发送。</summary>
    public bool SystemInitSent { get; set; }

    /// <summary>可用工具名称列表。</summary>
    public IReadOnlyList<string> Tools { get; init; } = [];

    /// <summary>技能列表。</summary>
    public IReadOnlyList<string> Skills { get; init; } = [];

    /// <summary>可用子代理列表。</summary>
    public IReadOnlyList<string> Agents { get; init; } = [];

    /// <summary>Beta 特性列表。</summary>
    public IReadOnlyList<string> Betas { get; init; } = [];

    /// <summary>斜杠命令列表。</summary>
    public IReadOnlyList<string> SlashCommands { get; init; } = [];

    /// <summary>插件列表。</summary>
    public IReadOnlyList<Cli.Output.SdkPlugin> Plugins { get; init; } = [];

    /// <summary>MCP 服务器列表。</summary>
    public IReadOnlyList<Cli.Output.SdkMcpServer> McpServers { get; init; } = [];

    /// <summary>模型标识。</summary>
    public string? Model { get; init; }

    /// <summary>jcc 版本号。</summary>
    public string? Version { get; init; }

    /// <summary>API Key 来源。</summary>
    public string ApiKeySource { get; init; } = Cli.Output.SdkProtocolDefaults.ApiKeySourceUser;

    /// <summary>输出风格。</summary>
    public string OutputStyle { get; init; } = Cli.Output.SdkProtocolDefaults.OutputStyleDefault;

    /// <summary>快速模式状态。</summary>
    public string? FastModeState { get; init; }

    /// <summary>是否启用 --include-partial-messages。</summary>
    public bool IncludePartialMessages { get; init; }
}

/// <summary>SDK 待发送事件 — 内容块、工具结果、权限拒绝与工具输入的单一状态源。</summary>
internal sealed class SdkPendingEvents {
    /// <summary>待发送内容块。</summary>
    public List<Cli.Output.SdkContentBlock> Blocks { get; } = [];

    /// <summary>待发送工具结果块。</summary>
    public List<Cli.Output.SdkToolResultBlock> ToolResults { get; } = [];

    /// <summary>权限拒绝列表。</summary>
    public List<Cli.Output.SdkPermissionDenial> PermissionDenials { get; } = [];

    /// <summary>工具输入缓存（tool_call_id → 参数）。</summary>
    public Dictionary<ToolCallId, string?> ToolInputs { get; } = [];

    /// <summary>重置新一轮状态。</summary>
    public void Reset() {
        Blocks.Clear();
        ToolResults.Clear();
        PermissionDenials.Clear();
        ToolInputs.Clear();
    }
}