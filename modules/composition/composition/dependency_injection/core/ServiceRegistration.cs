
namespace Core.DependencyInjection;

public static partial class ServiceRegistration {
    /// <summary>
    /// 注册工作流服务：聚合所有子系统的 DI 注册（核心、文件操作、工具、基础设施、MCP、Bridge、Agent、调度、上下文压缩、Brain、Vault、CodeIndex、新服务、Reasoning）。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <param name="config">工作流配置根对象。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddWorkflowServices(this IServiceCollection services, WorkflowConfig config) {
        // ADR 0178 D5（TASK167）：服务零件清单必须在任何 Add*AutoRegisteredServices 之前加载 ——
        // 生成代码逐条问 ServicePartPolicy.IsEnabled，未加载时恒 true（默认全开）。
        var swParts = PerfTimer.Start("    ServicePartsLoader.LoadAndApply");
        ServicePartsLoader.LoadAndApply();
        swParts?.Stop();

        services.AddSingleton(config);
        services.AddSingleton(config.Provider);
        // TASK104 P1-6：Bash 提示词的沙箱三段式措辞随配置生成；静态快照在启动期注入一次。
        BashToolPrompt.SetSandboxPolicy(config.Sandbox.Enabled, config.Sandbox.AllowUnsandboxedCommands);
        services.AddSingleton(McpToolDispatch.GeneratedToolHandlerRegistration_JoinCode_Composition.SafeToolNames);

        var sw = PerfTimer.Start("    AddJoinCodeCompositionAutoRegisteredServices");
        var countBefore = services.Count;
        services.AddJoinCodeCompositionAutoRegisteredServices();
        sw?.Stop();
        PerfTimer.Mark($"    AddJoinCodeCompositionAutoRegisteredServices: {services.Count - countBefore} services (before={countBefore}, after={services.Count})");
        AddTimed(services, "AddJoinCodeCompositionAutoRegisteredOptions", static s => s.AddJoinCodeCompositionAutoRegisteredOptions());
        AddTimed(services, "AddGuardServices", static s => s.AddGuardServices());
        AddTimed(services, "AddCoreServices", static s => s.AddCoreServices());
        AddTimed(services, "AddFileOperationServices", static s => s.AddFileOperationServices());
        AddTimed(services, "AddToolServices", static s => s.AddToolServices());
        AddTimed(services, "AddInfrastructureServices", static s => s.AddInfrastructureServices());
        AddTimed(services, "AddMcpServices", static s => s.AddMcpServices());
        AddTimed(services, "AddBridgeServices", static s => s.AddBridgeServices());
        AddTimed(services, "AddSchedulingServices", static s => s.AddSchedulingServices());
        AddTimed(services, "AddContextCompressionServices", static s => s.AddContextCompressionServices());
        AddTimed(services, "AddBrainPipelines", static s => s.AddBrainPipelines());
        AddTimed(services, "AddVaultServices", static s => s.AddVaultServices());
        AddTimed(services, "AddCodeIndexServices", static s => s.AddCodeIndexServices(Environment.CurrentDirectory));
        AddTimed(services, "AddNewServices", static s => s.AddNewServices());
        AddTimed(services, "AddReasoning", static s => s.AddReasoning());
        AddTimed(services, "AddAotHandlerRegistry", static s => AotHandlerRegistrations_JoinCode_Composition.AddAotHandlerRegistry(s));
        AddTimed(services, "AddDynamicPluginServices", static s => s.AddDynamicPluginServices());
        services.AddLogging();
        return services;
    }

    private static void AddTimed(IServiceCollection services, string label, Action<IServiceCollection> addServices) {
        var sw = PerfTimer.Start($"    {label}");
        addServices(services);
        sw?.Stop();
    }

    /// <summary>
    /// 注册 AI 工作流服务：在 <see cref="AddWorkflowServices"/> 基础上追加 Kernel + 插件 + Release 模式 Agent 服务。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <param name="config">工作流配置根对象。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddAiWorkflowServices(this IServiceCollection services, WorkflowConfig config) {
        services.AddWorkflowServices(config);

        var sw = PerfTimer.Start("    AddKernelWithPlugins");
        services.AddKernelWithPlugins(config);
        sw?.Stop();

        // IQueryEngine — 由清单声明驱动注册（QueryEngine），无需手动 RegisterAiServices
        sw = PerfTimer.Start("    AddReleaseModeAgentServices");
        services.AddReleaseModeAgentServices();
        sw?.Stop();

        return services;
    }
}