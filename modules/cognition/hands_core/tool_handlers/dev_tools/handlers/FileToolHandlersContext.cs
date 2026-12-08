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

/// <summary>文件工具处理器依赖上下文 — 三组依赖聚合（沙箱/编辑/可观测性）。</summary>
public sealed record FileToolHandlersContext {
    /// <summary>沙箱依赖组。</summary>
    public FileHandlerSandboxGroup Sandbox { get; init; } = new();
    /// <summary>编辑依赖组。</summary>
    public FileHandlerEditGroup Edit { get; init; } = new();
    /// <summary>可观测性依赖组。</summary>
    public FileHandlerObservabilityGroup Observability { get; init; } = new();
    /// <summary>
    /// 从服务提供者构造文件工具处理器上下文，按需获取各依赖组件
    /// </summary>
    /// <param name="sp">服务提供者</param>
    /// <returns>填充了各可选依赖的上下文实例</returns>
    public static FileToolHandlersContext FromServiceProvider(IServiceProvider sp) => new() {
        Sandbox = new FileHandlerSandboxGroup {
            SandboxManager = sp.GetService<ISandboxManager>(),
            TeamMemSecretGuard = sp.GetService<ITeamMemSecretGuard>(),
            WriteDefenseService = sp.GetService<WriteDefenseService>(),
        },
        Edit = new FileHandlerEditGroup {
            FileEditLogic = sp.GetService<FileEditLogic>(),
            SnipLogic = sp.GetService<SnipLogic>(),
            ApplyPatchLogic = sp.GetService<ApplyPatchLogic>(),
            FileOperationConfig = sp.GetService<FileOperationConfig>(),
        },
        Observability = new FileHandlerObservabilityGroup {
            TelemetryService = sp.GetService<ITelemetryService>(),
            FileStateCache = sp.GetService<IFileStateCache>(),
            FileHistoryService = sp.GetService<IFileHistoryService>(),
            LspFileSync = sp.GetService<ILspFileSync>(),
            LspDiagnosticProvider = sp.GetService<ILspDiagnosticProvider>(),
            FileReadListenerRegistry = sp.GetService<IFileReadListenerRegistry>(),
            FileWriteListenerRegistry = sp.GetService<IFileWriteListenerRegistry>(),
            SubAgentContextAccessor = sp.GetService<ISubAgentContextAccessor>(),
        } };
}