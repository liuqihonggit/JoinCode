namespace JoinCode.Pipelines;

/// <summary>
/// 测试用管道注册 — 全量注册已实现的中间件管道，但刻意排除生产加装的状态性保护：
/// 1) Chat 管道排除 4 个 CLI 专属中间件（ChatTiming/ChatErrorHandling/AuditLog/TokenBudget）
/// 2) 全部管道排除速率限制 / 超时 / 熔断等 Fixed*Guard（避免 Token 预算阻塞与限流抖动导致的测试偶发失败）
/// 3) 关闭 Worktree 隔离（每轮对话结束的采样后回调会 fork 子代理，隔离开启会在测试工作目录所在仓库里真实执行 git worktree add，遗留 worktree-* 分支）
/// 语义与生产 AddDataDrivenPipelines 对齐（洋葱顺序），供测试工程统一调用，消除两套 AddTestPipelines 漂移。
/// </summary>
public static class TestPipelineRegistration {
    /// <summary>
    /// 注册测试用全部管道 — 与生产 AddDataDrivenPipelines 等价但排除状态性修饰中间件
    /// </summary>
    public static IServiceCollection AddTestPipelines(this IServiceCollection services) {
        DisableWorktreeIsolation(services);
        RegisterCoreServices(services);
        RegisterStreamPipelines(services);
        RegisterTaskPreprocessPipelines(services);
        RegisterTaskCompactQueryPipelines(services);
        RegisterTaskPermissionSettingsPipelines(services);
        RegisterTaskSpawnPipelines(services);
        RegisterWebAndShellPipelines(services);
        RegisterRemainingPipelines(services);
        return services;
    }

    /// <summary>
    /// 将已注册的 WorkflowConfig 替换为关闭 Worktree 隔离的副本 — 测试宿主在 cwd 位于真实仓库时，
    /// 采样后回调 fork 的子代理不得触碰宿主 git worktree 与分支。
    /// </summary>
    private static void DisableWorktreeIsolation(IServiceCollection services) {
        for (var i = services.Count - 1; i >= 0; i--) {
            if (services[i].ServiceType != typeof(JoinCode.Abstractions.Configuration.WorkflowConfig)) continue;
            if (services[i].ImplementationInstance is JoinCode.Abstractions.Configuration.WorkflowConfig config) {
                services[i] = ServiceDescriptor.Singleton(
                    typeof(JoinCode.Abstractions.Configuration.WorkflowConfig),
                    config with { EnableWorktreeIsolation = false });
            }

            return;
        }
    }

    private static void RegisterCoreServices(IServiceCollection services) {
        services.AddSingleton<NodeProfileResolver>(sp => {
            var profiles = Composition.NodeRegistry.NodeProfileLoader.LoadFromResources();
            return new Composition.NodeRegistry.NodeProfileResolver(profiles);
        });
        services.AddSingleton<INodeRegistry>(sp => Composition.NodeRegistry.NodeRegistry.Build(sp));
        services.AddSingleton<IProfileManager>(sp => {
            var resolver = sp.GetRequiredService<Composition.NodeRegistry.NodeProfileResolver>();
            var initial = resolver.Resolve("base");
            return new Composition.NodeRegistry.ProfileManager(resolver, initial);
        });
        // TASK100 S9（§25）：preprocess 两条链按 profile 经 NodeServiceResolver 解析。
        // 这里必须与生产 AddDataDrivenPipelines 注册同一份 catalog —— 只注册 NodeRegistry
        // 会让 profile 声明的节点全部解析不到，IChatPreprocessor 装配直接 fail-fast。
        services.AddNodeServiceResolver();

        services.AddSingleton(sp => new MetricsMiddleware<WebContext>(sp.GetService<ITelemetryService>()));
        services.AddSingleton(sp => new MetricsMiddleware<SkillContext>(sp.GetService<ITelemetryService>()));
        services.AddSingleton(sp => new MetricsMiddleware<CodeContext>(sp.GetService<ITelemetryService>()));
    }

    private static void RegisterStreamPipelines(IServiceCollection services) {
        // ═══════════════════════════════════════════════════════════
        // Stream 管道
        // ═══════════════════════════════════════════════════════════

        // Chat 聊天管道 (Stream) — 跳过 4 个 CLI 专属中间件与限流
        services.AddSingleton<StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent>>(sp =>
            new StreamPipelineBuilder<ChatMiddlewareContext, ChatStreamEvent>()
                .Use(sp.GetRequiredService<TranscriptPersistMiddleware>())
                .Use(sp.GetRequiredService<PreChatMiddleware>())
                .Use(sp.GetRequiredService<QueryLoopMiddleware>())
                .Use(sp.GetRequiredService<LoopInterventionMiddleware>())
                .Use(sp.GetRequiredService<ProcessUsageMiddleware>())
                .Use(sp.GetRequiredService<CleanupInjectionsMiddleware>())
                .Use(sp.GetRequiredService<SaveContextMiddleware>())
                .WithHooks(sp)
                .Build());
    }

    private static void RegisterTaskPreprocessPipelines(IServiceCollection services) {
        // ═══════════════════════════════════════════════════════════
        // Task 管道
        // ═══════════════════════════════════════════════════════════

        // Preprocess 预处理管道
        services.AddSingleton<MiddlewarePipeline<PreprocessContext>>(sp =>
            new PipelineBuilder<PreprocessContext>()
                .Use(sp.GetRequiredService<KeywordInjectionMiddleware>())
                .Use(sp.GetRequiredService<SynonymInjectionMiddleware>())
                .Use(sp.GetRequiredService<SystemPromptMiddleware>())
                .Use(sp.GetRequiredService<SessionStartContextMiddleware>())
                .Use(sp.GetRequiredService<ReminderInjectionMiddleware>())
                .Use(sp.GetRequiredService<ToolListingInjectionMiddleware>())
                .Use(sp.GetRequiredService<LspDiagnosticMiddleware>())
                .WithHooks(sp)
                .Build());

        // ChatInit 聊天初始化管道
        services.AddSingleton<MiddlewarePipeline<ChatInitContext>>(sp =>
            new PipelineBuilder<ChatInitContext>()
                .Use(sp.GetRequiredService<ContextLoadMiddleware>())
                .Use(sp.GetRequiredService<CostRestoreMiddleware>())
                .Use(sp.GetRequiredService<ConfigChangeStartMiddleware>())
                .Use(sp.GetRequiredService<SessionStartHookMiddleware>())
                .WithHooks(sp)
                .Build());

        // ChatAdmin 管理管道
        services.AddSingleton<MiddlewarePipeline<ChatAdminContext>>(sp =>
            new PipelineBuilder<ChatAdminContext>()
                .Use(sp.GetRequiredService<SessionAdminMiddleware>())
                .Use(sp.GetRequiredService<SessionSaveMiddleware>())
                .WithHooks(sp)
                .Build());
    }

    private static void RegisterTaskCompactQueryPipelines(IServiceCollection services) {
        // Compact 压缩管道
        services.AddSingleton<MiddlewarePipeline<CompactContext>>(sp =>
            new PipelineBuilder<CompactContext>()
                .Use(sp.GetRequiredService<CompactHookMiddleware>())
                .Use(sp.GetRequiredService<CompactTelemetryMiddleware>())
                .Use(sp.GetRequiredService<ContextCollapseMiddleware>())
                .Use(sp.GetRequiredService<MicrocompactMiddleware>())
                .Use(sp.GetRequiredService<SessionMemoryCompactMiddleware>())
                .Use(sp.GetRequiredService<ReactiveCompactMiddleware>())
                .WithHooks(sp)
                .Build());

        // Query 查询管道 — 排除限流
        services.AddSingleton<MiddlewarePipeline<QueryMiddlewareContext>>(sp =>
            new PipelineBuilder<QueryMiddlewareContext>()
                .Use(sp.GetRequiredService<UsdBudgetMiddleware>())
                .Use(sp.GetRequiredService<QueryTokenBudgetMiddleware>())
                .Use(sp.GetRequiredService<CostTrackingMiddleware>())
                .Use(sp.GetRequiredService<DiminishingReturnsMiddleware>())
                .Use(sp.GetRequiredService<HistorySnipMiddleware>())
                .Use(sp.GetRequiredService<IdleReminderMiddleware>())
                .Use(sp.GetRequiredService<StopHookMiddleware>())
                .Use(sp.GetRequiredService<StateTransitionMiddleware>())
                .Use(sp.GetRequiredService<ContentReplacementMiddleware>())
                .Use(sp.GetRequiredService<PreRequestBudgetGuardMiddleware>())
                .Use(sp.GetRequiredService<MessageDumpMiddleware>())
                .Use(QueryEngine.QueryCoreMiddleware.Instance)
                .Build());
    }

    private static void RegisterTaskPermissionSettingsPipelines(IServiceCollection services) {
        // Permission 权限管道
        services.AddSingleton<MiddlewarePipeline<PermissionCheckContext>>(sp =>
            new PipelineBuilder<PermissionCheckContext>()
                .WithShortCircuit(ctx => ctx.Result is not null)
                .Use(sp.GetRequiredService<BypassPermissionMiddleware>())
                .Use(sp.GetRequiredService<AgentRestrictionMiddleware>())
                .Use(sp.GetRequiredService<DangerousCommandProtectionMiddleware>())
                .Use(sp.GetRequiredService<AutoClassifierMiddleware>())
                .Use(sp.GetRequiredService<ConfigGetOperationMiddleware>())
                .Use(sp.GetRequiredService<WebFetchPermissionMiddleware>())
                .Use(sp.GetRequiredService<EarlyPathDenyMiddleware>())
                .Use(sp.GetRequiredService<ToolListPermissionMiddleware>())
                .Use(sp.GetRequiredService<PathPermissionMiddleware>())
                .Use(sp.GetRequiredService<DangerousOperationMiddleware>())
                .Use(sp.GetRequiredService<PlanModeMiddleware>())
                .Use(sp.GetRequiredService<DefaultResultMiddleware>())
                .WithHooks(sp)
                .Build());

        // Settings 设置管道
        services.AddSingleton<MiddlewarePipeline<SettingsContext>>(sp =>
            new PipelineBuilder<SettingsContext>()
                .Use(sp.GetRequiredService<SettingsReloadMiddleware>())
                .Use(sp.GetRequiredService<EffortLevelMiddleware>())
                .Use(sp.GetRequiredService<HookRefreshMiddleware>())
                .Use(sp.GetRequiredService<PermissionCacheMiddleware>())
                .Use(sp.GetRequiredService<ToolScoreSettingsMiddleware>())
                .Use(sp.GetRequiredService<SubAgentConcurrencyMiddleware>())
                .WithHooks(sp)
                .Build());
    }

    private static void RegisterTaskSpawnPipelines(IServiceCollection services) {
        // UnifiedSpawn 统一管道 — 合并 AgentSpawn + AgentSpawnCoord
        services.AddSingleton<MiddlewarePipeline<UnifiedSpawnContext>>(sp =>
            new PipelineBuilder<UnifiedSpawnContext>()
                .Use(sp.GetRequiredService<DefinitionResolutionMiddleware>())
                .Use(sp.GetRequiredService<PromptBuildingMiddleware>())
                .Use(sp.GetRequiredService<ContextSetupMiddleware>())
                .Use(sp.GetRequiredService<LifecycleSpawnMiddleware>())
                .Use(sp.GetRequiredService<WorktreeSpawnMiddleware>())
                .Use(sp.GetRequiredService<RecordContextMiddleware>())
                .Use(sp.GetRequiredService<RegisterMessageMiddleware>())
                .Use(sp.GetRequiredService<HookSetupMiddleware>())
                .Use(sp.GetRequiredService<McpSetupMiddleware>())
                .Use(sp.GetRequiredService<PermissionRoutingMiddleware>())
                .Use(sp.GetRequiredService<TeammatePaneMiddleware>())
                .Use(sp.GetRequiredService<MetadataMiddleware>())
                .Use(sp.GetRequiredService<TranscriptMiddleware>())
                .WithHooks(sp)
                .Build());

        // AgentDispose 协调层释放管道
        services.AddSingleton<MiddlewarePipeline<AgentDisposeContext>>(sp =>
            new PipelineBuilder<AgentDisposeContext>()
                .Use(sp.GetRequiredService<DisposeUnregisterMessageMiddleware>())
                .Use(sp.GetRequiredService<DisposeWorktreeCleanupMiddleware>())
                .Use(sp.GetRequiredService<DisposeShellTasksMiddleware>())
                .Use(sp.GetRequiredService<DisposePaneMiddleware>())
                .Use(sp.GetRequiredService<DisposeLifecycleMiddleware>())
                .WithHooks(sp)
                .Build());

        // Fork 分支管道
        services.AddSingleton<MiddlewarePipeline<ForkContext>>(sp =>
            new PipelineBuilder<ForkContext>()
                .Use(sp.GetRequiredService<ForkValidationMiddleware>())
                .Use(sp.GetRequiredService<ForkSpawnMiddleware>())
                .Use(sp.GetRequiredService<ForkPermissionMiddleware>())
                .Use(sp.GetRequiredService<ForkExecutionMiddleware>())
                .WithHooks(sp)
                .Build());
    }

    private static void RegisterWebAndShellPipelines(IServiceCollection services) {
        // Web 网页管道
        services.AddSingleton<MiddlewarePipeline<WebContext>>(sp =>
            new PipelineBuilder<WebContext>()
                .Use(sp.GetRequiredService<MetricsMiddleware<WebContext>>())
                .Use(sp.GetRequiredService<WebValidationMiddleware>())
                .Use(sp.GetRequiredService<WebSsrfGuardMiddleware>())
                .Use(sp.GetRequiredService<WebCacheCheckMiddleware>())
                .Use(sp.GetRequiredService<WebDomainCheckMiddleware>())
                .Use(sp.GetRequiredService<WebFetchMiddleware>())
                .Use(sp.GetRequiredService<WebContentProcessingMiddleware>())
                .Use(sp.GetRequiredService<WebCacheWriteMiddleware>())
                .WithHooks(sp)
                .Build());

        // Shell 命令管道
        services.AddSingleton<MiddlewarePipeline<ShellPipelineContext>>(sp =>
            new PipelineBuilder<ShellPipelineContext>()
                .Use(sp.GetRequiredService<ShellTimeoutKeywordMiddleware>())
                .Use(sp.GetRequiredService<AbsoluteTimeoutMiddleware>())
                .Use(sp.GetRequiredService<ShellValidationMiddleware>())
                .Use(sp.GetRequiredService<ShellCommandInterceptionMiddleware>())
                .Use(sp.GetRequiredService<ShellPathGateMiddleware>())
                .Use(sp.GetRequiredService<ShellClassificationMiddleware>())
                .Use(sp.GetRequiredService<ShellSedInterceptMiddleware>())
                .Use(sp.GetRequiredService<ShellBackgroundMiddleware>())
                .Use(sp.GetRequiredService<ShellBuildInterceptMiddleware>())
                .Use(sp.GetRequiredService<ShellDownloadHintMiddleware>())
                .Use(sp.GetRequiredService<ShellExecutionMiddleware>())
                .Use(sp.GetRequiredService<ShellOutputMiddleware>())
                .Use(sp.GetRequiredService<ShellPerturbationAuditMiddleware>())
                .WithHooks(sp)
                .Build());

        // Skill 技能管道
        services.AddSingleton<MiddlewarePipeline<SkillContext>>(sp =>
            new PipelineBuilder<SkillContext>()
                .Use(sp.GetRequiredService<MetricsMiddleware<SkillContext>>())
                .Use(sp.GetRequiredService<SkillValidationMiddleware>())
                .Use(sp.GetRequiredService<SkillTelemetryMiddleware>())
                .Use(sp.GetRequiredService<SkillExecutionMiddleware>())
                .WithHooks(sp)
                .Build());

        // Code 代码管道
        services.AddSingleton<MiddlewarePipeline<CodeContext>>(sp =>
            new PipelineBuilder<CodeContext>()
                .Use(sp.GetRequiredService<CodeCacheMiddleware>())
                .Use(sp.GetRequiredService<CodeSecurityMiddleware>())
                .Use(sp.GetRequiredService<CodeLlmMiddleware>())
                .Use(sp.GetRequiredService<CodeSandboxMiddleware>())
                .Use(sp.GetRequiredService<MetricsMiddleware<CodeContext>>())
                .WithHooks(sp)
                .Build());
    }

    private static void RegisterRemainingPipelines(IServiceCollection services) {
        // Dream 记忆整合管道
        services.AddSingleton<MiddlewarePipeline<JoinCode.Dream.Pipeline.DreamContext>>(sp =>
            new PipelineBuilder<JoinCode.Dream.Pipeline.DreamContext>()
                .WithShortCircuit(ctx => ctx.Result is not null)
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamGateCheckMiddleware>())
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamSessionScanMiddleware>())
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamTaskRegisterMiddleware>())
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamPromptBuildMiddleware>())
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamLlmConsolidateMiddleware>())
                .Use(sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamRecordTurnMiddleware>())
                .WithHooks(sp)
                .Build());

        // ToolExecution 工具执行管道 — 短路: ctx.IsShortCircuited（排除 CrashSnapshot 状态性保护）
        services.AddSingleton<MiddlewarePipeline<ToolExecutionContext>>(sp =>
            new PipelineBuilder<ToolExecutionContext>()
                .WithShortCircuit(ctx => ctx.IsShortCircuited)
                .Use(sp.GetRequiredService<McpToolRegistry.ArgumentRepairMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.DurationConfirmMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.RequiredParamsMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.SchemaValidationMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.AgentRestrictionMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.PermissionCheckMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.PreToolUseHookMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.RemotePolicyMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.FeatureFlagMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.OnErrorToolInjectionMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.ToolHealthScoringMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.ToolFixHookMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.ToolAestheticMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.PostToolUseHookMiddleware>())
                .Use(sp.GetRequiredService<McpToolRegistry.ToolExecutionMiddleware>())
                .WithHooks(sp)
                .Build());

        // AgentTool Agent工具管道
        services.AddSingleton<MiddlewarePipeline<AgentToolContext>>(sp =>
            new PipelineBuilder<AgentToolContext>()
                .Use(sp.GetRequiredService<AgentValidationMiddleware>())
                .Use(sp.GetRequiredService<AgentForkMiddleware>())
                .Use(sp.GetRequiredService<AgentBackgroundSpawnMiddleware>())
                .Use(sp.GetRequiredService<AgentStreamExecutionMiddleware>())
                .Use(sp.GetRequiredService<AgentHandoffMiddleware>())
                .WithHooks(sp)
                .Build());
    }


}