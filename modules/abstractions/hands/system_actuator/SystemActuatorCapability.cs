namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器能力描述 — 长命缓存，只检测一次
/// 封装执行器的静态属性：类型、路径、版本、编码、DisplayName
/// </summary>
public sealed class SystemActuatorCapability {
    /// <summary>获取系统执行器类型。</summary>
    public required SystemActuatorKind Kind { get; init; }
    /// <summary>获取 Shell 可执行文件路径。</summary>
    public string ShellPath { get; init; } = "";
    /// <summary>获取版本号。</summary>
    public string Version { get; init; } = CommandDangerLevel.Unknown.ToValue();
    /// <summary>获取显示名称。</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>获取是否以分离进程方式运行。</summary>
    public bool Detached { get; init; }
    /// <summary>获取标准输出编码。</summary>
    public Encoding OutputEncoding { get; init; } = Encoding.UTF8;
    /// <summary>获取标准错误编码。</summary>
    public Encoding ErrorEncoding { get; init; } = Encoding.UTF8;

    /// <summary>
    /// 是否为 PowerShell Core (7+) — 仅 PowerShell 类型有值
    /// </summary>
    public bool IsPowerShellCore { get; init; }

    /// <summary>
    /// 转为 SystemActuatorInfo 快照 — 用于提示词注入
    /// </summary>
    public SystemActuatorInfo ToInfo() => new() {
        Kind = Kind,
        DisplayName = DisplayName,
        ShellPath = ShellPath,
        Version = Version,
    };
}
