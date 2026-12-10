namespace NativeTui.Host;

/// <summary>
/// TUI 交互模块（M7-3 + TASK103 S14）— 注册 NativeTui 宿主专属交互服务：
/// TuiPermissionBridge（shell 绑定桥，构造注入保证引擎容器与宿主同一实例）+
/// TuiPermissionConfirmationHandler（IPermissionConfirmationHandler 引擎确认入口）+
/// TuiAskBridge + TuiInteractiveService（ask_user_question 原生 TUI 问答对话框，替代 Core 自动首选项占位）。
/// 模块顺序由 <c>resources/app/modules.yaml</c> 的 profile 声明决定；本模块因宿主构造参数由
/// <c>extraModules</c> 注入，排在生成目录之后（覆盖 CoreModule 的自动应答实现）。
/// </summary>
public sealed class TuiInteractionModule(TuiPermissionBridge bridge, TuiAskBridge askBridge) : IAppModule {
    /// <summary>交互桥（宿主构造，引擎容器与 Program 共享同一实例）。</summary>
    public TuiPermissionBridge Bridge { get; } = bridge;

    /// <summary>问答桥（宿主构造，引擎容器与 Program 共享同一实例 — shell 构造后 Bind）。</summary>
    public TuiAskBridge AskBridge { get; } = askBridge;

    /// <summary>注册交互服务。</summary>
    public void ConfigureServices(IServiceCollection services, AppModuleContext context) {
        services.AddSingleton(Bridge);
        services.AddSingleton(AskBridge);
        // IPermissionConfirmationHandler / IInteractiveService 由 services/tui.yaml 的 tui 场景声明（ADR 0180 §6）
        global::Core.DependencyInjection.ServiceRegistration.AddNativeTuiHostScenarioServices(services, "tui");
    }

    /// <summary>异步配置（无异步初始化）。</summary>
    public Task ConfigureAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}
