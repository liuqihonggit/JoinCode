namespace JoinCode.Abstractions.Tools;

/// <summary>broker 授权请求 — 由工具 exe 或 jcc 启动器发送。</summary>
internal sealed record CliAuthorizationRequest {
    /// <summary>随机会话令牌。</summary>
    public required string Token { get; init; }

    /// <summary>工具组 ID。</summary>
    public required string GroupId { get; init; }

    /// <summary>请求的工具 ID 或别名。</summary>
    public required string ToolId { get; init; }

    /// <summary>承载内嵌策略的镜像路径。</summary>
    public required string PolicyImagePath { get; init; }

    /// <summary>用于策略 executable 校验的可执行文件名。</summary>
    public required string ExecutableName { get; init; }

    /// <summary>已规范化的工具参数。</summary>
    public required Dictionary<string, string> Arguments { get; init; }

    /// <summary>
    /// 只按 agent 作用域判定（host 工具路径）— 宿主工具没有组内嵌策略，
    /// 但仍必须受 AllowedTools/DeniedTools 约束，否则子代理可用 mcp_call 绕过工具域。
    /// </summary>
    public bool ScopeOnly { get; init; }

    /// <summary>读取当前 token 的工具域快照（供 tree/find/help 发现裁剪）；不执行任何工具。</summary>
    public bool ScopeSnapshot { get; init; }

    /// <summary>
    /// 兑换此前签发的单次 grant（执行前必须兑换）；与 <see cref="GrantId"/> 配合使用。
    /// </summary>
    public bool Redeem { get; init; }

    /// <summary>待兑换的 grant 标识（仅 <see cref="Redeem"/> 为 true 时携带）。</summary>
    public GrantId? GrantId { get; init; }
}
