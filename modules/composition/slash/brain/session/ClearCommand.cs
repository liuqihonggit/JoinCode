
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
        // /clear 会换会话代并清空上下文，任何额外参数都不能被静默忽略
        var args = GetSplitArgs(context);
        if (args.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args)}。用法: /clear{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 对齐 TS: clearConversation — 直接清除，无需确认
        // TS 没有 --force 标志，直接执行清除

        var oldSessionId = context.SessionId;

        // 1. 执行 SessionEnd hooks（清除前）— TASK071 命令技能-② 修复：
        // 旧实现注释 SessionEnd 却调 ISessionStartHookManager.OnSessionStartAsync（SessionEnd:clear 永不执行）；
        // 对齐 TS clearConversation:69 executeSessionEndHooks('clear') 走 HookOrchestrator 广播
        var orchestrator = GetOptionalService<IHookOrchestrator>(context);
        if (orchestrator is not null) {
            try {
                var payload = new Dictionary<string, JsonElement> {
                    ["source"] = JsonElementHelper.FromString("clear"),
                    ["session_id"] = JsonElementHelper.FromString(oldSessionId),
                };
                await foreach (var _ in orchestrator.ExecuteHooksAsync(
                    HookEvent.SessionEnd, payload, sessionId: oldSessionId, cancellationToken: context.CancellationToken)
                    .ConfigureAwait(false)) {
                    // 广播消费 — 结果由事件层记录（SessionEnd 无阻断语义）
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "SessionEnd hook 执行失败，继续清除");
            }
        }

        // 2. 会话翻页（ADR 0167）— 不再只清内存消息列表：生成新 sessionId，旧代完整留在磁盘，
        // 在途回合按自己出生时的代次继续落旧目录。旧桶保守不回收（斜杠命令拿不到在途查询数，
        // 误回收会让在途回合写进被重建的空桶）。
        var contextManager = GetOptionalService<IChatContextManager>(context);
        var newSessionId = oldSessionId;
        if (contextManager is not null) {
            newSessionId = await SessionEpochSwitcher.BeginNewAsync(
                contextManager,
                GetOptionalService<ITranscriptService>(context),
                new SessionEpochOptions {
                    ProjectPath = Environment.CurrentDirectory,
                    ReleaseOldBucket = false,
                },
                _logger,
                context.CancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("会话已翻页 {Old} → {New}", oldSessionId, newSessionId);
        } else {
            // 无上下文管理器（极简宿主/测试）降级为原语义
            await context.GetCommandServices().ChatService.ClearHistoryAsync(context.CancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("聊天历史已清空（无 IChatContextManager，降级为清内存）");
        }

        // 2.1 清除后 SessionStart hooks（TASK071 — 对齐 TS clearConversation:245 processSessionStartHooks('clear')；
        // 旧实现把 SessionStart 放在清除前，时序错位。ADR 0167 — 换代后必须用新 sessionId，
        // 否则 hook 读到的是上一代的会话）
        var sessionStartManager = GetOptionalService<ISessionStartHookManager>(context);
        if (sessionStartManager is not null) {
            try {
                await sessionStartManager.OnSessionStartAsync(new SessionStartHookContext {
                    SessionId = newSessionId,
                    Source = "clear",
                }, context.CancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "SessionStart hook 执行失败（清除后）");
            }
        }

        // 2.2 TASK135 B2 — 本代 SessionStart 已在此显式执行（source=clear），标记该代已跑：
        // 否则新代首个查询会再跑一次 startup 版，hook 输出被重复注入上下文。
        GetOptionalService<ISessionStartHookState>(context)?.MarkRan(newSessionId);

        // 3. 清屏
        context.ClearScreen?.Invoke();

        // 4. 清除会话缓存
        // 对齐 TS: clearSessionCaches
        await ClearSessionCachesAsync(context).ConfigureAwait(false);

        // 5. 异步清除思考存储（ADR 0167 — 清的是**旧**会话的思考内容，新会话还没有思考）
        var thinkingStore = context.GetCommandServices().ThinkingStore;
        if (thinkingStore is not null) {
            try {
                await thinkingStore.ClearAsync(oldSessionId, context.CancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "思考存储清除失败");
            }
        }

        // 6. 清除 Hook 配置缓存
        var hookConfigManager = context.GetCommandServices().HookConfigurationManager;
        if (hookConfigManager is not null) {
            try {
                await hookConfigManager.InvalidateCacheAsync(context.CancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "Hook 配置缓存清除失败");
            }
        }

        // 7. 清除文件操作追踪
        var fileOpTracker = context.GetCommandServices().FileOperationTracker;
        if (fileOpTracker is not null) {
            try {
                fileOpTracker.Clear();
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "文件操作追踪清除失败");
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Success}聊天历史已清空，上下文已释放{AnsiStyleEnumConstants.Reset}");

        return ChatCommandResult.Continue();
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