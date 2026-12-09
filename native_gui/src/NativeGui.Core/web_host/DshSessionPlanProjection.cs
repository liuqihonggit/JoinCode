namespace JoinCode.Gui.WebHost;

/// <summary>计划模式投影（<c>pending</c> 对齐 DSH：选中值尚未在步骤边界生效时为 true；本宿主立即生效恒 false）</summary>
internal sealed class DshSessionPlanProjection {
    /// <summary>当前是否处于计划模式</summary>
    public bool Active { get; set; }
    /// <summary>是否存在待生效切换</summary>
    public bool Pending { get; set; }
}
