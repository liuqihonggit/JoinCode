namespace Core.DependencyInjection;

/// <summary>
/// 核心服务装配的工厂零件（ADR 0183）——装配由 services/*.yaml 声明，这里只负责「怎么造」。
/// </summary>
public static class CoreParts {
    /// <summary>
    /// 把 <see cref="IOptions{TOptions}"/> 里的 <see cref="FileOperationConfig"/> 摊平成服务实例。
    /// <para>消费者直接注入配置对象，避免各自展开 <see cref="IOptions{TOptions}"/>。</para>
    /// </summary>
    /// <param name="options">已绑定的配置。</param>
    /// <returns>文件操作配置。</returns>
    public static FileOperationConfig CreateFileOperationConfig(IOptions<FileOperationConfig> options) =>
        options.Value;

    /// <summary>
    /// 构造 <see cref="ShellExecutionConfig"/> 并应用环境变量覆盖
    /// （<c>JCC_ABSOLUTE_TIMEOUT_SECONDS</c> / <c>JCC_RESUME_TIMEOUT_SECONDS</c>）。
    /// <para>覆盖逻辑是纯计算 <see cref="ServiceRegistrationConfigValidator.ApplyEnvOverrides"/>，装配代码只负责喂环境变量。</para>
    /// </summary>
    /// <param name="options">已绑定的配置。</param>
    /// <returns>应用覆盖后的配置。</returns>
    public static ShellExecutionConfig CreateShellExecutionConfig(IOptions<ShellExecutionConfig> options) =>
        ServiceRegistrationConfigValidator.ApplyEnvOverrides(
            options.Value,
            Environment.GetEnvironmentVariable(JccEnvVar.AbsoluteTimeoutSeconds.ToValue()),
            Environment.GetEnvironmentVariable(JccEnvVar.ResumeTimeoutSeconds.ToValue()));

    /// <summary>
    /// 查询引擎默认配置 — 原先以 <c>Options.Create(new QueryEngineConfig())</c> 直接注册（ADR 0183 批次⑧）。
    /// </summary>
    /// <returns>包住默认配置的 <see cref="IOptions{TOptions}"/>。</returns>
    public static IOptions<Configuration.QueryEngineConfig> CreateQueryEngineOptions() =>
        Options.Create(new Configuration.QueryEngineConfig());

    /// <summary>
    /// 工作流配置的 <see cref="IOptions{TOptions}"/> 包装 — 原先以 <c>Options.Create(config)</c> 直接注册（ADR 0183）。
    /// </summary>
    /// <param name="config">启动期构建的工作流配置。</param>
    /// <returns>包住工作流配置的 <see cref="IOptions{TOptions}"/>。</returns>
    public static IOptions<WorkflowConfig> CreateWorkflowOptions(WorkflowConfig config) => Options.Create(config);

    /// <summary>
    /// 活跃运行时时钟（ADR 0177）— SessionToolMap 监控 tick 推进，ToolTaskHost 复用同一实例。
    /// </summary>
    /// <returns>活跃运行时时钟。</returns>
    public static IActiveRuntimeClock CreateActiveRuntimeClock() => new ActiveRuntimeClock();

    /// <summary>
    /// 只读命令探测委托 — 供 QueryEngine 分类器判定 Bash/PowerShell 并行安全（ADR 0160）。
    /// </summary>
    /// <param name="services">容器；探测器缺失时返回恒 false 的委托。</param>
    /// <returns>只读命中判定委托。</returns>
    public static ReadOnlyCommandProbe CreateReadOnlyCommandProbe(IServiceProvider services) {
        var detector = services.GetService<IReadOnlyCommandDetector>();
        return command => detector is not null
            && detector.CheckReadOnlyConstraints(command).Behavior == PermissionBehavior.Allow;
    }

    /// <summary>
    /// 节点 profile 解析器 — 从资源加载 profile 声明（DSG048）。
    /// </summary>
    /// <param name="services">容器；文件系统缺失时按默认资源加载。</param>
    /// <returns>节点 profile 解析器。</returns>
    public static NodeProfileResolver CreateNodeProfileResolver(IServiceProvider services) {
        var profiles = NodeProfileLoader.LoadFromResources(fileSystem: services.GetService<IFileSystem>());
        return new NodeProfileResolver(profiles);
    }

    /// <summary>
    /// 节点注册表 — 按 profile 与节点工厂构建（DSG048）。
    /// </summary>
    /// <param name="services">容器。</param>
    /// <returns>节点注册表。</returns>
    public static INodeRegistry CreateNodeRegistry(IServiceProvider services) =>
        NodeRegistry.Build(services);

    /// <summary>
    /// LLM 供应商启用集合 — 装配层读 profile 后注入（TASK100 S3）。
    /// <para>LLM 层只认「启用集合」这一纯数据契约，不需要认识 IProfileManager。</para>
    /// </summary>
    /// <param name="services">容器；无 profile 时全开。</param>
    /// <returns>供应商启用声明。</returns>
    public static Api.LLM.QueryServices.Nodes.LlmProviderDeclaration CreateLlmProviderDeclaration(IServiceProvider services) {
        var profiles = services.GetService<JoinCode.Abstractions.Composition.IProfileManager>();
        if (profiles is null)
            return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.AllEnabled;

        var consumerId = Api.LLM.QueryServices.Nodes.LlmProviderNodes.ConsumerId;
        if (!profiles.Current.Consumers.TryGetValue(consumerId, out var consumer) || consumer.Nodes.Count == 0)
            return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.AllEnabled;

        var declaredIds = consumer.Nodes.Select(static node => node.Id).ToArray();
        Diag.WriteLine($"[LLM] provider declaration from profile '{consumerId}': {string.Join(", ", declaredIds)}");
        return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.FromDeclaredIds(declaredIds);
    }

    /// <summary>
    /// 角色启用集合 — 装配层读 profile 后注入（TASK100 S3，role 契约，同 role+variant 互斥）。
    /// </summary>
    /// <param name="services">容器；无 profile 时全开。</param>
    /// <returns>角色启用声明。</returns>
    public static JoinCode.Abstractions.Models.Agent.AgentRoleDeclaration CreateAgentRoleDeclaration(IServiceProvider services) {
        var profiles = services.GetService<JoinCode.Abstractions.Composition.IProfileManager>();
        if (profiles is null)
            return JoinCode.Abstractions.Models.Agent.AgentRoleDeclaration.AllEnabled;

        var consumerId = JoinCode.Abstractions.Models.Agent.AgentRoleDeclaration.ConsumerId;
        if (!profiles.Current.Consumers.TryGetValue(consumerId, out var consumer) || consumer.Nodes.Count == 0)
            return JoinCode.Abstractions.Models.Agent.AgentRoleDeclaration.AllEnabled;

        var declaredIds = consumer.Nodes.Select(static node => node.Id).ToArray();
        Diag.WriteLine($"[ROLES] declaration from profile '{consumerId}': {string.Join(", ", declaredIds)}");
        return JoinCode.Abstractions.Models.Agent.AgentRoleDeclaration.FromDeclaredIds(declaredIds);
    }
}
