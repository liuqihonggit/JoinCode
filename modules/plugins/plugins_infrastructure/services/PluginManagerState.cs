namespace Core.Plugins;

/// <summary>插件管理器依赖 — 文件系统、模型、日志、服务提供者与审批/遥测的单一持有者。</summary>
internal sealed class PluginManagerDependencies {
    /// <summary>文件系统。</summary>
    public required IFileSystem Fs { get; init; }
    /// <summary>模型客户端。</summary>
    public IChatClient? Kernel { get; init; }
    /// <summary>日志工厂。</summary>
    public ILoggerFactory? LoggerFactory { get; init; }
    /// <summary>文件操作服务。</summary>
    public IFileOperationService? FileOperationService { get; init; }
    /// <summary>命令注册表。</summary>
    public ICommandRegistry? CommandRegistry { get; init; }
    /// <summary>日志记录器。</summary>
    public ILogger<PluginManager>? Logger { get; init; }
    /// <summary>服务提供者。</summary>
    public IServiceProvider? ServiceProvider { get; init; }
    /// <summary>遥测服务。</summary>
    public ITelemetryService? TelemetryService { get; init; }
    /// <summary>插件审批注册表。</summary>
    public PluginApprovalRegistry? ApprovalRegistry { get; init; }
}

/// <summary>插件管理器运行态 — 插件注册表、生命周期、依赖图、资源映射与懒加载组件。</summary>
internal sealed class PluginManagerState {
    /// <summary>插件注册表。</summary>
    public PluginRegistry Plugins { get; init; } = new();
    /// <summary>是否已释放（字段以支持 volatile）。</summary>
    public volatile bool IsDisposed;
    /// <summary>热重载器（懒加载）。</summary>
    public IPluginHotReloader? HotReloader { get; set; }
    /// <summary>插件命令注册表（懒加载）。</summary>
    public IPluginCommandRegistry? PluginCommandRegistry { get; set; }
    /// <summary>插件 Agent 加载器（懒加载）。</summary>
    public IPluginAgentLoader? PluginAgentLoader { get; set; }
    /// <summary>生命周期跟踪器。</summary>
    public required PluginLifecycleTracker LifecycleTracker { get; init; }
    /// <summary>每插件资源 ObjectId 映射（Interlocked CAS，字段）。</summary>
    public ImmutableHamT<string, ImmutableHamT<ObjectType, LongRangeSet>> PluginResourceIds =
        ImmutableHamT<string, ImmutableHamT<ObjectType, LongRangeSet>>.Empty;
    /// <summary>插件黑名单（Interlocked CAS，字段）。</summary>
    public ImmutableHamTSet<string> BlacklistedPlugins = ImmutableHamTSet<string>.Empty;
    /// <summary>插件依赖图。</summary>
    public required PluginDependencyGraph DependencyGraph { get; init; }
    /// <summary>资源引用图（懒加载）。</summary>
    public IResourceReferenceGraph? ReferenceGraph { get; set; }
    /// <summary>资源扫描器（懒加载）。</summary>
    public PluginResourceScanner? ResourceScanner { get; set; }
    /// <summary>事件总线（懒加载）。</summary>
    public IAppEventBus? EventBus { get; set; }
    /// <summary>插件诊断列表（Interlocked CAS，字段）。</summary>
    public ImmutableList<PluginDiagnostic> Diagnostics = ImmutableList<PluginDiagnostic>.Empty;
}
