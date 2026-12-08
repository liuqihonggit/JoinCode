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

/// <summary>文件工具 — 编辑/补丁相关依赖组。</summary>
public sealed record FileHandlerEditGroup {
    /// <summary>FileEditLogic 依赖。</summary>
    public FileEditLogic? FileEditLogic { get; init; }
    /// <summary>SnipLogic 依赖。</summary>
    public SnipLogic? SnipLogic { get; init; }
    /// <summary>ApplyPatchLogic 依赖。</summary>
    public ApplyPatchLogic? ApplyPatchLogic { get; init; }
    /// <summary>FileOperationConfig 依赖。</summary>
    public FileOperationConfig? FileOperationConfig { get; init; }
}

/// <summary>文件工具 — 可观测性/状态相关依赖组。</summary>
public sealed record FileHandlerObservabilityGroup {
    /// <summary>TelemetryService 依赖。</summary>
    public ITelemetryService? TelemetryService { get; init; }
    /// <summary>FileStateCache 依赖。</summary>
    public IFileStateCache? FileStateCache { get; init; }
    /// <summary>FileHistoryService 依赖。</summary>
    public IFileHistoryService? FileHistoryService { get; init; }
    /// <summary>LspFileSync 依赖。</summary>
    public ILspFileSync? LspFileSync { get; init; }
    /// <summary>LspDiagnosticProvider 依赖。</summary>
    public ILspDiagnosticProvider? LspDiagnosticProvider { get; init; }
    /// <summary>FileReadListenerRegistry 依赖。</summary>
    public IFileReadListenerRegistry? FileReadListenerRegistry { get; init; }
    /// <summary>FileWriteListenerRegistry 依赖。</summary>
    public IFileWriteListenerRegistry? FileWriteListenerRegistry { get; init; }
    /// <summary>SubAgentContextAccessor 依赖。</summary>
    public ISubAgentContextAccessor? SubAgentContextAccessor { get; init; }
}
