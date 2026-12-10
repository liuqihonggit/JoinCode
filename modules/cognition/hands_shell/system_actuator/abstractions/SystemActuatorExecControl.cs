namespace Services.SystemActuator;

/// <summary>系统执行器执行控制选项 — 超时、自动后台化与沙箱。</summary>
public sealed record SystemActuatorExecControl(
    int? TimeoutMs = null,
    bool ShouldAutoBackground = true,
    bool UseSandbox = false,
    string? SandboxTmpDir = null);