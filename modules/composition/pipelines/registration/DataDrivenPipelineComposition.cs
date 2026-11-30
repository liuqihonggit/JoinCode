namespace JoinCode.Pipelines;

/// <summary>
/// 数据驱动管道组装 — 从 YAML Profile 配置组装管道
/// </summary>
public static class DataDrivenPipelineComposition {

    /// <summary>
    /// 注册基础中间件服务 — 包含 CLI 独有聊天中间件、通用泛型中间件
    /// </summary>
    public static IServiceCollection RegisterBaseMiddlewareServices(this IServiceCollection services) {
        services.AddSingleton<ChatTimingMiddleware>();
        services.AddSingleton<ChatErrorHandlingMiddleware>();
        services.AddSingleton<AuditLogMiddleware>();
        services.AddSingleton<TokenBudgetMiddleware>();
        services.AddSingleton<MediaIntentDetector>();
        services.AddSingleton<ModalityValidationMiddleware>();

        services.AddSingleton(sp => new MetricsMiddleware<WebContext>(sp.GetService<ITelemetryService>()));
        services.AddSingleton(sp => new MetricsMiddleware<SkillContext>(sp.GetService<ITelemetryService>()));
        services.AddSingleton(sp => new MetricsMiddleware<CodeContext>(sp.GetService<ITelemetryService>()));

        // TASK126（#40）：dream 是回合结束事件，挂在 StopHookMiddleware 消费的 query_stop_hooks，
        // 不单独增加一层包裹整个查询的中间件。
        //
        // 依赖必须**延迟解析**：McpInitModule 把插件加载后台化（「启动不阻塞等待加载墙钟」），
        // 而本 hook 在首次查询构建管道时就被构造。构造期抓 IDreamFeature 的写法实测稳定失败
        // —— 真机 `jcc -p hi` 打出 [DREAM-AUTO] hook disabled: dream subsystem not registered，
        // 尽管同一份日志里 [CAPS-PLUGIN] dream=load。短会话（单回合 -p）会永久降级。
        // 改为每次 OnStop 尝试解析，成功即缓存（AutoDreamTrigger 持有扫描节流状态，不能每回合新建）。
        //
        // TASK159 — 同一个实例注册两个身份：钩子被宿主当 IQueryStopHook 执行，又要在退出前被当
        // IStopHookBackgroundWork 排空。原来是两个工厂各自 new 一个，排空时看到的是另一个没有
        // 在途任务的对象（等于没排空，-p 的整合照样被掐断）。
        services.AddSingleton(sp => new AutoDreamStopHook(
            () => ResolveAutoDreamTrigger(sp),
            sp.GetService<ILogger<AutoDreamStopHook>>()));
        services.AddSingleton<Core.Query.StopHooks.IQueryStopHook>(sp => sp.GetRequiredService<AutoDreamStopHook>());
        services.AddSingleton<Core.Query.StopHooks.IStopHookBackgroundWork>(sp => sp.GetRequiredService<AutoDreamStopHook>());

        return services;
    }

    /// <summary>
    /// 解析自动整合触发器 —— Dream 插件尚未加载完成时返回 <c>null</c>（hook 降级为「永不触发」，下个回合重试）。
    /// </summary>
    /// <remarks>
    /// 不能只依赖 <c>GetService</c> 的「没注册」判定：构造过程本身也会抛（例如 <c>IChatClient</c> 缺失时
    /// <c>ChatCompletionClient</c> 激活失败）。这里同样兜住，理由与 hook 一致 —— 后台功能不许拖垮回合。
    /// </remarks>
    private static JoinCode.Dream.AutoDreamTrigger? ResolveAutoDreamTrigger(IServiceProvider sp) {
        // 解析本身也要进 try：「没注册」由 GetService 返回 null，但「注册了却激活失败」是抛出来的。
        try {
            var config = ResolveDreamService<JoinCode.Dream.AutoDreamConfig>(sp);
            var feature = ResolveDreamService<JoinCode.Dream.IDreamFeature>(sp);
            var scanner = ResolveDreamService<JoinCode.Dream.Services.ISessionScanner>(sp);
            if (config is null || feature is null || scanner is null) {
                return null;
            }

            return new JoinCode.Dream.AutoDreamTrigger(
                feature,
                scanner,
                config,
                @lock: ResolveDreamService<JoinCode.Dream.Services.ConsolidationLock>(sp),
                logger: sp.GetService<ILogger<JoinCode.Dream.AutoDreamTrigger>>());
        } catch (Exception ex) {
            Diag.WriteLine($"[DREAM-AUTO] hook disabled: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 解析 Dream 服务 —— 先查主容器，再降级到插件宿主自己的容器。
    /// </summary>
    /// <remarks>
    /// Dream 插件由 <c>McpInitModule</c> 后台加载，<c>DreamPlugin.LoadAsync</c> 的服务注册进
    /// <c>WorkflowPluginHost</c> 的**独立** <c>ServiceProvider</c>（<c>_pluginServices.BuildServiceProvider()</c>），
    /// 主容器构建完成后无法再看见它们。真机 <c>jcc -p</c> 实测：<c>[CAPS-PLUGIN] dream=load</c>，
    /// 但本方法每次 <c>GetService</c> 都拿 null，钩子永久停在「等待注册」，自动整合从不触发。
    /// 因此主容器取不到时必须回落到 <c>IPluginManager.GetWorkflowPlugin("Dream")</c> 的插件容器。
    /// </remarks>
    private static T? ResolveDreamService<T>(IServiceProvider sp) where T : class {
        var direct = sp.GetService<T>();
        if (direct is not null) {
            return direct;
        }

        var manager = sp.GetService<Core.Plugins.IPluginManager>();
        if (manager is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: IPluginManager 缺失（{typeof(T).Name}）");
            return null;
        }

        if (manager.GetWorkflowPlugin(JoinCode.Dream.DreamPlugin.PluginName) is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: 插件宿主缺失（{typeof(T).Name}），已加载=[{string.Join(",", manager.LoadedWorkflowPluginNames)}]");
            return null;
        }

        var fromPlugin = manager.GetWorkflowPlugin(JoinCode.Dream.DreamPlugin.PluginName)?.GetService<T>();
        if (fromPlugin is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: 插件容器内缺失 {typeof(T).Name}");
        }
        return fromPlugin;
    }

    /// <summary>
    /// 构建所有节点工厂映射 — (consumerId:nodeId) → 服务实例工厂
    /// 同一节点ID在不同消费点中可能对应不同的泛型实例
    /// </summary>
    public static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildNodeFactories() {
        foreach (var local in BuildLocalNodeFactories()) {
            yield return local;
        }

        // ═══════════════════════════════════════════════════════════
        // 分布式贡献（TASK100）：域内 [NodeFactory] → 生成器静态目录 → 此处转发。
        // 目录由 Composition 持有（本程序集编译闭包看不到全部实现域，实证见 §12.8）。
        // ═══════════════════════════════════════════════════════════
        foreach (var contributed in Core.DependencyInjection.NodeFactoryContribution.Create()) {
            yield return contributed;
        }
    }

    /// <summary>
    /// 构建**本文件显式登记**的节点工厂（不含分布式贡献目录）。
    /// <para>
    /// TASK100 S8（§24.1）：运行期工厂其实是两份来源 —— 本文件显式登记的实例型节点，
    /// 与 <c>[NodeFactory]</c> 生成目录里的声明型节点。两者边界此前没有机器可判的标记，
    /// 于是「新增实例型节点漏登记」只能等运行期静默跳过才发现。
    /// 拆出本方法后，<c>--dump-nodes</c> 能逐键标注来源，门禁据此核对。
    /// </para>
    /// </summary>
    public static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildLocalNodeFactories() {
        // ═══════════════════════════════════════════════════════════
        // chat-pipeline (Stream) — IStreamMiddleware<ChatMiddlewareContext, ChatStreamEvent>
        // ═══════════════════════════════════════════════════════════
        yield return F("chat-pipeline:stream-crash-snapshot-mw", sp => sp.GetRequiredService<StreamCrashSnapshotMiddleware>());
        yield return F("chat-pipeline:stream-rate-limit-mw", sp => CreateStreamRateLimit<ChatMiddlewareContext, ChatStreamEvent>(sp, "chat-pipeline", "stream-rate-limit-mw", 30, 60));
        yield return F("chat-pipeline:chat-error-handling-mw", sp => sp.GetRequiredService<ChatErrorHandlingMiddleware>());
        yield return F("chat-pipeline:chat-timing-mw", sp => sp.GetRequiredService<ChatTimingMiddleware>());
        yield return F("chat-pipeline:token-budget-mw", sp => sp.GetRequiredService<TokenBudgetMiddleware>());
        yield return F("chat-pipeline:modality-validation-mw", sp => sp.GetRequiredService<ModalityValidationMiddleware>());
        yield return F("chat-pipeline:audit-log-mw", sp => sp.GetRequiredService<AuditLogMiddleware>());
        yield return F("chat-pipeline:transcript-persist-mw", sp => sp.GetRequiredService<TranscriptPersistMiddleware>());
        yield return F("chat-pipeline:pre-chat-mw", sp => sp.GetRequiredService<PreChatMiddleware>());
        yield return F("chat-pipeline:query-loop-mw", sp => sp.GetRequiredService<QueryLoopMiddleware>());
        yield return F("chat-pipeline:loop-intervention-mw", sp => sp.GetRequiredService<LoopInterventionMiddleware>());
        yield return F("chat-pipeline:process-usage-mw", sp => sp.GetRequiredService<ProcessUsageMiddleware>());
        yield return F("chat-pipeline:cleanup-injections-mw", sp => sp.GetRequiredService<CleanupInjectionsMiddleware>());
        yield return F("chat-pipeline:save-context-mw", sp => sp.GetRequiredService<SaveContextMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // preprocess-analyze-pipeline / preprocess-prepare-pipeline — IMiddleware<PreprocessContext>
        // ═══════════════════════════════════════════════════════════
        // preprocess-analyze-pipeline — IMiddleware<PreprocessContext>（分析阶段）
        // TASK100 S9（§25）：原来 7 个 preprocess 节点挂在一个消费点上，但生产真正执行的
        // 是 DI 集合自建的两条链（analyze / prepare），profile 声明完全管不到它 ——
        // 实证见 §25.2：注入幽灵节点运行期毫无反应。拆成两个消费点后，真链才受 profile 治理。
        yield return F("preprocess-analyze-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<PreprocessContext>(sp, "preprocess-analyze-pipeline"));
        yield return F("preprocess-analyze-pipeline:keyword-injection-mw", sp => sp.GetRequiredService<KeywordInjectionMiddleware>());
        yield return F("preprocess-analyze-pipeline:synonym-injection-mw", sp => sp.GetRequiredService<SynonymInjectionMiddleware>());

        // preprocess-prepare-pipeline — IMiddleware<PreprocessContext>（准备阶段）
        yield return F("preprocess-prepare-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<PreprocessContext>(sp, "preprocess-prepare-pipeline"));
        yield return F("preprocess-prepare-pipeline:system-prompt-mw", sp => sp.GetRequiredService<SystemPromptMiddleware>());
        // TASK130-A6：SessionStart hook 的 additionalContext。必须紧跟 system-prompt-mw ——
        // 后者每回合先 ClearDynamicSystemMessagesAsync，写在前面的动态消息会被清掉。
        yield return F("preprocess-prepare-pipeline:session-start-context-mw", sp => sp.GetRequiredService<SessionStartContextMiddleware>());
        // TASK127（#42）：查询期自动记忆召回。必须排在 system-prompt-mw 之后 —— 它在自己里面
        // ClearDynamicSystemMessagesAsync，排在前面写的动态消息会被清掉。
        yield return F("preprocess-prepare-pipeline:memory-recall-mw", sp => sp.GetRequiredService<MemoryRecallMiddleware>());
        yield return F("preprocess-prepare-pipeline:reminder-injection-mw", sp => sp.GetRequiredService<ReminderInjectionMiddleware>());
        yield return F("preprocess-prepare-pipeline:tool-listing-injection-mw", sp => sp.GetRequiredService<ToolListingInjectionMiddleware>());
        yield return F("preprocess-prepare-pipeline:lsp-diagnostic-mw", sp => sp.GetRequiredService<LspDiagnosticMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // chatinit-pipeline — IMiddleware<ChatInitContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("chatinit-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<ChatInitContext>(sp, "chatinit-pipeline"));
        yield return F("chatinit-pipeline:context-load-mw", sp => sp.GetRequiredService<ContextLoadMiddleware>());
        yield return F("chatinit-pipeline:cost-restore-mw", sp => sp.GetRequiredService<CostRestoreMiddleware>());
        yield return F("chatinit-pipeline:config-change-start-mw", sp => sp.GetRequiredService<ConfigChangeStartMiddleware>());
        yield return F("chatinit-pipeline:session-start-hook-mw", sp => sp.GetRequiredService<SessionStartHookMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // chatadmin-pipeline — IMiddleware<ChatAdminContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("chatadmin-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<ChatAdminContext>(sp, "chatadmin-pipeline"));
        yield return F("chatadmin-pipeline:session-admin-mw", sp => sp.GetRequiredService<SessionAdminMiddleware>());
        yield return F("chatadmin-pipeline:session-save-mw", sp => sp.GetRequiredService<SessionSaveMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // compact-pipeline — IMiddleware<CompactContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("compact-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<CompactContext>(sp, "compact-pipeline"));
        yield return F("compact-pipeline:compact-hook-mw", sp => sp.GetRequiredService<CompactHookMiddleware>());
        yield return F("compact-pipeline:compact-telemetry-mw", sp => sp.GetRequiredService<CompactTelemetryMiddleware>());
        yield return F("compact-pipeline:context-collapse-mw", sp => sp.GetRequiredService<ContextCollapseMiddleware>());
        yield return F("compact-pipeline:microcompact-mw", sp => sp.GetRequiredService<MicrocompactMiddleware>());
        yield return F("compact-pipeline:session-memory-compact-mw", sp => sp.GetRequiredService<SessionMemoryCompactMiddleware>());
        yield return F("compact-pipeline:reactive-compact-mw", sp => sp.GetRequiredService<ReactiveCompactMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // query-pipeline — IMiddleware<QueryMiddlewareContext>
        // ═══════════════════════════════════════════════════════════
        foreach (var factory in BuildQueryParameterFactories()) {
            yield return factory;
        }
        yield return F("query-pipeline:usd-budget-mw", sp => sp.GetRequiredService<UsdBudgetMiddleware>());
        yield return F("query-pipeline:query-token-budget-mw", sp => sp.GetRequiredService<QueryTokenBudgetMiddleware>());
        yield return F("query-pipeline:cost-tracking-mw", sp => sp.GetRequiredService<CostTrackingMiddleware>());
        yield return F("query-pipeline:diminishing-returns-mw", sp => sp.GetRequiredService<DiminishingReturnsMiddleware>());
        yield return F("query-pipeline:history-snip-mw", sp => sp.GetRequiredService<HistorySnipMiddleware>());
        yield return F("query-pipeline:idle-reminder-mw", sp => sp.GetRequiredService<IdleReminderMiddleware>());
        yield return F("query-pipeline:stop-hook-mw", sp => sp.GetRequiredService<StopHookMiddleware>());
        yield return F("query-pipeline:state-transition-mw", sp => sp.GetRequiredService<StateTransitionMiddleware>());
        yield return F("query-pipeline:content-replacement-mw", sp => sp.GetRequiredService<ContentReplacementMiddleware>());
        yield return F("query-pipeline:pre-request-budget-guard-mw", sp => sp.GetRequiredService<PreRequestBudgetGuardMiddleware>());
        yield return F("query-pipeline:message-dump-mw", sp => sp.GetRequiredService<MessageDumpMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // permission-pipeline — IMiddleware<PermissionCheckContext> (短路)
        // ═══════════════════════════════════════════════════════════
        yield return F("permission-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<PermissionCheckContext>(sp, "permission-pipeline"));
        yield return F("permission-pipeline:bypass-permission-mw", sp => sp.GetRequiredService<BypassPermissionMiddleware>());
        yield return F("permission-pipeline:agent-restriction-mw", sp => sp.GetRequiredService<AgentRestrictionMiddleware>());
        yield return F("permission-pipeline:dangerous-command-mw", sp => sp.GetRequiredService<DangerousCommandProtectionMiddleware>());
        yield return F("permission-pipeline:sandbox-auto-allow-mw", sp => sp.GetRequiredService<SandboxAutoAllowMiddleware>());
        yield return F("permission-pipeline:auto-class-permission-mw", sp => sp.GetRequiredService<AutoClassifierMiddleware>());
        yield return F("permission-pipeline:config-permission-mw", sp => sp.GetRequiredService<ConfigGetOperationMiddleware>());
        yield return F("permission-pipeline:web-fetch-permission-mw", sp => sp.GetRequiredService<WebFetchPermissionMiddleware>());
        yield return F("permission-pipeline:path-deny-permission-mw", sp => sp.GetRequiredService<EarlyPathDenyMiddleware>());
        yield return F("permission-pipeline:tool-list-permission-mw", sp => sp.GetRequiredService<ToolListPermissionMiddleware>());
        yield return F("permission-pipeline:path-permission-mw", sp => sp.GetRequiredService<PathPermissionMiddleware>());
        yield return F("permission-pipeline:dangerous-op-permission-mw", sp => sp.GetRequiredService<DangerousOperationMiddleware>());
        yield return F("permission-pipeline:plan-mode-permission-mw", sp => sp.GetRequiredService<PlanModeMiddleware>());
        yield return F("permission-pipeline:default-permission-mw", sp => sp.GetRequiredService<DefaultResultMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // settings-pipeline — IMiddleware<SettingsContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("settings-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<SettingsContext>(sp, "settings-pipeline"));
        yield return F("settings-pipeline:settings-reload-mw", sp => sp.GetRequiredService<SettingsReloadMiddleware>());
        yield return F("settings-pipeline:effort-level-mw", sp => sp.GetRequiredService<EffortLevelMiddleware>());
        yield return F("settings-pipeline:hook-refresh-mw", sp => sp.GetRequiredService<HookRefreshMiddleware>());
        yield return F("settings-pipeline:permission-cache-mw", sp => sp.GetRequiredService<PermissionCacheMiddleware>());
        yield return F("settings-pipeline:tool-score-settings-mw", sp => sp.GetRequiredService<ToolScoreSettingsMiddleware>());
        yield return F("settings-pipeline:subagent-concurrency-mw", sp => sp.GetRequiredService<SubAgentConcurrencyMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // unified-spawn-pipeline — IMiddleware<UnifiedSpawnContext> (自定义 LoggingScope)
        // ═══════════════════════════════════════════════════════════
        yield return F("unified-spawn-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<UnifiedSpawnContext>(sp, "unified-spawn-pipeline"));
        yield return F("unified-spawn-pipeline:definition-resolution-mw", sp => sp.GetRequiredService<DefinitionResolutionMiddleware>());
        yield return F("unified-spawn-pipeline:prompt-building-mw", sp => sp.GetRequiredService<PromptBuildingMiddleware>());
        yield return F("unified-spawn-pipeline:context-setup-mw", sp => sp.GetRequiredService<ContextSetupMiddleware>());
        yield return F("unified-spawn-pipeline:lifecycle-spawn-mw", sp => sp.GetRequiredService<LifecycleSpawnMiddleware>());
        yield return F("unified-spawn-pipeline:worktree-spawn-mw", sp => sp.GetRequiredService<WorktreeSpawnMiddleware>());
        yield return F("unified-spawn-pipeline:record-context-mw", sp => sp.GetRequiredService<RecordContextMiddleware>());
        yield return F("unified-spawn-pipeline:register-message-mw", sp => sp.GetRequiredService<RegisterMessageMiddleware>());
        yield return F("unified-spawn-pipeline:hook-setup-mw", sp => sp.GetRequiredService<HookSetupMiddleware>());
        yield return F("unified-spawn-pipeline:mcp-setup-mw", sp => sp.GetRequiredService<McpSetupMiddleware>());
        yield return F("unified-spawn-pipeline:permission-routing-mw", sp => sp.GetRequiredService<PermissionRoutingMiddleware>());
        yield return F("unified-spawn-pipeline:teammate-pane-mw", sp => sp.GetRequiredService<TeammatePaneMiddleware>());
        yield return F("unified-spawn-pipeline:metadata-mw", sp => sp.GetRequiredService<MetadataMiddleware>());
        yield return F("unified-spawn-pipeline:transcript-mw", sp => sp.GetRequiredService<TranscriptMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // agent-dispose-pipeline — IMiddleware<AgentDisposeContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("agent-dispose-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<AgentDisposeContext>(sp, "agent-dispose-pipeline"));
        yield return F("agent-dispose-pipeline:dispose-unregister-message-mw", sp => sp.GetRequiredService<DisposeUnregisterMessageMiddleware>());
        yield return F("agent-dispose-pipeline:dispose-worktree-cleanup-mw", sp => sp.GetRequiredService<DisposeWorktreeCleanupMiddleware>());
        yield return F("agent-dispose-pipeline:dispose-shell-tasks-mw", sp => sp.GetRequiredService<DisposeShellTasksMiddleware>());
        yield return F("agent-dispose-pipeline:dispose-pane-mw", sp => sp.GetRequiredService<DisposePaneMiddleware>());
        yield return F("agent-dispose-pipeline:dispose-lifecycle-mw", sp => sp.GetRequiredService<DisposeLifecycleMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // fork-pipeline — IMiddleware<ForkContext> (自定义 LoggingScope)
        // ═══════════════════════════════════════════════════════════
        yield return F("fork-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<ForkContext>(sp, "fork-pipeline"));
        yield return F("fork-pipeline:fork-validation-mw", sp => sp.GetRequiredService<ForkValidationMiddleware>());
        yield return F("fork-pipeline:fork-spawn-mw", sp => sp.GetRequiredService<ForkSpawnMiddleware>());
        yield return F("fork-pipeline:fork-permission-mw", sp => sp.GetRequiredService<ForkPermissionMiddleware>());
        yield return F("fork-pipeline:fork-execution-mw", sp => sp.GetRequiredService<ForkExecutionMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // web-pipeline — IMiddleware<WebContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("web-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<WebContext>(sp, "web-pipeline"));
        yield return F("web-pipeline:web-timeout-mw", sp => CreateTimeout<WebContext>(sp, "web-pipeline", "web-timeout-mw", 30));
        yield return F("web-pipeline:web-retry-mw", sp => CreateRetry<WebContext>(sp, "web-pipeline", "web-retry-mw", 2, ex => ex is HttpRequestException or TimeoutException));
        yield return F("web-pipeline:web-circuit-breaker-mw", sp => CreateCircuitBreaker<WebContext>(sp, "web-pipeline", "web-circuit-breaker-mw", 5, 30));
        yield return F("web-pipeline:web-metrics-mw", sp => sp.GetRequiredService<MetricsMiddleware<WebContext>>());
        yield return F("web-pipeline:web-validation-mw", sp => sp.GetRequiredService<WebValidationMiddleware>());
        yield return F("web-pipeline:web-ssrf-guard-mw", sp => sp.GetRequiredService<WebSsrfGuardMiddleware>());
        yield return F("web-pipeline:web-cache-check-mw", sp => sp.GetRequiredService<WebCacheCheckMiddleware>());
        yield return F("web-pipeline:web-domain-check-mw", sp => sp.GetRequiredService<WebDomainCheckMiddleware>());
        yield return F("web-pipeline:web-fetch-mw", sp => sp.GetRequiredService<WebFetchMiddleware>());
        yield return F("web-pipeline:web-content-processing-mw", sp => sp.GetRequiredService<WebContentProcessingMiddleware>());
        yield return F("web-pipeline:web-cache-write-mw", sp => sp.GetRequiredService<WebCacheWriteMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // shell-pipeline — IMiddleware<ShellPipelineContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("shell-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<ShellPipelineContext>(sp, "shell-pipeline"));
        yield return F("shell-pipeline:shell-timeout-keyword-mw", sp => sp.GetRequiredService<ShellTimeoutKeywordMiddleware>());
        yield return F("shell-pipeline:absolute-timeout-mw", sp => sp.GetRequiredService<AbsoluteTimeoutMiddleware>());
        yield return F("shell-pipeline:shell-validate-mw", sp => sp.GetRequiredService<ShellValidationMiddleware>());
        yield return F("shell-pipeline:shell-intercept-mw", sp => sp.GetRequiredService<ShellCommandInterceptionMiddleware>());
        yield return F("shell-pipeline:shell-path-gate-mw", sp => sp.GetRequiredService<ShellPathGateMiddleware>());
        yield return F("shell-pipeline:shell-classify-mw", sp => sp.GetRequiredService<ShellClassificationMiddleware>());
        yield return F("shell-pipeline:shell-sed-intercept-mw", sp => sp.GetRequiredService<ShellSedInterceptMiddleware>());
        yield return F("shell-pipeline:shell-background-mw", sp => sp.GetRequiredService<ShellBackgroundMiddleware>());
        yield return F("shell-pipeline:shell-build-intercept-mw", sp => sp.GetRequiredService<ShellBuildInterceptMiddleware>());
        yield return F("shell-pipeline:shell-download-hint-mw", sp => sp.GetRequiredService<ShellDownloadHintMiddleware>());
        yield return F("shell-pipeline:shell-execute-mw", sp => sp.GetRequiredService<ShellExecutionMiddleware>());
        yield return F("shell-pipeline:shell-output-mw", sp => sp.GetRequiredService<ShellOutputMiddleware>());
        yield return F("shell-pipeline:shell-perturbation-audit-mw", sp => sp.GetRequiredService<ShellPerturbationAuditMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // skill-pipeline — IMiddleware<SkillContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("skill-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<SkillContext>(sp, "skill-pipeline"));
        yield return F("skill-pipeline:skill-timeout-mw", sp => CreateTimeout<SkillContext>(sp, "skill-pipeline", "skill-timeout-mw", 60));
        yield return F("skill-pipeline:skill-metrics-mw", sp => sp.GetRequiredService<MetricsMiddleware<SkillContext>>());
        yield return F("skill-pipeline:skill-validation-mw", sp => sp.GetRequiredService<SkillValidationMiddleware>());
        yield return F("skill-pipeline:skill-telemetry-mw", sp => sp.GetRequiredService<SkillTelemetryMiddleware>());
        yield return F("skill-pipeline:skill-execution-mw", sp => sp.GetRequiredService<SkillExecutionMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // code-pipeline — IMiddleware<CodeContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("code-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<CodeContext>(sp, "code-pipeline"));
        yield return F("code-pipeline:code-timeout-mw", sp => CreateTimeout<CodeContext>(sp, "code-pipeline", "code-timeout-mw", 120));
        yield return F("code-pipeline:code-cache-mw", sp => sp.GetRequiredService<CodeCacheMiddleware>());
        yield return F("code-pipeline:code-security-mw", sp => sp.GetRequiredService<CodeSecurityMiddleware>());
        yield return F("code-pipeline:code-llm-mw", sp => sp.GetRequiredService<CodeLlmMiddleware>());
        yield return F("code-pipeline:code-sandbox-mw", sp => sp.GetRequiredService<CodeSandboxMiddleware>());
        yield return F("code-pipeline:code-metrics-mw", sp => sp.GetRequiredService<MetricsMiddleware<CodeContext>>());

        // ═══════════════════════════════════════════════════════════
        // dream-pipeline — IMiddleware<DreamContext> (短路)
        // ═══════════════════════════════════════════════════════════
        yield return F("dream-pipeline:crash-snapshot-mw", sp => CreateCrashSnapshot<JoinCode.Dream.Pipeline.DreamContext>(sp, "dream-pipeline"));
        yield return F("dream-pipeline:dream-gate-check-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamGateCheckMiddleware>());
        yield return F("dream-pipeline:dream-session-scan-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamSessionScanMiddleware>());
        yield return F("dream-pipeline:dream-task-register-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamTaskRegisterMiddleware>());
        yield return F("dream-pipeline:dream-prompt-build-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamPromptBuildMiddleware>());
        yield return F("dream-pipeline:dream-llm-consolidate-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamLlmConsolidateMiddleware>());
        yield return F("dream-pipeline:dream-record-turn-mw", sp => sp.GetRequiredService<JoinCode.Dream.Pipeline.DreamRecordTurnMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // tool-execution-pipeline — IMiddleware<ToolExecutionContext> (短路)
        // ═══════════════════════════════════════════════════════════
        yield return F("tool-execution-pipeline:crash-snapshot-mw", sp2 => CreateCrashSnapshotForToolExecution(sp2, "tool-execution-pipeline"));
        yield return F("tool-execution-pipeline:argument-repair-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.ArgumentRepairMiddleware>());
        yield return F("tool-execution-pipeline:required-params-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.RequiredParamsMiddleware>());
        yield return F("tool-execution-pipeline:schema-validation-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.SchemaValidationMiddleware>());
        yield return F("tool-execution-pipeline:agent-restriction-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.AgentRestrictionMiddleware>());
        yield return F("tool-execution-pipeline:permission-check-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.PermissionCheckMiddleware>());
        yield return F("tool-execution-pipeline:pre-tool-use-hook-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.PreToolUseHookMiddleware>());
        yield return F("tool-execution-pipeline:remote-policy-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.RemotePolicyMiddleware>());
        yield return F("tool-execution-pipeline:feature-flag-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.FeatureFlagMiddleware>());
        yield return F("tool-execution-pipeline:on-error-tool-injection-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.OnErrorToolInjectionMiddleware>());
        yield return F("tool-execution-pipeline:tool-health-scoring-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.ToolHealthScoringMiddleware>());
        yield return F("tool-execution-pipeline:tool-fix-hook-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.ToolFixHookMiddleware>());
        yield return F("tool-execution-pipeline:tool-aesthetic-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.ToolAestheticMiddleware>());
        yield return F("tool-execution-pipeline:post-tool-use-hook-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.PostToolUseHookMiddleware>());
        yield return F("tool-execution-pipeline:tool-execution-mw", sp2 => sp2.GetRequiredService<McpToolRegistry.ToolExecutionMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // agent-tool-pipeline — IMiddleware<AgentToolContext>
        // ═══════════════════════════════════════════════════════════
        yield return F("agent-tool-pipeline:agent-validation-mw", sp2 => sp2.GetRequiredService<AgentValidationMiddleware>());
        yield return F("agent-tool-pipeline:agent-fork-mw", sp2 => sp2.GetRequiredService<AgentForkMiddleware>());
        yield return F("agent-tool-pipeline:agent-background-spawn-mw", sp2 => sp2.GetRequiredService<AgentBackgroundSpawnMiddleware>());
        yield return F("agent-tool-pipeline:agent-stream-execution-mw", sp2 => sp2.GetRequiredService<AgentStreamExecutionMiddleware>());
        yield return F("agent-tool-pipeline:agent-handoff-mw", sp2 => sp2.GetRequiredService<AgentHandoffMiddleware>());

        // ═══════════════════════════════════════════════════════════
        // command-dispatch — CommandCategoryNode（按 ChatCommandCategory 分类）
        // ═══════════════════════════════════════════════════════════
        foreach (var category in Enum.GetValues<ChatCommandCategory>()) {
            var categoryId = $"{category.ToValue()}-command";
            yield return F($"command-dispatch:{categoryId}", sp => {
                var registry = sp.GetRequiredService<ChatCommandRegistry>();
                var commands = registry.GetByCategory(category);
                return new CommandCategoryNode(categoryId, category, commands);
            });
        }

        // ═══════════════════════════════════════════════════════════
        // prompt-assembly — PromptSectionCategoryNode（按 PromptSectionGroup 分组）
        // ═══════════════════════════════════════════════════════════
        yield return F("prompt-assembly:always-prompt", sp => {
            var provider = sp.GetRequiredService<ISystemPromptProvider>();
            var sections = provider.GetSections().ToArray();
            return new PromptSectionCategoryNode("always-prompt", PromptSectionGroup.Always, sections);
        });
        yield return F("prompt-assembly:agent-mode-prompt", sp => {
            var sections = PromptSectionRegistration.GetAgentModeSections().ToArray();
            return new PromptSectionCategoryNode("agent-mode-prompt", PromptSectionGroup.AgentMode, sections);
        });
        yield return F("prompt-assembly:coordinator-mode-prompt", sp => {
            var sections = PromptSectionRegistration.GetCoordinatorModeSections().ToArray();
            return new PromptSectionCategoryNode("coordinator-mode-prompt", PromptSectionGroup.CoordinatorMode, sections);
        });

        // ═══════════════════════════════════════════════════════════
        // command-guard-chain — 命令守卫（contract: guard）
        // 顺序取自 profile 的 priority，实现由 DI 收集；这里只负责让节点可见、可校验。
        // ═══════════════════════════════════════════════════════════
        yield return F("command-guard-chain:git-commit-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.GitCommitGuard>());
        yield return F("command-guard-chain:drive-protection-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.DriveProtectionGuard>());
        yield return F("command-guard-chain:cmd-indirect-call-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.CmdIndirectCallGuard>());
        yield return F("command-guard-chain:robocopy-mirror-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.RobocopyMirrorGuard>());
        yield return F("command-guard-chain:heredoc-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.HeredocGuard>());
        yield return F("command-guard-chain:gh-pr-body-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.GhPrBodyGuard>());
        yield return F("command-guard-chain:gh-timeout-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.GhTimeoutGuard>());
        yield return F("command-guard-chain:vpn-route-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Guards.VpnRouteGuard>());

        // ═══════════════════════════════════════════════════════════
        // tool-fix-chain — 工具修正器（contract: guard）
        // ═══════════════════════════════════════════════════════════
        yield return F("tool-fix-chain:gh-pr-body-fix-hook", sp => sp.GetRequiredService<Core.Hooks.Execution.FixHooks.GhPrBodyFixHook>());
        yield return F("tool-fix-chain:json-fix-hook", sp => sp.GetRequiredService<Core.Hooks.Execution.FixHooks.JsonFixHook>());
        yield return F("tool-fix-chain:gh-timeout-fix-hook", sp => sp.GetRequiredService<Core.Hooks.Execution.FixHooks.GhTimeoutFixHook>());

        // ═══════════════════════════════════════════════════════════
        // bash-defense-chain — Bash 防御步骤（contract: guard）
        // 步骤实现在 BashDefenseService 内（薄编排层适配各防御 node），
        // 顺序与开关取自 profile；这里只负责让每一步在 dump 里可见、可校验。
        // ═══════════════════════════════════════════════════════════
        yield return F("bash-defense-chain:dangerous-command", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("dangerous-command"));
        yield return F("bash-defense-chain:strict-parse", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("strict-parse"));
        yield return F("bash-defense-chain:retained-device", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("retained-device"));
        yield return F("bash-defense-chain:redirect-whitelist", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("redirect-whitelist"));
        yield return F("bash-defense-chain:git-push-ci-guard", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("git-push-ci-guard"));
        yield return F("bash-defense-chain:argv-hash", sp => sp.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf("argv-hash"));

    }

    /// <summary>
    /// 注册节点工厂解析器 —— 生产（<see cref="AddDataDrivenPipelines"/>）与测试宿主
    /// （<c>AddTestPipelines</c>）共用这一份组装口径。
    /// <para>
    /// TASK100 S8（§24.2）：过去只吃手写清单，新增 [NodeFactory] 节点若忘了改手写清单，
    /// 门禁与 --dump-nodes 都绿、运行期却静默跳过该中间件。现在以编译期 catalog 为底、
    /// 手写清单为覆盖层（手写优先，保住 22 条参数化工厂的限流/重试参数）。
    /// </para>
    /// <para>
    /// TASK100 S9（§25）：preprocess 两条链改为按 profile 经 <see cref="NodeServiceResolver"/>
    /// 解析后，凡是要装配 <c>IChatPreprocessor</c> 的宿主都必须注册本解析器 —— 否则
    /// profile 声明的节点全部解析不到，链装配直接 fail-fast（测试宿主只注册 NodeRegistry
    /// 就属于这一类缺口，实证见 sync.integration ChatServiceTests）。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器</param>
    /// <returns>已注册解析器的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddNodeServiceResolver(this IServiceCollection services) =>
        services.AddSingleton<NodeServiceResolver>(_ => NodeServiceResolver.BuildWithFallback(
            BuildNodeFactories(),
            Core.DependencyInjection.NodeFactoryContribution.Create()));

    /// <summary>
    /// 数据驱动的管道组装 — 从 YAML Profile 配置组装所有16条管道
    /// </summary>
    /// <param name="services">DI 容器</param>
    /// <param name="profileName">Profile 名称（如 base/headless/sdk/ci）</param>
    public static IServiceCollection AddDataDrivenPipelines(this IServiceCollection services, string profileName) {
        ArgumentException.ThrowIfNullOrEmpty(profileName);

        // 注册基础中间件服务（新旧路径共享）
        services.RegisterBaseMiddlewareServices();

        // 注册 NodeServiceResolver（与测试宿主共用同一口径，见 AddNodeServiceResolver）
        services.AddNodeServiceResolver();

        // 注册 IProfileManager + ResolvedProfile（DSG049: 运行期 Profile 动态切换）
        services.AddSingleton<IProfileManager>(sp => {
            var resolver = sp.GetRequiredService<NodeProfileResolver>();
            var profiles = NodeProfileLoader.LoadFromResources(fileSystem: sp.GetService<IFileSystem>());

            // G6 经验继承：每轮从 profileName 基底重新解析（H₀ 重置红线），
            // 仅当显式设置 JCC_EXPERIENCE_ADOPT 时才叠加匹配经验的 patch。
            // patch 进入 IProfileManager.Current → 被限流等中间件真实消费（非死数据）。
            var fs = sp.GetService<IFileSystem>();
            var adopted = fs is null
                ? []
                : Composition.Improvement.ImprovementStore.LoadAdoptedPatches(fs);

            // TASK098：默认仍走 HarnessComposer（内部已收敛到统一 DeltaComposer 入口），保持 TASK097 零回归。
            ResolvedProfile initial;
            if (Environment.GetEnvironmentVariable("JCC_PROBE") == "1" && adopted.Count > 0) {
                // Probe 门禁显式开启：把经验 patch 包装成 Round delta，用生产限流器跑真实行为对比。
                // FAIL → fail-closed 回 H₀（经验不进生产消费端），绝不因为"检索命中"就信任经验。
                var resolver0 = new NodeProfileResolver(profiles);
                var skeleton = resolver0.Resolve(profileName);
                var deltas = adopted.Select(p => Composition.Improvement.CompositionDelta.FromExperience(p, null, null)).ToArray();
                var handle = Composition.Improvement.DeltaComposer.ComposeSafe(skeleton, deltas);
                var verdict = Composition.Improvement.BehaviorProbe.Compare(skeleton, handle.Current);
                if (verdict.Passed) {
                    initial = handle.Current;
                } else {
                    Console.Error.WriteLine(
                        $"[PROBE-GATE] 启动期行为门禁拒绝经验（JCC_PROBE=1）：{verdict.Reason}" +
                        " 拦截层: DataDrivenPipelineComposition 启动装配。" +
                        " 正确写法: 修正经验 patch 或关闭 JCC_PROBE 回到纯 cue 采纳。");
                    initial = skeleton;
                }
                handle.Dispose(); // 只取 Current 的值对象，不留句柄（组合在本进程长期存活由 IProfileManager 承载）。
            } else {
                // ComposeSafe: patch 与所选 profile 不兼容时 fail-closed 回退干净态，绝不因经验阻断启动。
                initial = Composition.Improvement.HarnessComposer.ComposeSafe(profiles, profileName, adopted);
            }

            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<ProfileManager>();
            return new ProfileManager(resolver, initial, logger);
        });

        // ═══════════════════════════════════════════════════════════8
        // Stream 管道
        // ═══════════════════════════════════════════════════════════

        // Chat 聊天管道 (Stream)
        services.AddSingleton<StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent>>(sp =>
            SubscribeStreamPipelineRebuild(sp,
                BuildStreamPipeline<ChatMiddlewareContext, ChatStreamEvent>(sp, "chat-pipeline"),
                "chat-pipeline"));

        // ═══════════════════════════════════════════════════════════
        // Task 管道
        // ═══════════════════════════════════════════════════════════

        // Preprocess 预处理管道
        // TASK100 S9（§25.4）：这条注册**没有消费方** —— 生产真正跑的 preprocess 链是
        // IChatPreprocessor 内部按 profile 解析的两条链（analyze / prepare）。
        // 留着它等于「注册了但没人注入」的死链，与 §24.8 记的 tool-dispatch 是同一类问题，
        // 只是方向相反（那个没有实现，这个没有消费方）。
        // 两条链的构建见 ServiceRegistration.Brain.cs 的 ResolvePreprocessChainAsync。

        // ChatInit 聊天初始化管道
        services.AddSingleton<MiddlewarePipeline<ChatInitContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<ChatInitContext>(sp, "chatinit-pipeline"),
                "chatinit-pipeline"));

        // ChatAdmin 管理管道
        services.AddSingleton<MiddlewarePipeline<ChatAdminContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<ChatAdminContext>(sp, "chatadmin-pipeline"),
                "chatadmin-pipeline"));

        // Compact 压缩管道
        services.AddSingleton<MiddlewarePipeline<CompactContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<CompactContext>(sp, "compact-pipeline"),
                "compact-pipeline"));

        // Query 查询管道 — 追加引擎固定终点；保留限流等错误的传播语义。
        services.AddSingleton<MiddlewarePipeline<QueryMiddlewareContext>>(BuildQueryPipeline);

        // Permission 权限管道 (短路)
        services.AddSingleton<MiddlewarePipeline<PermissionCheckContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<PermissionCheckContext>(sp, "permission-pipeline",
                    shortCircuit: ctx => ctx.Result is not null),
                "permission-pipeline"));

        // Settings 设置管道
        services.AddSingleton<MiddlewarePipeline<SettingsContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<SettingsContext>(sp, "settings-pipeline"),
                "settings-pipeline"));

        // UnifiedSpawn 统一管道 (自定义 LoggingScope)
        services.AddSingleton<MiddlewarePipeline<UnifiedSpawnContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<UnifiedSpawnContext>(sp, "unified-spawn-pipeline",
                    objectIdSelector: ctx => ctx.Agent?.ObjectId ?? ObjectId.Empty),
                "unified-spawn-pipeline"));

        // AgentDispose 释放管道
        services.AddSingleton<MiddlewarePipeline<AgentDisposeContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<AgentDisposeContext>(sp, "agent-dispose-pipeline"),
                "agent-dispose-pipeline"));

        // Fork 分支管道 (自定义 LoggingScope)
        services.AddSingleton<MiddlewarePipeline<ForkContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<ForkContext>(sp, "fork-pipeline",
                    objectIdSelector: ctx => ctx.Agent?.ObjectId ?? ObjectId.Empty),
                "fork-pipeline"));

        // Web 网页管道
        services.AddSingleton<MiddlewarePipeline<WebContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<WebContext>(sp, "web-pipeline"),
                "web-pipeline"));

        // Shell 命令管道
        services.AddSingleton<MiddlewarePipeline<ShellPipelineContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<ShellPipelineContext>(sp, "shell-pipeline"),
                "shell-pipeline"));

        // Skill 技能管道
        services.AddSingleton<MiddlewarePipeline<SkillContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<SkillContext>(sp, "skill-pipeline"),
                "skill-pipeline"));

        // Code 代码管道
        services.AddSingleton<MiddlewarePipeline<CodeContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<CodeContext>(sp, "code-pipeline"),
                "code-pipeline"));

        // Dream 记忆整合管道 (短路)
        services.AddSingleton<MiddlewarePipeline<JoinCode.Dream.Pipeline.DreamContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<JoinCode.Dream.Pipeline.DreamContext>(sp, "dream-pipeline",
                    shortCircuit: ctx => ctx.Result is not null),
                "dream-pipeline"));

        // ToolExecution 工具执行管道 (短路: ctx.IsShortCircuited)
        services.AddSingleton<MiddlewarePipeline<ToolExecutionContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<ToolExecutionContext>(sp, "tool-execution-pipeline",
                    shortCircuit: ctx => ctx.IsShortCircuited),
                "tool-execution-pipeline"));

        // AgentTool Agent工具管道
        services.AddSingleton<MiddlewarePipeline<AgentToolContext>>(sp =>
            SubscribePipelineRebuild(sp,
                BuildTaskPipeline<AgentToolContext>(sp, "agent-tool-pipeline"),
                "agent-tool-pipeline"));

        return services;
    }

    private const string QueryConsumerId = "query-pipeline";
    private const string QueryRateLimitNodeId = "query-rate-limit-mw";

    // 参数化查询节点以同一份表服务目录登记与运行期解析；重建直接使用事件给出的快照。
    private static readonly FrozenDictionary<string, Func<IServiceProvider, ResolvedProfile, IMiddleware<QueryMiddlewareContext>>> QueryParameterFactories =
        new Dictionary<string, Func<IServiceProvider, ResolvedProfile, IMiddleware<QueryMiddlewareContext>>>(StringComparer.Ordinal) {
            ["crash-snapshot-mw"] = (sp, profile) => CreateCrashSnapshot<QueryMiddlewareContext>(sp, QueryConsumerId, profile),
            [QueryRateLimitNodeId] = (sp, profile) => CreateRateLimit<QueryMiddlewareContext>(sp, QueryConsumerId, QueryRateLimitNodeId, 60, 60, profile),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>登记可由节点目录解析的默认工厂；实际查询装配显式传入目标 profile。</summary>
    private static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildQueryParameterFactories() {
        foreach (var (nodeId, create) in QueryParameterFactories) {
            yield return F(NodeServiceResolver.CombineKey(QueryConsumerId, nodeId),
                sp => create(sp, sp.GetRequiredService<IProfileManager>().Current));
        }
    }

    /// <summary>组装查询链，并在 profile 切换时原子重建中间件委托，不替换引擎。</summary>
    private static MiddlewarePipeline<QueryMiddlewareContext> BuildQueryPipeline(IServiceProvider sp) {
        var manager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        var loggingScope = new LoggingScopeMiddleware<QueryMiddlewareContext>(
            loggerFactory.CreateLogger<LoggingScopeMiddleware<QueryMiddlewareContext>>());

        // 保持旧 QueryEngine 的异常传播语义。通用 WithHooks 安装的 Continue 兜底会吞掉
        // 下游限流或核心异常（外层 CrashSnapshotMiddleware 会重新抛出该异常）。
        var pipeline = new MiddlewarePipeline<QueryMiddlewareContext>(ResolveChain(manager.Current));
        manager.ProfileSwitching += (_, target) => {
            pipeline.Rebuild(ResolveChain(target));
            return ValueTask.CompletedTask;
        };
        return pipeline;

        IEnumerable<IMiddleware<QueryMiddlewareContext>> ResolveChain(ResolvedProfile profile) =>
            ResolveMiddlewares<IMiddleware<QueryMiddlewareContext>>(sp, resolver, profile, QueryConsumerId, loggerFactory,
                    node => QueryParameterFactories.TryGetValue(node.Id, out var create) ? create(sp, profile) : null)
                .Prepend(loggingScope)
                .Append(QueryEngine.QueryCoreMiddleware.Instance);
    }

    /// <summary>
    /// 数据驱动构建 Task 管道 — 从 Profile 解析中间件列表，通过 INodeRegistry 解析实例
    /// </summary>
    private static MiddlewarePipeline<TContext> BuildTaskPipeline<TContext>(
        IServiceProvider sp, string consumerId,
        Func<TContext, bool>? shortCircuit = null,
        Func<TContext, ObjectId>? objectIdSelector = null) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();

        var middlewares = ResolveMiddlewares<IMiddleware<TContext>>(sp, resolver, profile, consumerId, loggerFactory);

        var builder = new PipelineBuilder<TContext>();

        if (objectIdSelector is not null)
            builder.WithLoggingScope(objectIdSelector, loggerFactory);
        else
            builder.WithLoggingScope(loggerFactory);

        if (shortCircuit is not null)
            builder.WithShortCircuit(shortCircuit);

        builder.UseRange(middlewares);
        builder.WithHooks(sp);

        return builder.Build();
    }

    /// <summary>
    /// 数据驱动构建 Stream 管道
    /// </summary>
    private static StreamMiddlewarePipeline<TContext, TEvent> BuildStreamPipeline<TContext, TEvent>(
        IServiceProvider sp, string consumerId) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();

        var middlewares = ResolveMiddlewares<IStreamMiddleware<TContext, TEvent>>(sp, resolver, profile, consumerId, loggerFactory);

        var builder = new StreamPipelineBuilder<TContext, TEvent>()
            .WithLoggingScope(loggerFactory)
            .UseRange(middlewares)
            .WithHooks(sp);

        return builder.Build();
    }

    /// <summary>
    /// 订阅 ProfileSwitching 事件 — Profile 切换后用新中间件列表重建 Task 管道（DSG050）
    /// </summary>
    private static MiddlewarePipeline<TContext> SubscribePipelineRebuild<TContext>(
        IServiceProvider sp, MiddlewarePipeline<TContext> pipeline, string consumerId) {
        var profileManager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        profileManager.ProfileSwitching += (oldProfile, newProfile) => {
            var middlewares = ResolveMiddlewares<IMiddleware<TContext>>(sp, resolver, newProfile, consumerId, loggerFactory);
            pipeline.Rebuild(middlewares);
            return ValueTask.CompletedTask;
        };
        return pipeline;
    }

    /// <summary>
    /// 订阅 ProfileSwitching 事件 — Profile 切换后用新中间件列表重建 Stream 管道（DSG050）
    /// </summary>
    private static StreamMiddlewarePipeline<TContext, TEvent> SubscribeStreamPipelineRebuild<TContext, TEvent>(
        IServiceProvider sp, StreamMiddlewarePipeline<TContext, TEvent> pipeline, string consumerId) {
        var profileManager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        profileManager.ProfileSwitching += (oldProfile, newProfile) => {
            var middlewares = ResolveMiddlewares<IStreamMiddleware<TContext, TEvent>>(sp, resolver, newProfile, consumerId, loggerFactory);
            pipeline.Rebuild(middlewares);
            return ValueTask.CompletedTask;
        };
        return pipeline;
    }

    /// <summary>
    /// 从 Profile + NodeServiceResolver 解析中间件列表，解析失败时记录警告日志
    /// </summary>
    private static List<TMiddleware> ResolveMiddlewares<TMiddleware>(
        IServiceProvider sp, NodeServiceResolver resolver, ResolvedProfile profile, string consumerId,
        ILoggerFactory loggerFactory,
        Func<ResolvedNodeEntry, TMiddleware?>? resolveConfiguredNode = null)
        where TMiddleware : class {
        if (!profile.Consumers.TryGetValue(consumerId, out var consumerConfig))
            throw new InvalidOperationException($"Consumer '{consumerId}' not found in profile '{profile.Name}'");

        var logger = loggerFactory.CreateLogger("DataDrivenPipelineComposition");
        var result = new List<TMiddleware>();
        foreach (var nodeEntry in consumerConfig.Nodes.OrderBy(n => n.Priority)) {
            var configuredMiddleware = resolveConfiguredNode?.Invoke(nodeEntry);
            if (configuredMiddleware is not null) {
                result.Add(configuredMiddleware);
            } else if (resolver.TryResolve<TMiddleware>(consumerId, nodeEntry.Id, sp, out var middleware)) {
                result.Add(middleware);
            } else {
                // TASK100 S8（§24.2 / C2）：过去这里只记一条 Warning 就把中间件静默跳过 ——
                // 在安全域等于「少一道守卫」，现象是放行而非报错，最难查。
                // 现在升级为 fail-fast：消息里给出 consumer:nodeId 与期望类型，直接指向 profile 声明。
                var message =
                    $"中间件装配失败: consumer='{consumerId}', node='{nodeEntry.Id}', " +
                    $"期望类型='{typeof(TMiddleware).Name}' — NodeServiceResolver 找不到匹配工厂。" +
                    "该节点已被 profile 声明但无法实例化（多半是新增 [NodeFactory] 后漏了运行期工厂，" +
                    "或工厂返回的类型与消费点期望不符）。";
                logger.LogError("{Message}", message);
                throw new InvalidOperationException(message);
            }
        }
        // 装配结果可观测：每个 pipeline 实际装上哪些中间件（打点只在 debug 日志下输出）。
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine(
            $"[ORDER] middleware {consumerId}: {string.Join(" > ", result.Select(static m => m.GetType().Name))}");
        return result;
    }

    /// <summary>工厂映射辅助方法</summary>
    private static KeyValuePair<string, Func<IServiceProvider, object>> F(string key, Func<IServiceProvider, object> factory)
        => new(key, factory);

    /// <summary>从 ResolvedProfile 中获取指定消费点中某个节点的 config 字段</summary>
    private static IReadOnlyDictionary<string, string> GetNodeConfig(
        ResolvedProfile profile, string consumerId, string nodeId) {
        if (!profile.Consumers.TryGetValue(consumerId, out var consumerConfig))
            return FrozenDictionary<string, string>.Empty;

        foreach (var node in consumerConfig.Nodes) {
            if (node.Id == nodeId)
                return node.Config;
        }

        return FrozenDictionary<string, string>.Empty;
    }

    /// <summary>从 YAML config 读取 pipeline-name，带默认值回退</summary>
    private static string GetPipelineName(ResolvedProfile profile, string consumerId) {
        var config = GetNodeConfig(profile, consumerId, "crash-snapshot-mw");
        return config.GetValueOrDefault("pipeline-name", consumerId);
    }

    /// <summary>创建 CrashSnapshotMiddleware 实例，pipelineName 从 YAML config 读取</summary>
    private static CrashSnapshotMiddleware<TContext> CreateCrashSnapshot<TContext>(
        IServiceProvider sp, string consumerId, ResolvedProfile? profile = null) {
        profile ??= sp.GetRequiredService<IProfileManager>().Current;
        var pipelineName = GetPipelineName(profile, consumerId);
        var store = sp.GetRequiredService<ICrashSnapshotStore>();
        return new CrashSnapshotMiddleware<TContext>(store, pipelineName);
    }

    /// <summary>创建 CrashSnapshotMiddleware 实例用于 ToolExecution 管道 — 含 isErrorSelector 和 errorMsgSelector</summary>
    private static CrashSnapshotMiddleware<ToolExecutionContext> CreateCrashSnapshotForToolExecution(
        IServiceProvider sp, string consumerId) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var pipelineName = GetPipelineName(profile, consumerId);
        var store = sp.GetRequiredService<ICrashSnapshotStore>();
        return new CrashSnapshotMiddleware<ToolExecutionContext>(
            store, pipelineName,
            contextExtractor: ctx => new CrashExecutionContext {
                ToolName = ctx.ToolName,
                OperationName = pipelineName,
            },
            isErrorSelector: ctx => ctx.Result?.IsError == true,
            errorMsgSelector: ctx => ctx.Result?.GetFirstText());
    }

    /// <summary>从 YAML config 读取 int 参数，带默认值回退</summary>
    private static int GetConfigInt(ResolvedProfile profile, string consumerId, string nodeId, string key, int defaultValue) {
        var config = GetNodeConfig(profile, consumerId, nodeId);
        return config.TryGetValue(key, out var value) && int.TryParse(value, out var result) ? result : defaultValue;
    }

    /// <summary>从 YAML config 读取秒数并转为 TimeSpan，带默认值回退</summary>
    private static TimeSpan GetConfigSeconds(ResolvedProfile profile, string consumerId, string nodeId, string key, int defaultSeconds) {
        var seconds = GetConfigInt(profile, consumerId, nodeId, key, defaultSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>创建 FixedTimeoutMiddleware 实例，timeout 从 YAML config 读取</summary>
    private static FixedTimeoutMiddleware<TContext> CreateTimeout<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var timeout = GetConfigSeconds(profile, consumerId, nodeId, "timeout-seconds", defaultSeconds);
        return new FixedTimeoutMiddleware<TContext>(timeout);
    }

    /// <summary>创建 FixedRateLimitMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedRateLimitMiddleware<TContext> CreateRateLimit<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRequests, int defaultWindowSeconds,
        ResolvedProfile? profile = null) {
        profile ??= sp.GetRequiredService<IProfileManager>().Current;
        var maxRequests = GetConfigInt(profile, consumerId, nodeId, "max-requests", defaultMaxRequests);
        var window = GetConfigSeconds(profile, consumerId, nodeId, "window-seconds", defaultWindowSeconds);
        return new FixedRateLimitMiddleware<TContext>(maxRequests, window);
    }

    /// <summary>创建 FixedStreamRateLimitMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedStreamRateLimitMiddleware<TContext, TEvent> CreateStreamRateLimit<TContext, TEvent>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRequests, int defaultWindowSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var maxRequests = GetConfigInt(profile, consumerId, nodeId, "max-requests", defaultMaxRequests);
        var window = GetConfigSeconds(profile, consumerId, nodeId, "window-seconds", defaultWindowSeconds);
        return new FixedStreamRateLimitMiddleware<TContext, TEvent>(maxRequests, window);
    }

    /// <summary>创建 FixedRetryMiddleware 实例，maxRetries 从 YAML config 读取</summary>
    private static FixedRetryMiddleware<TContext> CreateRetry<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRetries,
        Func<Exception, bool> shouldRetry) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var maxRetries = GetConfigInt(profile, consumerId, nodeId, "max-retries", defaultMaxRetries);
        return new FixedRetryMiddleware<TContext>(maxRetries, shouldRetry);
    }

    /// <summary>创建 FixedCircuitBreakerMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedCircuitBreakerMiddleware<TContext> CreateCircuitBreaker<TContext>(
        IServiceProvider sp, string consumerId, string nodeId,
        int defaultFailureThreshold, int defaultOpenDurationSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var failureThreshold = GetConfigInt(profile, consumerId, nodeId, "failure-threshold", defaultFailureThreshold);
        var openDuration = GetConfigSeconds(profile, consumerId, nodeId, "open-duration-seconds", defaultOpenDurationSeconds);
        return new FixedCircuitBreakerMiddleware<TContext>(failureThreshold, openDuration);
    }
}
