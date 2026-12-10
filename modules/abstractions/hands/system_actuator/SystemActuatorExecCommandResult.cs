namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器命令构建结果
/// </summary>
public sealed record SystemActuatorExecCommandResult {
    /// <summary>
    /// 完整命令字符串（含 shell 初始化、CWD 追踪等）
    /// </summary>
    public required string CommandString { get; init; }

    /// <summary>
    /// CWD 追踪文件路径 — 命令执行后写入当前工作目录
    /// </summary>
    public required string CwdFilePath { get; init; }
}
