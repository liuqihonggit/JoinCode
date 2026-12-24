namespace Core.Bridge;

/// <summary>
/// 服务器控制请求处理器回调集合 — 对齐 TS 端 ServerControlRequestHandlers
/// </summary>
public sealed class ServerControlRequestHandlers {
    /// <summary>传输层实例（用于发送响应）</summary>
    public IReplBridgeTransport? Transport { get; init; }

    /// <summary>当前会话 ID</summary>
    public required SessionId SessionId { get; init; }

    /// <summary>是否仅出站模式（所有可变请求返回错误）</summary>
    public bool OutboundOnly { get; init; }

    /// <summary>中断回调</summary>
    public Action? OnInterrupt { get; init; }

    /// <summary>设置模型回调</summary>
    public Action<string?>? OnSetModel { get; init; }

    /// <summary>设置最大思考令牌数回调</summary>
    public Action<int?>? OnSetMaxThinkingTokens { get; init; }

    /// <summary>
    /// 设置权限模式回调 — 返回裁决结果
    /// 对齐 TS 端: { ok: true } | { ok: false; error: string }
    /// </summary>
    public Func<string, OperationResult>? OnSetPermissionMode { get; init; }
}
