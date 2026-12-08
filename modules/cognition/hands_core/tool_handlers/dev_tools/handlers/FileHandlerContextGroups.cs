namespace Tools.Handlers;

/// <summary>文件工具 — 沙箱相关依赖组。</summary>
public sealed record FileHandlerSandboxGroup {
    /// <summary>SandboxManager 依赖。</summary>
    public ISandboxManager? SandboxManager { get; init; }
    /// <summary>TeamMemSecretGuard 依赖。</summary>
    public ITeamMemSecretGuard? TeamMemSecretGuard { get; init; }
    /// <summary>WriteDefenseService 依赖。</summary>
    public WriteDefenseService? WriteDefenseService { get; init; }
}
