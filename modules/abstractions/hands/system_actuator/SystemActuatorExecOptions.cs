namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器命令构建选项
/// </summary>
public sealed class SystemActuatorExecOptions {
    /// <summary>
    /// 会话 ID — 用于 CWD 追踪文件命名
    /// </summary>
    public required SessionId SessionId { get; init; }

    /// <summary>
    /// 沙箱临时目录
    /// </summary>
    public string? SandboxTmpDir { get; init; }

    /// <summary>
    /// 是否使用沙箱
    /// </summary>
    public bool UseSandbox { get; init; }
}
