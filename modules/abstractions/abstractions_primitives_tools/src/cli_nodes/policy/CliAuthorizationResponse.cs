namespace JoinCode.Abstractions.Tools;

/// <summary>broker 授权响应。</summary>
internal sealed record CliAuthorizationResponse {
    /// <summary>是否允许。</summary>
    public required bool Allowed { get; init; }

    /// <summary>拒绝原因或 allowed。</summary>
    public required string Reason { get; init; }

    /// <summary>判定层。</summary>
    public required string Layer { get; init; }

    /// <summary>作用域允许工具（仅 <see cref="CliAuthorizationRequest.ScopeSnapshot"/> 填充）。</summary>
    public string[]? AllowedTools { get; init; }

    /// <summary>作用域拒绝工具（仅 <see cref="CliAuthorizationRequest.ScopeSnapshot"/> 填充）。</summary>
    public string[]? DeniedTools { get; init; }

    /// <summary>放行时签发的一次性 grant（执行前必须兑换；重放 fail-closed）。</summary>
    public GrantId? GrantId { get; init; }
}
