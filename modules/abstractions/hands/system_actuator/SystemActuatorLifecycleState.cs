namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器生命周期状态 — [EnumValue] 由 EnumMetadataGenerator 自动生成映射
/// </summary>
public enum SystemActuatorLifecycleState {
    /// <summary>活跃运行中</summary>
    [EnumValue("active")] Active,
    /// <summary>已后台化，仍占用资源</summary>
    [EnumValue("backgrounded")] Backgrounded,
    /// <summary>已完成，可释放</summary>
    [EnumValue("completed")] Completed,
    /// <summary>已终止</summary>
    [EnumValue("terminated")] Terminated,
}
