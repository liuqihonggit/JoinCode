namespace JoinCode.Abstractions.Security.Permission;

/// <summary>
/// 工具调用上下文
/// </summary>
public sealed partial class ToolInvokeContext {
    /// <summary>
    /// 工具名称
    /// </summary>
    public ToolName ToolName { get; }

    /// <summary>
    /// 工具参数
    /// </summary>
    public Dictionary<string, JsonElement> Arguments { get; } = [];

    /// <summary>
    /// 请求ID
    /// </summary>
    public RequestId RequestId { get; }

    /// <summary>
    /// 调用时间
    /// </summary>
    public DateTimeOffset InvokeTime { get; }

    /// <summary>
    /// 创建工具调用上下文
    /// </summary>
    public ToolInvokeContext(ToolName toolName, Dictionary<string, JsonElement>? arguments = null) {
        if (toolName.IsEmpty) throw new ArgumentException("工具名不能为空", nameof(toolName));
        ToolName = toolName;
        Arguments = arguments ?? [];
        RequestId = RequestId.New();
        InvokeTime = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// 创建工具调用上下文（指定请求ID）
    /// </summary>
    public ToolInvokeContext(ToolName toolName, Dictionary<string, JsonElement>? arguments, RequestId requestId) {
        if (toolName.IsEmpty) throw new ArgumentException("工具名不能为空", nameof(toolName));
        ToolName = toolName;
        Arguments = arguments ?? [];
        RequestId = requestId ?? throw new ArgumentNullException(nameof(requestId));
        InvokeTime = DateTimeOffset.UtcNow;
    }
}