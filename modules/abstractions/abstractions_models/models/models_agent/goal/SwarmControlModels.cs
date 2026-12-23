namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// 主代理/前端控制蜂群子代理的请求 — action 支持 status/stop/restart/block/unblock。
/// </summary>
public sealed record SwarmControlRequest {
    /// <summary>控制动作。</summary>
    public required string Action { get; init; }
    /// <summary>指定子代理选择器（NodeId、#序号、序号号）；为空时需 all=true。</summary>
    public List<string> NodeIds { get; init; } = [];
    /// <summary>是否选择全部子代理。</summary>
    public bool All { get; init; }
    /// <summary>从选择集合中排除的子代理选择器。</summary>
    public List<string> Except { get; init; } = [];
    /// <summary>停止/重启/屏蔽原因。</summary>
    public string? Reason { get; init; }
}

/// <summary>
/// 蜂群控制结果。
/// </summary>
public sealed record SwarmControlResult {
    /// <summary>操作是否生效。</summary>
    public required bool Success { get; init; }
    /// <summary>人类/模型可读结果说明。</summary>
    public required string Message { get; init; }
    /// <summary>实际影响的子代理编号列表（#序号）。</summary>
    public List<string> AffectedNodeIds { get; init; } = [];

    /// <summary>成功结果。</summary>
    public static SwarmControlResult Ok(string message, List<string>? affected = null) =>
        new() { Success = true, Message = message, AffectedNodeIds = affected ?? [] };

    /// <summary>失败结果。</summary>
    public static SwarmControlResult Fail(string message) =>
        new() { Success = false, Message = message };
}