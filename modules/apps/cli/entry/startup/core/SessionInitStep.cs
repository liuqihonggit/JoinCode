namespace JoinCode.Entry;

/// <summary>
/// 会话初始化中间件 — 创建 CliSession 并初始化
/// </summary>
internal sealed partial class SessionInitStep : ServiceEntity, IMiddleware<StartupContext> {

    /// <summary>
    /// 中间件入口 — 清理旧文件、迁移历史 transcript、激活子代理防护与代码索引、创建并初始化 CliSession 后调用下一环节
    /// </summary>
    /// <param name="context">启动上下文</param>
    /// <param name="next">下一中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(StartupContext context, MiddlewareDelegate<StartupContext> next, CancellationToken ct) {
        var host = context.Host;
        Diag.WriteLine($"[REPO-CASE] audit={JccFeatureFlags.RepoCaseAuditEnabled}");
        Diag.WriteLine($"[GH-ROUTING] dynamic={JccFeatureFlags.GitHubApiDynamicRoutingEnabled} latency={JccFeatureFlags.GitHubApiLatencyRoutingEnabled}");
        Diag.WriteLine($"[META-MEMORY] master={JccFeatureFlags.MetaMemoryEnabled} inject={JccFeatureFlags.MetaMemoryInjectEnabled} writeTool={JccFeatureFlags.MetaMemoryWriteToolEnabled} guard={JccFeatureFlags.MetaMemoryWriteGuardEnabled} maxChars={MetaMemoryContract.GetMaxChars()}");
        await LogMemoryDateDiagnosticsAsync(host).ConfigureAwait(false);
        LogCliPreflight();
        var postSamplingManager = host.Services.GetService<Core.Hooks.Lifecycle.PostSamplingCallbackManager>();
        postSamplingManager?.EnsureAutoRegistered();
        Diag.WriteLine($"[MEMORY-WIRING] master={JccFeatureFlags.MemoryWiringEnabled} rememberSkill={JccFeatureFlags.MemoryWiringRememberSkillEnabled} postSampling={JccFeatureFlags.MemoryWiringPostSamplingEnabled} extractMeta={JccFeatureFlags.MemoryWiringExtractMetaEnabled} memoryCommand={JccFeatureFlags.MemoryWiringMemoryCommandEnabled} dreamPersist={JccFeatureFlags.MemoryWiringDreamPersistEnabled} postSamplingCallbacks={postSamplingManager?.RegisteredCount ?? 0}");

        await EnsureProjectGitExcludeAtStartupAsync(host, ct).ConfigureAwait(false);

        var housekeeping = await RunHousekeepingAsync(host, ct).ConfigureAwait(false);

        var ctxMgr = host.Services.GetRequiredService<IChatContextManager>();
        housekeeping?.CleanupOldImageCaches(ctxMgr.SessionId);
        var smp = host.Services.GetRequiredService<StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent>>();
        var cpm = host.Services.GetRequiredService<ChatPromptManager>();
        var ss = host.Services.GetRequiredService<SessionStats>();
        var srm = host.Services.GetRequiredService<Core.Prompts.SystemReminderManager>();
        var fos = host.Services.GetService<IFileOperationService>();
        var rat = host.Services.GetService<IRemoteAgentTaskExecutor>();
        var treg = host.Services.GetService<IToolRegistry>();
        var alm = host.Services.GetService<JoinCode.Abstractions.Interfaces.IAgentLifecycleManager>();
        var wft = host.Services.GetService<IWorkflowTaskExecutor>();
        var mmt = host.Services.GetService<IMonitorMcpTaskExecutor>();
        var lst = host.Services.GetService<ILocalShellTaskExecutor>();
        var ipt = host.Services.GetService<IInProcessTeammateTaskExecutor>();
        var trd = host.Services.GetService<Core.Scheduling.Runtime.TaskRuntimeDeps>();
        var tr = host.Services.GetService<ITaskRuntime>();
        var ts = host.Services.GetService<ITelemetryService>();
        var tds = host.Services.GetService<ITodoService>();
        var tks = host.Services.GetService<ITaskService>();
        var tir = host.Services.GetRequiredService<Core.Prompts.ToolIdleReminderService>();
        var itd = host.Services.GetRequiredService<IdleToolDetector>();
        var cid = host.Services.GetRequiredService<IChatIdleDetector>();
        var ci = host.Services.GetRequiredService<IChatInitializer>();
        var sam = host.Services.GetRequiredService<SessionAdminMiddleware>();
        var ssm = host.Services.GetRequiredService<SessionSaveMiddleware>();
        var amp = host.Services.GetRequiredService<MiddlewarePipeline<ChatAdminContext>>();
        var goalEngine = host.Services.GetService<IGoalEngine>();
        var cronTaskStore = host.Services.GetService<ICronTaskStore>();

        await StartCronGoalBridgeAsync(host.Services, goalEngine, cronTaskStore, ct).ConfigureAwait(false);

        // CodeIndex 后台异步启动 — 只对交互会话预热（索引快照 1.24s + ONNX 模型 1.21s + KV 租约争用）
        // 非交互（-p / SDK）跳过：工具已在首次使用时 EnsureIndexLoadedAsync，预热纯属白付 3s
        StartCodeIndexServiceBackground(host.Services, ct, context.IsNonInteractive);

        // 显式激活子代理卡死防护纵深防御体系（ADR 0106）— 协调器注册为 Singleton 但无消费方注入，DI 懒创建导致 Start() 永不调用
        ActivateStallDefenseSafely(host);

        var services = Cli.EngineServiceContext.FromServiceProvider(host.Services, goalEngine, cronTaskStore: cronTaskStore, workflowConfig: context.Config);
        // T6：sessionId 同源 — 复用引擎工厂生成的 ID（transcript 落盘已下沉引擎管道，双方必须一致）
        var engineSessionId = context.SessionId ?? host.Services.GetService<IChatContextManager>()?.SessionId;
        context.SessionId = engineSessionId;
        context.Session = await CreateSessionAsync(host, context, services, engineSessionId, ct).ConfigureAwait(false);
        await next(context, ct).ConfigureAwait(false);
    }

    /// <summary>项目记忆索引加载上限告警（对齐 Claude Code 2.1.354）：超 200 行 / 25KB 时启动告警并记诊断。</summary>
    private static async Task LogMemoryIndexCapAsync(IHost host) {
        if (!JccFeatureFlags.MemoryIndexCapWarningEnabled)
            return;
        var fs = host.Services.GetService<IFileSystem>();
        if (fs is null)
            return;
        try {
            var warning = await MemoryIndexCap.DescribeAsync(fs, fs.GetCurrentDirectory()).ConfigureAwait(false);
            if (string.IsNullOrEmpty(warning))
                return;
            Diag.WriteLine($"[MEMORY-INDEX] {warning}");
            if (Cli.TerminalHelper.IsHeadless)
                Console.Error.WriteLine(warning);
            else
                Cli.TerminalHelper.WriteLine(warning);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[MEMORY-INDEX] failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>项目足迹守卫 — CLI 启动时确保项目本地 .jcc/ 被 git 本地 info/exclude 排除，并输出开关诊断（ADR 0258）。</summary>
    private static async Task EnsureProjectGitExcludeAtStartupAsync(IHost host, CancellationToken ct) {
        Diag.WriteLine($"[FOOTPRINT] master={JccFeatureFlags.ProjectFootprintGuardEnabled} gitExclude={JccFeatureFlags.ProjectFootprintGitExcludeEnabled} attribution={JccFeatureFlags.ProjectFootprintAttributionGuardEnabled} worktreeHooks={JccFeatureFlags.ProjectFootprintWorktreeHooksEnabled} constraintHiding={JccFeatureFlags.ProjectFootprintCommitConstraintHidingEnabled}");
        if (!JccFeatureFlags.ProjectFootprintGitExcludeEnabled) return;
        var footprintFs = host.Services.GetService<IFileSystem>();
        if (footprintFs is null) return;
        var footprintChanged = await ProjectGitExcludeGuard.EnsureExcludedAsync(footprintFs, cancellationToken: ct).ConfigureAwait(false);
        if (footprintChanged) Diag.WriteLine("[FOOTPRINT] 已将项目 .jcc/ 写入 git 本地 info/exclude");
    }

    private static async Task<IHousekeepingService?> RunHousekeepingAsync(IHost host, CancellationToken ct) {
        host.Services.GetRequiredService<IPlanModeManager>().CleanupOldPlanFiles();

        var housekeeping = host.Services.GetService<IHousekeepingService>();
        housekeeping?.CleanupOldSessionFiles();

        // 启动清扫残留 worktree（TASK346）：被强杀进程留下的干净临时 worktree 在此回收，不再等 10 分钟后台家政与 30 天阈值
        if (housekeeping is not null && JccFeatureFlags.WorktreeReclaimOnStartupEnabled) {
            try {
                var reclaimed = await housekeeping.CleanupStaleWorktreesAsync(ct).ConfigureAwait(false);
                if (reclaimed > 0) {
                    Diag.WriteLine($"[WORKTREE-RECLAIM] 启动清扫 {reclaimed} 个残留 worktree");
                }
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                Diag.WriteLine($"[WORKTREE-RECLAIM] 启动清扫失败: {ex.Message}");
            }
        }

        // 迁移旧扁平 .json 到每会话子目录(幂等,失败不阻塞启动)
        var transcriptSvc = host.Services.GetService<ITranscriptService>();
        if (transcriptSvc is not null) {
            try {
                await transcriptSvc.MigrateLegacyAsync(ct).ConfigureAwait(false);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                Diag.WriteLine($"[STEP] SessionInit: transcript migration failed: {ex.Message}");
            }
        }
        return housekeeping;
    }

    private static void ActivateStallDefenseSafely(IHost host) {
        try {
            host.Services.GetService<Core.Agents.Coordinator.Liveness.SubAgentStallDefenseCoordinator>();
            Diag.WriteLine("[STEP] SubAgentStallDefenseCoordinator 激活成功");
        } catch (Exception ex) {
            Diag.WriteLine($"[STEP] SubAgentStallDefenseCoordinator 激活失败: {ex.GetType().FullName}: {ex.Message}");
            Diag.WriteLine($"[STEP] StackTrace:\n{ex.StackTrace}");
        }
    }

    private static async Task<CliSession> CreateSessionAsync(
        IHost host, StartupContext context, Cli.EngineServiceContext services, SessionId? engineSessionId, CancellationToken ct) {
        var session = new CliSession(
            host.Services.GetRequiredService<IChatService>(),
            host.Services.GetRequiredService<ICodeService>(),
            host.Services.GetRequiredService<IPlanService>(),
            host.Services.GetRequiredService<IToolRegistry>(),
            host.Services.GetRequiredService<IFileSystem>(),
            services,
            sessionId: engineSessionId,
            agentMode: context.Options.IsNdjsonMode,
            includePartialMessages: context.Options.IncludePartialMessages);
        await session.InitializeAsync(ct).ConfigureAwait(false);
        return session;
    }

    private static async Task StartCronGoalBridgeAsync(IServiceProvider services, IGoalEngine? goalEngine, ICronTaskStore? cronTaskStore, CancellationToken ct) {
        if (goalEngine is null || cronTaskStore is null) return;
        var logger = services.GetService<ILogger<CronGoalBridge>>();
        var agentDefProvider = services.GetService<IAgentDefinitionProvider>();
        await using var bridge = new CronGoalBridge(cronTaskStore, goalEngine, agentDefProvider, logger);
        await bridge.StartAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 后台启动 CodeIndexService — fire-and-forget，不阻塞主启动流程
    /// 工具调用方通过 CodeIndexService.WaitForStartAsync() 等待就绪
    /// 跳过条件: 非交互模式、JCC_SKIP_CODE_INDEX=1、或工作目录在 bin/obj/.git/.xxx 下
    /// </summary>
    /// <param name="services">根容器。</param>
    /// <param name="ct">取消令牌。</param>
    /// <param name="isNonInteractive">是否非交互（<c>-p</c> / SDK）。<see langword="true"/> 时不预热。</param>
    private static void StartCodeIndexServiceBackground(IServiceProvider services, CancellationToken ct, bool isNonInteractive) {
        var codeIndexService = services.GetService<global::Services.CodeIndex.CodeIndexService>();
        if (codeIndexService is null) {
            return;
        }

        if (isNonInteractive) {
            Diag.WriteLine("[STEP] CodeIndex 跳过（非交互模式，首次工具调用时按需加载）");
            return;
        }

        var skipCodeIndex = Environment.GetEnvironmentVariable(JccEnvVar.SkipCodeIndex.ToValue());
        if (skipCodeIndex is "1" or "true" or "yes") {
            Diag.WriteLine("[STEP] CodeIndex 跳过（JCC_SKIP_CODE_INDEX=1）");
            return;
        }

        var workingDir = Environment.CurrentDirectory;
        if (IsInExcludedDirectory(workingDir)) {
            return;
        }

        var startTask = StartCodeIndexServiceAsync(services, ct);
        codeIndexService.SetStartTask(startTask);
    }

    /// <summary>
    /// 显式触发 CodeIndexService.StartAsync — 构造 AST + 启动 FileWatcher
    /// 可剥离设计: 通过 GetService 获取,未注册则跳过;异常不抛出,仅记录到 stderr
    /// </summary>
    private static async Task StartCodeIndexServiceAsync(IServiceProvider services, CancellationToken ct) {
        var codeIndexService = services.GetService<global::Services.CodeIndex.CodeIndexService>();
        if (codeIndexService is null) {
            return;
        }

        try {
            await codeIndexService.StartAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            var logger = services.GetService<ILogger<SessionInitStep>>();
            logger?.LogError(ex, "CodeIndexService.StartAsync failed");
        }
    }

    /// <summary>
    /// 检测路径是否在 bin/obj/.git/.xxx 目录下(按路径段匹配)
    /// 用于跳过 AST 构造: 这些目录无源码,且并行测试时多个 jcc.exe 同时初始化 SQLite 会导致锁竞争
    /// 委托 ExcludedDirectoryCatalog.CodeIndexExcluded — 唯一数据源(消除跨模块重复定义)
    /// </summary>
    private static bool IsInExcludedDirectory(string path)
        => ExcludedDirectoryCatalog.IsInExcludedDirectory(path);

    /// <summary>开机打印记忆时效与 UTC 日期口径开关诊断（ADR 0251 / ADR 0268）。</summary>
    private static async Task LogMemoryDateDiagnosticsAsync(IHost host) {
        Diag.WriteLine($"[MEMORY-FRESHNESS] master={JccFeatureFlags.MemoryFreshnessEnabled} promptNotice={JccFeatureFlags.MemoryFreshnessPromptNoticeEnabled} minAgeDays={FeatureFlagCatalog.GetInt("MemoryFreshness.MinAgeDays")}");
        Diag.WriteLine($"[UTC-DATE-LEDGER] master={JccFeatureFlags.UtcDateLedgerEnabled} dateLineDual={JccFeatureFlags.UtcDateLineDualEnabled} dailyLogAnchor={JccFeatureFlags.UtcDailyLogAnchorEnabled} freshnessCalendarDays={JccFeatureFlags.UtcFreshnessCalendarDaysEnabled}");
        await LogMemoryIndexCapAsync(host).ConfigureAwait(false);
    }

    /// <summary>开机预检：总开关打开时提前探测一次 CLI 组 exe 并打印摘要；关闭时只留一行状态。</summary>
    private static void LogCliPreflight() {
        if (!JccFeatureFlags.CliPreflightEnabled) {
            Diag.WriteLine("[CLI-PREFLIGHT] enabled=false");
            return;
        }
        var snapshot = CliPreflightCatalog.Current;
        var available = snapshot.Groups.Count(group => group.Availability == CliGroupAvailability.Available);
        var hostOnly = snapshot.Groups.Count(group => group.Availability == CliGroupAvailability.HostOnly);
        var missing = snapshot.Groups.Count(group => group.Availability == CliGroupAvailability.Missing);
        Diag.WriteLine($"[CLI-PREFLIGHT] enabled=true prompt={JccFeatureFlags.CliPreflightPromptCatalogEnabled} exeResolution={JccFeatureFlags.CliPreflightExeResolutionEnabled} groups={snapshot.Groups.Count} available={available} hostOnly={hostOnly} missing={missing} conclusive={snapshot.IsConclusive} exe={CliGroupLocator.ExecutableName("jcc-tool-system")}");
        foreach (var probe in snapshot.Groups.Where(group => group.Availability == CliGroupAvailability.Missing))
            Diag.WriteLine($"[CLI-PREFLIGHT] missing group={probe.GroupId} exe={probe.ExecutableName}");
    }
}