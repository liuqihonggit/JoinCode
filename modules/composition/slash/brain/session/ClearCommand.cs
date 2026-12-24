
namespace JoinCode.ChatCommands;

/// <summary>
/// /clear 命令 - 清空聊天历史并清屏
/// 对齐 TS: src/commands/clear/clear.ts + conversation.ts + caches.ts
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Clear, Description = "清空聊天历史并释放上下文", Usage = "/clear", Aliases = ["reset", "new", "cls"], Category = ChatCommandCategory.Session, IsAvailableWithoutLogin = true)]
public sealed partial class ClearCommand : ChatCommandBase {
    private readonly ILogger<ClearCommand>? _logger;

    /// <summary>命令名称。</summary>
    public override string Name => ChatCommandNameEnumConstants.Clear;
    /// <summary>命令描述。</summary>
    public override string Description => "清空聊天历史并释放上下文";
    /// <summary>命令用法提示。</summary>
    public override string Usage => "/clear";
    /// <summary>命令别名列表。</summary>
    public override string[] Aliases => new[] { "reset", "new", "cls" };
    /// <summary>命令参数提示文本。</summary>
    public override string ArgumentHint => string.Empty;

    /// <summary>
    /// 构造清空命令实例。
    /// </summary>
    /// <param name="logger">可选的日志记录器。</param>
    public ClearCommand(ILogger<ClearCommand>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 执行 /clear 命令，清空聊天历史、清屏并释放会话相关缓存与上下文资源。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>表示异步操作的任务，承载命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = GetSplitArgs(context);
        if (args.Length == 1 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("清空当前会话聊天历史并释放上下文");
            return ChatCommandResult.Continue();
        }
        if (args.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args)}。用法: /clear{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        var oldSessionId = context.SessionId;
        await RunSessionEndHooksAsync(context, oldSessionId).ConfigureAwait(false);
        CancelOldSessionBackgroundTasks(context, oldSessionId);
        var newSessionId = await SwitchSessionEpochAsync(context, oldSessionId).ConfigureAwait(false);
        await RunSessionStartHooksAsync(context, newSessionId).ConfigureAwait(false);
        GetOptionalService<ISessionStartHookState>(context)?.MarkRan(newSessionId);
        context.ClearScreen?.Invoke();
        await ClearSessionCachesAsync(context).ConfigureAwait(false);
        await ClearAuxiliaryStoresAsync(context, oldSessionId).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Success}聊天历史已清空，上下文已释放{AnsiStyleEnumConstants.Reset}");
        return ChatCommandResult.Continue();
    }

    private async Task RunSessionEndHooksAsync(ChatCommandContext context, SessionId oldSessionId) {
        var orchestrator = GetOptionalService<IHookOrchestrator>(context);
        if (orchestrator is null) return;
        try {
            var payload = new Dictionary<string, JsonElement> {
                ["source"] = JsonElementHelper.FromString("clear"),
                ["session_id"] = JsonElementHelper.FromString(oldSessionId.Value),
            };
            await foreach (var _ in orchestrator.ExecuteHooksAsync(HookEvent.SessionEnd, payload, sessionId: oldSessionId, cancellationToken: context.CancellationToken).ConfigureAwait(false)) { }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "SessionEnd hook 执行失败，继续清除");
        }
    }

    /// <summary>会话翻页前清理旧会话的后台任务与看门狗状态（ADR 0227）— 旧会话结束后不再需要托管结果。</summary>
    private void CancelOldSessionBackgroundTasks(ChatCommandContext context, SessionId oldSessionId) {
        if (oldSessionId.IsEmpty)
            return;
        var host = GetOptionalService<IToolTaskHost>(context);
        if (host is null)
            return;
        var cancelled = host.CancelSession(oldSessionId);
        GetOptionalService<IToolTaskWatchdogMonitor>(context)?.ClearSession(oldSessionId);
        _logger?.LogInformation("[WATCHDOG] 会话翻页清理旧会话后台任务 {SessionId} cancelled={Count}", oldSessionId, cancelled);
    }

    private async Task<SessionId> SwitchSessionEpochAsync(ChatCommandContext context, SessionId oldSessionId) {
        var contextManager = GetOptionalService<IChatContextManager>(context);
        if (contextManager is null) {
            await context.GetCommandServices().ChatService.ClearHistoryAsync(context.CancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("聊天历史已清空（无 IChatContextManager，降级为清内存）");
            return oldSessionId;
        }
        var newSessionId = await SessionEpochSwitcher.BeginNewAsync(
            contextManager, GetOptionalService<ITranscriptService>(context),
            new SessionEpochOptions { ProjectPath = Environment.CurrentDirectory, ReleaseOldBucket = false },
            _logger, context.CancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("会话已翻页 {Old} → {New}", oldSessionId, newSessionId);
        return SessionId.From(newSessionId);
    }

    private async Task RunSessionStartHooksAsync(ChatCommandContext context, SessionId newSessionId) {
        var sessionStartManager = GetOptionalService<ISessionStartHookManager>(context);
        if (sessionStartManager is null) return;
        try {
            await sessionStartManager.OnSessionStartAsync(new SessionStartHookContext {
                SessionId = newSessionId, Source = "clear",
            }, context.CancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "SessionStart hook 执行失败（清除后）");
        }
    }

    private async Task ClearAuxiliaryStoresAsync(ChatCommandContext context, SessionId oldSessionId) {
        var thinkingStore = context.GetCommandServices().ThinkingStore;
        if (thinkingStore is not null) {
            try { await thinkingStore.ClearAsync(oldSessionId, context.CancellationToken).ConfigureAwait(false); }
            catch (Exception ex) { _logger?.LogWarning(ex, "思考存储清除失败"); }
        }
        var hookConfigManager = context.GetCommandServices().HookConfigurationManager;
        if (hookConfigManager is not null) {
            try { await hookConfigManager.InvalidateCacheAsync(context.CancellationToken).ConfigureAwait(false); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Hook 配置缓存清除失败"); }
        }
        var fileOpTracker = context.GetCommandServices().FileOperationTracker;
        if (fileOpTracker is not null) {
            try { fileOpTracker.Clear(); }
            catch (Exception ex) { _logger?.LogWarning(ex, "文件操作追踪清除失败"); }
        }
    }

    /// <summary>
    /// 清除会话相关缓存
    /// 对齐 TS: clearSessionCaches — 清除上下文缓存、技能缓存、命令缓存等
    /// </summary>
    private static async Task ClearSessionCachesAsync(ChatCommandContext context) {
        ClearCoreCaches(context);
        await ClearServiceCachesAsync(context).ConfigureAwait(false);
        ClearPermissionAndGlobalCaches();
    }

    private static void ClearCoreCaches(ChatCommandContext context) {
        // 1. 通用缓存服务（含工具信息缓存等）
        var cacheService = GetOptionalService<ICacheService>(context);
        cacheService?.Clear();

        // 2. 文件读取状态缓存 — 对齐 TS: readFileState.clear()
        var fileStateCache = GetOptionalService<IFileStateCache>(context);
        fileStateCache?.Clear();

        // 3. LSP 诊断状态 — 对齐 TS: resetAllLSPDiagnosticState()
        //    ILspDiagnosticRegistry 是 internal，通过 ILspDiagnosticProvider 间接清除
        var lspProvider = GetOptionalService<JoinCode.Abstractions.Interfaces.Lsp.ILspDiagnosticProvider>(context);
        lspProvider?.ClearDeliveredForFile("*");

        // 4. 速率限制快照缓存
        context.GetCommandServices().RateLimitTracker?.Clear();

        // 5. 工作区目录缓存
        context.GetCommandServices().WorkspaceService?.Clear();

        // 6. Turn Diff 记录缓存
        context.GetCommandServices().TurnDiffProvider?.Clear();

        // 7. 工具空闲提醒状态
        var idleReminder = GetOptionalService<IToolIdleReminderService>(context);
        idleReminder?.Reset();

        // 8. 输出循环检测状态
        var loopDetector = GetOptionalService<Core.Context.IOutputLoopDetector>(context);
        loopDetector?.Reset();

        // 9. 工具信息缓存 — 对齐 TS: clearToolSearchDescriptionCache()
        var toolCacheManager = GetOptionalService<ToolCacheManager>(context);
        toolCacheManager?.InvalidateAllCache();
    }

    private static async Task ClearServiceCachesAsync(ChatCommandContext context) {
        // 10. 方法名缓存（静态）
        MethodNameCache.Clear();

        // 11. 技能缓存 — 对齐 TS: clearInvokedSkills() + clearDynamicSkills()
        //    ISkillService.ReloadAsync() 在下次使用时自动重建

        // 12. 文件建议缓存 — 对齐 TS: clearFileSuggestionCaches
        var fileSuggestionCache = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.IFileSuggestionCache>(context);
        fileSuggestionCache?.Clear();

        // 13. 仓库检测缓存 — 对齐 TS: clearRepositoryCaches
        var repoCache = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.IRepositoryCache>(context);
        repoCache?.Clear();

        // 14. Git 状态缓存 — 对齐 TS: clearResolveGitDirCache
        var gitStatusCache = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.IGitStatusCache>(context);
        gitStatusCache?.Clear();

        // 15. 图片路径缓存 — 对齐 TS: clearStoredImagePaths
        var imageStore = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.IImageStore>(context);
        imageStore?.Clear();

        // 16. 会话环境变量缓存 — 对齐 TS: clearSessionEnvVars
        var sessionEnvVars = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.ISessionEnvVars>(context);
        sessionEnvVars?.Clear();

        // 17. WebFetch 缓存 — 对齐 TS: clearWebFetchCache
        context.GetCommandServices().WebService?.ClearCache();

        // 18. Agent 定义缓存 — 对齐 TS: clearAgentDefinitionsCache
        var agentDefProvider = GetOptionalService<JoinCode.Abstractions.Interfaces.IAgentDefinitionProvider>(context);
        agentDefProvider?.ClearCache();

        // 19. 记忆文件缓存 — 对齐 TS: resetGetMemoryFilesCache
        var memoryFilesCache = GetOptionalService<JoinCode.Abstractions.Interfaces.Cache.IMemoryFilesCache>(context);
        memoryFilesCache?.Clear();

        // 20. 工具权限缓存 — 对齐 TS: IToolPermissionManager.ClearCache
        var toolPermManager = GetOptionalService<JoinCode.Abstractions.Security.Permission.IToolPermissionManager>(context);
        if (toolPermManager is not null)
            await toolPermManager.ClearCacheAsync().ConfigureAwait(false);
    }

    private static void ClearPermissionAndGlobalCaches() {
        // 21. 单工具频率配额 — /clear 重置全部工具调用记录
        ToolQuotaService.Reset();

        // 22. 注意力涣散检测状态 — /clear 重置压缩计数/错误计数/会话起始
        AttentionFatigueDetector.Reset();

        // 23. 低频驱动诱导状态 — /clear 重置全部诱导记录
        LowFrequencyInductionService.Reset();
    }
}