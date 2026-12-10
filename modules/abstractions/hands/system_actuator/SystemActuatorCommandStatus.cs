namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器命令状态 — [EnumValue] 由 EnumMetadataGenerator 自动生成映射
/// </summary>
public enum SystemActuatorCommandStatus {
    [EnumValue("running")] Running,
    [EnumValue("backgrounded")] Backgrounded,
    [EnumValue("completed")] Completed,
    [EnumValue("killed")] Killed
}
