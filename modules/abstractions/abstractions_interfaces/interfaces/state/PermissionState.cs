namespace JoinCode.Abstractions.State;

/// <summary>
/// 权限状态
/// </summary>
public sealed record PermissionState {
    /// <summary>
    /// 当前权限模式
    /// </summary>
    public PermissionMode PermissionMode { get; init; } = PermissionMode.Auto;

    /// <summary>
    /// 进入 Plan 模式前保存的权限模式，退出时恢复
    /// 对齐 TS ToolPermissionContext.prePlanMode
    /// </summary>
    public PermissionMode? PrePlanMode { get; init; }

    /// <summary>
    /// 自动批准的工具列表
    /// </summary>
    public ImmutableList<string> AutoApprovedTools { get; init; } = ImmutableList<string>.Empty;

    /// <summary>
    /// 自动拒绝的工具列表
    /// </summary>
    public ImmutableList<string> AutoRejectedTools { get; init; } = ImmutableList<string>.Empty;

    /// <summary>
    /// 待处理的权限请求
    /// </summary>
    public ImmutableList<PermissionRequestState> PendingRequests { get; init; } = ImmutableList<PermissionRequestState>.Empty;

    /// <summary>
    /// 是否可用绕过权限模式
    /// </summary>
    public bool IsBypassPermissionsModeAvailable { get; init; }
}
