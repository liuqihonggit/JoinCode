namespace JoinCode.Abstractions.Models.Agent;

/// <summary>
/// 工具过滤器 — 白名单/黑名单的共享配置类型。
/// <para>空集合表示不限制；Allow 与 Deny 同时存在时由消费方决定优先级（通常 Deny 优先）。</para>
/// </summary>
public sealed record ToolFilter {
    /// <summary>空过滤器（不限制任何工具）。</summary>
    public static ToolFilter Empty { get; } = new();

    /// <summary>允许的工具名列表；为空表示不限制。</summary>
    public List<string> Allowed { get; init; } = [];

    /// <summary>拒绝的工具名列表。</summary>
    public List<string> Denied { get; init; } = [];

    /// <summary>是否为空过滤器（两个列表均无条目）。</summary>
    public bool IsEmpty => Allowed.Count == 0 && Denied.Count == 0;
}