namespace JoinCode.Abstractions.State;

/// <summary>
/// Bridge 生命周期状态 — 归纳原 IsEnabled/IsConnected 两个 bool 的合法组合
/// <para>消除 IsEnabled=false&amp;IsConnected=true 非法组合，状态唯一数据源</para>
/// </summary>
public enum BridgeLifecycleState {
    /// <summary>未启用 — IsEnabled=false</summary>
    [EnumValue("disabled")] Disabled,
    /// <summary>已启用未连接 — IsEnabled=true, IsConnected=false</summary>
    [EnumValue("enabled")] Enabled,
    /// <summary>已连接 — IsEnabled=true, IsConnected=true</summary>
    [EnumValue("connected")] Connected
}
