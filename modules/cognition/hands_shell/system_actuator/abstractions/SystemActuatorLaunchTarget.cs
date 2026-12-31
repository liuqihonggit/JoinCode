namespace Services.SystemActuator;

/// <summary>系统执行器启动目标 — 命令、工作目录、文件系统与执行器实例。</summary>
public sealed record SystemActuatorLaunchTarget(
    CommandLine Command,
    DirectoryPath WorkingDirectory,
    IFileSystem Fs,
    ISystemActuator Actuator);
