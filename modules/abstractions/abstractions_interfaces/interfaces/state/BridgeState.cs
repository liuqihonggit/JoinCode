namespace JoinCode.Abstractions.State;

/// <summary>
/// Bridge 状态
/// </summary>
public sealed record BridgeState {
    /// <summary>
    /// Bridge 生命周期状态
    /// </summary>
    public BridgeLifecycleState Lifecycle { get; init; } = BridgeLifecycleState.Disabled;
}
