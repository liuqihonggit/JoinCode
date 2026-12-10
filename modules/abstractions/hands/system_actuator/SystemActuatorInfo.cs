namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器信息快照 — 用于提示词注入，不暴露 ISystemActuator 实例
/// </summary>
public sealed record SystemActuatorInfo {
    /// <summary>获取系统执行器类型。</summary>
    public required SystemActuatorKind Kind { get; init; }
    /// <summary>获取显示名称。</summary>
    public required string DisplayName { get; init; }
    /// <summary>获取 Shell 可执行文件路径。</summary>
    public required string ShellPath { get; init; }
    /// <summary>获取版本号。</summary>
    public required string Version { get; init; }
}
