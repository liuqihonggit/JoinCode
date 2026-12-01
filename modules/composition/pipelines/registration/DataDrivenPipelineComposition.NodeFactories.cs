namespace JoinCode.Pipelines;

/// <summary>DataDrivenPipelineComposition — NodeFactories。</summary>
public static partial class DataDrivenPipelineComposition {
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
        // DSG055 P4 — D-ToT 确定性前置检查：priority 150，位于预算记账与 LLM 调用之前
        yield return F("query-pipeline:dtot-precheck-mw", sp => sp.GetRequiredService<DToTPreCheckMiddleware>());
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
}
