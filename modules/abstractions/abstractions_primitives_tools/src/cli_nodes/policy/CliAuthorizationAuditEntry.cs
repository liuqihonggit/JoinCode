namespace JoinCode.Abstractions.Tools;

/// <summary>
/// CLI 授权审计条目 — 每次工具执行判定写一行 JSONL（ADR 0168 阶段 5）。
/// <para>参数只存摘要，避免把文件内容 / token 等敏感值落盘。审计由
/// <see cref="CliAuthorizationEnvironment.AuditLogVariable"/> 显式开启。</para>
/// </summary>
internal sealed record CliAuthorizationAuditEntry {
    /// <summary>UTC 时间戳（ISO 8601）。</summary>
    public required string Timestamp { get; init; }

    /// <summary>来源 agent；token 无效时为空。</summary>
    public AgentId? AgentId { get; init; }

    /// <summary>来源会话。</summary>
    public SessionId? SessionId { get; init; }

    /// <summary>权限模式快照。</summary>
    public string? PermissionMode { get; init; }

    /// <summary>工具组 ID。</summary>
    public required string GroupId { get; init; }

    /// <summary>工具 ID。</summary>
    public required string ToolId { get; init; }

    /// <summary>执行镜像文件名。</summary>
    public required string ExecutableName { get; init; }

    /// <summary>命中的策略 ID；scope-only / 加载失败时为空。</summary>
    public string? PolicyId { get; init; }

    /// <summary>命中的策略版本。</summary>
    public int? PolicyVersion { get; init; }

    /// <summary>规范化参数摘要（SHA-256 十六进制）；无参数时为空。</summary>
    public string? ArgumentDigest { get; init; }

    /// <summary>参数名清单（不含值，避免敏感内容落盘）；无参数时为空。</summary>
    public string[]? ParameterNames { get; init; }

    /// <summary>是否放行。</summary>
    public required bool Allowed { get; init; }

    /// <summary>判定层。</summary>
    public required string Layer { get; init; }

    /// <summary>判定原因。</summary>
    public required string Reason { get; init; }
}
