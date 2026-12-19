namespace Tools.Handlers;

/// <summary>文件工具处理器依赖上下文 — 三组依赖聚合（沙箱/编辑/可观测性）。</summary>
public sealed record FileToolHandlersContext {
    /// <summary>沙箱依赖组。</summary>
    public FileHandlerSandboxGroup Sandbox { get; init; } = new();
    /// <summary>编辑依赖组。</summary>
    public FileHandlerEditGroup Edit { get; init; } = new();
    /// <summary>可观测性依赖组。</summary>
    public FileHandlerObservabilityGroup Observability { get; init; } = new();
    /// <summary>删除主管（无人值守审核）；null 时按不可用回落（结构化删除放行）。</summary>
    public IDeletionSupervisor? DeletionSupervisor { get; init; }
    /// <summary>删除闸门策略链（DI 注入 YAML 零件）；null 时用内置默认链（ADR 0228）。</summary>
    public DeletionGateChain? DeletionGateChain { get; init; }
    /// <summary>删除事实提供者（DI 注入）；null 时按当前文件系统现场构造。</summary>
    public IDeletionFactsProvider? DeletionFactsProvider { get; init; }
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
        },
        DeletionSupervisor = sp.GetService<IDeletionSupervisor>(),
        DeletionGateChain = sp.GetService<DeletionGateChain>(),
        DeletionFactsProvider = sp.GetService<IDeletionFactsProvider>(),
    };
}