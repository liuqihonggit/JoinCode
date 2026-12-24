
namespace JoinCode.ChatCommands;

/// <summary>
/// /resume 命令 - 恢复会话
/// 对齐 TS: src/commands/resume/resume.tsx
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Resume, Description = "恢复之前的会话", Usage = "/resume [session-id]", Aliases = ["continue"], ArgumentHint = "[会话ID 或标题关键词]", Category = ChatCommandCategory.Session, IsAvailableWithoutLogin = true)]
[ChatCommandArg("session-id", Type = "string", Description = "会话 ID(UUID 精确匹配)或自定义标题搜索关键词,省略时进入交互式会话列表选择器")]
public sealed class ResumeCommand : ChatCommandBase {
    private readonly IClockService _clock = SystemClockService.Instance;
    /// <summary>命令名称。</summary>
    public override string Name => ChatCommandNameEnumConstants.Resume;
    /// <summary>命令描述。</summary>
    public override string Description => "恢复之前的会话";
    /// <summary>命令用法提示。</summary>
    public override string Usage => "/resume [session-id]";
    /// <summary>命令别名列表。</summary>
    public override string[] Aliases => new[] { "continue" };
    /// <summary>参数提示文本。</summary>
    public override string ArgumentHint => "[会话ID 或标题关键词]";

    private static readonly string SessionsPath = Path.Combine(
        AppDataConstants.Paths.JccDirectory,
        "sessions");

    /// <summary>
    /// 执行 /resume 命令，有参数时按 UUID 精确匹配或标题搜索恢复会话，无参数时列出可恢复会话列表。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("按会话 ID 或标题关键词恢复会话；省略参数进入会话选择器");
            return ChatCommandResult.Continue();
        }

        var fs = context.GetCommandServices().FileSystem;
        if (!fs.DirectoryExists(SessionsPath)) {
            DirectoryHelper.EnsureDirectoryExists(fs, SessionsPath);
        }

        if (!string.IsNullOrWhiteSpace(args)) {
            // 标题搜索词可含空格：只取第一个词会让 /resume my project 搜 "my"，永远匹配不到真实标题
            var searchTerm = args.Trim();
            await ResumeWithArgumentAsync(searchTerm, context).ConfigureAwait(false);
        } else {
            await ListSessionsAsync(context, showAllProjects: false).ConfigureAwait(false);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 有参数模式：先尝试 UUID 精确匹配，再尝试自定义标题搜索
    /// 对齐 TS: resume.tsx call 函数 — UUID → customTitle → 报错
    /// </summary>
    private async Task ResumeWithArgumentAsync(string searchTerm, ChatCommandContext context) {
        var transcriptService = ChatCommandBase.GetService<ITranscriptService>(context, typeof(ITranscriptService));

        // L3.1: 先尝试 UUID 精确匹配
        if (transcriptService is not null) {
            try {
                if (await transcriptService.TranscriptExistsAsync(SessionId.From(searchTerm), context.CancellationToken).ConfigureAwait(false)) {
                    await ResumeSessionAsync(SessionId.From(searchTerm), context, ResumeEntrypoint.SlashCommandSessionId).ConfigureAwait(false);
                    return;
                }
            } catch (ArgumentException) {
                // 带空格的标题搜索词不是合法 sessionId，但这只是回退到标题搜索的正常路径，
                // 不该把内部诊断打印给用户（否则每次按标题搜索都先报一次「含非法字符」）
                Diag.WriteLine($"[ResumeCommand] '{searchTerm}' 不是合法 sessionId，回退标题搜索");
            }
        }

        // L3.1: 尝试自定义标题搜索
        // 对齐 TS: searchSessionsByCustomTitle — 大小写不敏感匹配
        var titleMatches = await SearchByCustomTitleAsync(searchTerm, context.CancellationToken, transcriptService, context.Services?.GetService<ILogger<ResumeCommand>>()).ConfigureAwait(false);

        if (titleMatches.Count == 0) {
            // 对齐 TS: ResumeResult.sessionNotFound
            TerminalHelper.WriteLine($"{TerminalColors.Error}{string.Format(L.T(StringKey.HostResumeNotFound), searchTerm)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostResumeHintList)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (titleMatches.Count == 1) {
            // 唯一匹配 → 直接恢复
            await ResumeSessionAsync(SessionId.From(titleMatches[0].Id), context, ResumeEntrypoint.SlashCommandTitle).ConfigureAwait(false);
            return;
        }

        // 多匹配 → 报错提示
        // 对齐 TS: ResumeResult.multipleMatches
        TerminalHelper.WriteLine($"{TerminalColors.Error}{string.Format(L.T(StringKey.HostResumeMultipleMatches), searchTerm)}{AnsiStyleEnumConstants.Reset}");
        foreach (var match in titleMatches.Take(5)) {
            var title = string.IsNullOrEmpty(match.CustomTitle) ? match.Id[..Math.Min(8, match.Id.Length)] + "..." : match.CustomTitle;
            TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeMatchItem), title, GetTimeAgo(match.LastModified)));
        }

        if (titleMatches.Count > 5) {
            TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeMoreMatches), titleMatches.Count - 5));
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostResumeRefineSearch)}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 按自定义标题搜索会话
    /// 对齐 TS: sessionStorage.ts searchSessionsByCustomTitle
    /// </summary>
    internal static async Task<List<SessionLiteData>> SearchByCustomTitleAsync(string searchTerm, CancellationToken cancellationToken, ITranscriptService? transcriptService, ILogger? logger = null) {
        if (transcriptService is null) {
            return [];
        }

        var results = new List<SessionLiteData>();
        var summaries = await transcriptService.ListTranscriptsAsync(limit: 100, cancellationToken).ConfigureAwait(false);

        foreach (var summary in summaries) {
            try {
                var title = await transcriptService.GetCustomTitleAsync(summary.SessionId, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(title)) {
                    continue;
                }

                // 大小写不敏感匹配：精确匹配优先
                if (title.Equals(searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    title.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)) {
                    var info = await transcriptService.GetSessionInfoAsync(summary.SessionId, cancellationToken).ConfigureAwait(false);
                    results.Add(new SessionLiteData {
                        Id = summary.SessionId.Value,
                        ProjectPath = info?.ProjectPath ?? string.Empty,
                        CustomTitle = title,
                        CreatedAt = info?.CreatedAt ?? summary.CreatedAt,
                        LastModified = summary.LastModifiedAt,
                        FilePath = string.Empty
                    });
                }
            } catch (Exception ex) {
                // 跳过无法解析的会话
                logger?.LogWarning(ex, "会话标题搜索失败: {SessionId}", summary.SessionId);
            }
        }

        // 按 sessionId 去重（保留最近修改的），按修改时间降序
        return results
            .GroupBy(r => r.Id)
            .Select(g => g.OrderByDescending(r => r.LastModified).First())
            .OrderByDescending(r => r.LastModified)
            .ToList();
    }

    /// <summary>
    /// 列出可恢复的会话（交互式选择器）
    /// 对齐 TS: ResumeCommand 组件 — LogSelector（上下键+搜索+Enter选择）
    /// L3.4: 支持 showAllProjects 切换
    /// L3.3: 使用 Lite 日志快速加载
    /// </summary>
    internal static async Task ListSessionsAsync(ChatCommandContext context, bool showAllProjects) {
        while (await ListSessionsOnceAsync(context, showAllProjects).ConfigureAwait(false)) {
            showAllProjects = !showAllProjects;
        }
    }

    /// <summary>展示一次会话列表并处理用户选择；返回 true 表示用户输入 a 请求切换全项目过滤。</summary>
    private static async Task<bool> ListSessionsOnceAsync(ChatCommandContext context, bool showAllProjects) {
        var entries = await LoadResumeEntriesAsync(context, showAllProjects).ConfigureAwait(false);
        if (entries is null or { Count: 0 }) return false;

        var projectLabel = showAllProjects ? "（所有项目）" : "（当前仓库）";
        var title = string.Format(L.T(StringKey.HostResumeSelectorTitle), projectLabel);

        // TUI 宿主注入 BeginSessionPicker 回调时走 TUI 原生选择器（SessionPickerDialog），
        // 避免 Selector.WriteLineReal 直写 stdout 与 TUI 帧渲染冲突（渲染错位 bug 修复）
        // 注意：TUI 模式下 TestEnvironmentDetector.ForceNonInteractive=true（禁止命令侧阻塞输入），
        // 所以 TUI 分支必须在 IsNonInteractive 检查之前，否则被跳过走非交互纯文本列表
        if (context.BeginSessionPicker is not null) {
            await ResumeViaTuiPickerAsync(entries, title, context).ConfigureAwait(false);
            return false;
        }

        // 交互模式：CLI 简化版 Selector（非 TUI 宿主 — WriteLineReal 直写 stdout）
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            await ShowCliResumeSelectorAsync(entries, title, context).ConfigureAwait(false);
            return false;
        }

        return await ListSessionsNonInteractiveAsync(entries, title, showAllProjects, context).ConfigureAwait(false);
    }

    private static async Task<List<SessionEntry>?> LoadResumeEntriesAsync(ChatCommandContext context, bool showAllProjects) {
        var currentSessionId = context.SessionId;

        // L3.3: Lite 日志加载 — 只读取会话 stat 信息，不读内容
        var transcriptService = ChatCommandBase.GetService<ITranscriptService>(context, typeof(ITranscriptService));
        var liteEntries = await LoadLiteSessionsAsync(showAllProjects, transcriptService, context.Services?.GetService<ILogger<ResumeCommand>>()).ConfigureAwait(false);

        // 过滤可恢复会话：排除当前会话
        // 对齐 TS: filterResumableSessions — 排除 sidechain + 当前会话
        var resumableEntries = liteEntries
            .Where(e => e.Id != currentSessionId.Value)
            .OrderByDescending(e => e.LastModified)
            .Take(20)
            .ToList();

        if (resumableEntries.Count == 0) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeNoSessions));
            return null;
        }

        // 构建会话条目（L3.3: Lite 模式 — 标题取 customTitle，元数据行由 BuildSessionMetadata 统一生成）
        var entries = new List<SessionEntry>();
        foreach (var lite in resumableEntries) {
            entries.Add(new SessionEntry(SessionId.From(lite.Id), BuildSessionPreview(lite), BuildSessionMetadata(lite), lite));
        }
        return entries;
    }

    private static async Task ShowCliResumeSelectorAsync(List<SessionEntry> entries, string title, ChatCommandContext context) {
        // 对齐 TS: LogSelector — 上下键+搜索+Enter选择+Esc取消
        var selector = new Selector<SessionEntry>(
            title,
            [.. entries],
            e => e.Preview,
            e => $"{e.Preview} {e.Metadata}",
            enableSearch: true,
            detailSelector: BuildSessionDetail);

        var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);

        if (result.Cancelled || result.Selected is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeCancelled));
            return;
        }

        // L3.5: 从选择器恢复 → SlashCommandPicker
        await ResumeSessionAsync(result.Selected.SessionId, context, ResumeEntrypoint.SlashCommandPicker).ConfigureAwait(false);
    }

    /// <summary>非交互模式回退：纯文本列表 + 编号/切换输入；返回 true 表示请求切换全项目过滤。</summary>
    private static async Task<bool> ListSessionsNonInteractiveAsync(List<SessionEntry> entries, string title, bool showAllProjects, ChatCommandContext context) {
        // 非交互模式回退：纯文本列表（标题主行 + 元数据副行 — 与 TUI 选择器同源同信息量）
        var projectHint = showAllProjects ? " [所有项目]" : "";
        // 纯文本列表也要有标题：只给编号和“xx 分钟前”，首次使用不知道这是哪个项目的会话
        TerminalHelper.WriteLine(title);
        TerminalHelper.NewLine();
        for (var i = 0; i < entries.Count; i++) {
            var entry = entries[i];
            TerminalHelper.WriteLine($"  {TerminalColors.Muted}{i + 1}.{AnsiStyleEnumConstants.Reset} {entry.Preview}{projectHint}");
            TerminalHelper.WriteLine($"     {TerminalColors.Muted}{BuildSessionDetail(entry)}{AnsiStyleEnumConstants.Reset}");
        }

        TerminalHelper.NewLine();

        // 真实非交互（管道/重定向）没有任何输入通道，打印「输入编号」只会立刻收到取消 —— 改为给出可执行的下一步。
        // 测试环境注入 Prompt 回调模拟输入，保留编号选择流程。
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive && !Core.Utils.TestEnvironmentDetector.IsTestEnvironment) {
            TerminalHelper.WriteLine("使用 /session resume <id> 恢复指定会话");
            return false;
        }

        TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeNonInteractivePrompt), entries.Count));

        // 输入重定向时（测试环境）优先使用 context.Prompt，否则直接返回取消
        var input = context.Prompt?.Invoke("选择会话");
        if (input is null) {
            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine(L.T(StringKey.HostResumeNonInteractiveCancelled));
                return false;
            }
            input = TerminalHelper.ReadLine();
        }

        return await HandleResumeInputAsync(input, entries, context).ConfigureAwait(false);
    }

    /// <summary>处理编号选择 / a 切换 / q 取消；返回 true 表示请求切换全项目过滤。</summary>
    private static async Task<bool> HandleResumeInputAsync(string? input, List<SessionEntry> entries, ChatCommandContext context) {
        if (string.IsNullOrWhiteSpace(input)) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeCancelled));
            return false;
        }

        // L3.4: 全项目切换
        if (input.Trim().Equals("a", StringComparison.OrdinalIgnoreCase)) return true;

        if (input.Trim().Equals("q", StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeCancelled));
            return false;
        }

        if (int.TryParse(input, out var choice) && choice >= 1 && choice <= entries.Count) {
            // L3.5: 从编号选择恢复 → SlashCommandPicker
            await ResumeSessionAsync(entries[choice - 1].SessionId, context, ResumeEntrypoint.SlashCommandPicker).ConfigureAwait(false);
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostResumeInvalidChoice)}{AnsiStyleEnumConstants.Reset}");
        }
        return false;
    }

    /// <summary>
    /// TUI 原生会话选择器恢复路径 — 通过 BeginSessionPicker 回调挂载 SessionPickerDialog，
    /// 用户选择后恢复会话。替代 CLI Selector（WriteLineReal 直写 stdout 与 TUI 帧渲染冲突）。
    /// </summary>
    private static async Task ResumeViaTuiPickerAsync(List<SessionEntry> entries, string title, ChatCommandContext context) {
        var picker = context.BeginSessionPicker;
        if (picker is null) {
            return;
        }

        var pickerEntries = entries.Select(e => new SessionPickerEntry(e.SessionId, e.Preview, e.Metadata)).ToList();
        var request = new SessionPickerRequest(pickerEntries, title);
        var selectedId = await picker.Invoke(request, context.CancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(selectedId)) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeCancelled));
            return;
        }

        await ResumeSessionAsync(SessionId.From(selectedId), context, ResumeEntrypoint.SlashCommandPicker).ConfigureAwait(false);
    }

    /// <summary>
    /// L3.3: Lite 日志加载 — 只读取会话 stat 信息
    /// 对齐 TS: isLiteLog / getStatOnlyLogsForWorktrees
    /// 统一入口: 通过 ITranscriptService.ListTranscriptsAsync + GetSessionInfoAsync + GetCustomTitleAsync
    /// </summary>
    internal static async Task<List<SessionLiteData>> LoadLiteSessionsAsync(bool showAllProjects, ITranscriptService? transcriptService, ILogger? logger = null) {
        if (transcriptService is null) {
            return [];
        }

        var summaries = await transcriptService.ListTranscriptsAsync(limit: 100).ConfigureAwait(false);
        var entries = new List<SessionLiteData>();

        foreach (var summary in summaries) {
            var lite = new SessionLiteData {
                Id = summary.SessionId.Value,
                LastModified = summary.LastModifiedAt,
                MessageCount = summary.MessageCount,
                FilePath = string.Empty
            };

            // 读取 customTitle / ProjectPath / 分支
            try {
                var customTitle = await transcriptService.GetCustomTitleAsync(summary.SessionId).ConfigureAwait(false) ?? string.Empty;
                var info = await transcriptService.GetSessionInfoAsync(summary.SessionId).ConfigureAwait(false);
                if (info is not null) {
                    lite = lite with { CustomTitle = customTitle, ProjectPath = info.ProjectPath, CreatedAt = info.CreatedAt, BranchName = info.BranchName };
                } else {
                    lite = lite with { CustomTitle = customTitle };
                }
            } catch (Exception ex) {
                // 无法解析 → 仅保留 stat 信息
                logger?.LogWarning(ex, "Lite会话数据解析失败: {SessionId}", summary.SessionId);
            }

            // L3.4: 全项目过滤
            if (!showAllProjects && !string.IsNullOrEmpty(lite.ProjectPath)) {
                var currentCwd = Environment.CurrentDirectory;
                if (!string.Equals(lite.ProjectPath, currentCwd, StringComparison.OrdinalIgnoreCase) &&
                    !lite.ProjectPath.StartsWith(currentCwd + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }
            }

            entries.Add(lite);
        }

        return entries;
    }

    /// <summary>
    /// 会话条目（供 Selector 使用）— Preview 为主标题行，Metadata 为 dim 副标题行（相对时间 · 分支 · 消息数）。
    /// </summary>
    internal sealed record SessionEntry(SessionId SessionId, string Preview, string Metadata, SessionLiteData LiteData);

    /// <summary>
    /// 恢复指定会话
    /// 对齐 TS: call 函数 — UUID 精确匹配 + 直接恢复
    /// L3.5: 添加 ResumeEntrypoint 追踪
    /// </summary>
    internal static async Task ResumeSessionAsync(SessionId sessionId, ChatCommandContext context, ResumeEntrypoint entrypoint) {
        var transcriptService = ChatCommandBase.GetService<ITranscriptService>(context, typeof(ITranscriptService));
        if (transcriptService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}ITranscriptService 不可用，无法恢复会话{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (!await transcriptService.TranscriptExistsAsync(sessionId, context.CancellationToken).ConfigureAwait(false)) {
            WriteSessionNotFound(sessionId);
            return;
        }
        // L3.5: 记录恢复入口（内部诊断，不进入用户输出）
        Diag.WriteLifecycle($"[resume] entrypoint={entrypoint.ToValue()}");
        try {
            var entries = await transcriptService.LoadTranscriptAsync(sessionId, context.CancellationToken).ConfigureAwait(false);
            var messages = BuildResumeMessages(entries);
            if (messages.Count == 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}{L.T(StringKey.HostResumeNoMessages)}{AnsiStyleEnumConstants.Reset}");
                return;
            }
            var info = await transcriptService.GetSessionInfoAsync(sessionId, context.CancellationToken).ConfigureAwait(false);
            var projectPath = info?.ProjectPath ?? string.Empty;
            var crossProjectResult = await CheckCrossProjectResumeAsync(projectPath, context, context.Services?.GetService<ILogger<ResumeCommand>>()).ConfigureAwait(false);
            if (crossProjectResult.IsCrossProject && !crossProjectResult.IsSameRepoWorktree) {
                await ShowCrossProjectResumeCommandAsync(sessionId, crossProjectResult.ProjectPath, context).ConfigureAwait(false);
                return;
            }
            context.Services?.GetService<IChatContextManager>()?.SwitchSession(sessionId);
            await RestoreSessionCostAsync(sessionId, context).ConfigureAwait(false);
            await context.GetCommandServices().ChatService.LoadSessionMessagesAsync(messages, context.CancellationToken).ConfigureAwait(false);
            var customTitle = await transcriptService.GetCustomTitleAsync(sessionId, context.CancellationToken).ConfigureAwait(false);
            var title = string.IsNullOrEmpty(customTitle) ? sessionId.Value : customTitle;
            TerminalHelper.WriteLine($"{TerminalColors.Success}{string.Format(L.T(StringKey.HostResumeRestored), title)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeMessageCount), messages.Count));
            PrintRecentResumeMessages(entries);
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine(L.T(StringKey.HostResumeOperationCancelled));
        } catch (Exception ex) {
            ChatCommandBase.HandleError("恢复会话", ex);
        }
    }

    private static void WriteSessionNotFound(SessionId sessionId) {
        TerminalHelper.WriteLine($"{TerminalColors.Error}{string.Format(L.T(StringKey.HostResumeSessionNotFound), sessionId)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.HostResumeHintList)}{AnsiStyleEnumConstants.Reset}");
    }

    private static List<ApiMessageRecord> BuildResumeMessages(IEnumerable<TranscriptEntry> entries) =>
        entries.Where(e => string.IsNullOrEmpty(e.Type) && (e.Role == "user" || e.Role == "assistant"))
            .Select(e => new ApiMessageRecord { Role = e.Role, Content = e.Content }).ToList();

    private static async Task ShowCrossProjectResumeCommandAsync(SessionId sessionId, string projectPath, ChatCommandContext context) {
        // 不同项目 — 生成命令并复制到剪贴板
        var command = $"cd {projectPath} && jcc --resume {sessionId}";
        var clipboardService = context.GetCommandServices().ClipboardService;
        if (clipboardService is not null) await clipboardService.SetTextAsync(command, context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine(L.T(StringKey.HostResumeCrossProjectNotice));
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine(L.T(StringKey.HostResumeCrossProjectCommandPrompt));
        TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeCrossProjectCommand), command));
        TerminalHelper.NewLine();
        if (clipboardService is not null) TerminalHelper.WriteLine(L.T(StringKey.HostResumeClipboardCopied));
    }

    private static async Task RestoreSessionCostAsync(SessionId sessionId, ChatCommandContext context) {
        // /resume 命令路径未恢复目标会话成本（对齐基准 save+reset+restore）
        var sessionCostPersistence = context.Services?.GetService<ISessionCostPersistence>();
        var sessionStats = context.Services?.GetService<ISessionStats>();
        if (sessionCostPersistence is null || sessionStats is null) return;
        var restoredStats = await sessionCostPersistence.RestoreCostStateForSessionAsync(sessionId, context.CancellationToken).ConfigureAwait(false);
        if (restoredStats is not null) sessionStats.SeedCarryover(restoredStats.CacheReadTokens, restoredStats.CacheCreationTokens, restoredStats.TotalCostUsd);
    }

    private static void PrintRecentResumeMessages(IEnumerable<TranscriptEntry> entries) {
        var recentEntries = entries.Where(e => string.IsNullOrEmpty(e.Type) && (e.Role == "user" || e.Role == "assistant")).TakeLast(3);
        foreach (var msg in recentEntries) {
            var role = msg.Role switch {
                MessageRoleEnumConstants.User => "你",
                MessageRoleEnumConstants.Assistant => "AI",
                _ => msg.Role
            };
            var content = msg.Content;
            if (content.Length > 80) content = string.Concat(content.AsSpan(0, 77), "...");
            TerminalHelper.WriteLine(string.Format(L.T(StringKey.HostResumeRecentMessage), role, content));
        }
    }

    /// <summary>
    /// 跨项目恢复检查
    /// 对齐 TS: checkCrossProjectResume
    /// </summary>
    private static async Task<CrossProjectResumeResult> CheckCrossProjectResumeAsync(string projectPath, ChatCommandContext context, ILogger? logger = null) {
        var currentCwd = Environment.CurrentDirectory;

        // 会话无项目路径信息 → 视为同项目
        if (string.IsNullOrEmpty(projectPath)) {
            return CrossProjectResumeResult.SameProject();
        }

        // 同目录 → 直接恢复
        if (string.Equals(projectPath, currentCwd, StringComparison.OrdinalIgnoreCase)) {
            return CrossProjectResumeResult.SameProject();
        }

        // 检查是否是同仓库 worktree
        var worktreeService = context.GetCommandServices().WorktreeService;
        if (worktreeService is not null) {
            try {
                var worktreePaths = await worktreeService.ListWorktreesAsync(cancellationToken: context.CancellationToken).ConfigureAwait(false);

                var isSameRepo = worktreePaths.Any(wt =>
                    string.Equals(wt, projectPath, StringComparison.OrdinalIgnoreCase) ||
                    projectPath.StartsWith(wt + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

                if (isSameRepo) {
                    return CrossProjectResumeResult.SameRepoWorktree(projectPath);
                }
            } catch (Exception ex) {
                // Worktree 检测失败 → 视为不同项目
                logger?.LogWarning(ex, "Worktree检测失败");
            }
        }

        // 不同项目 → 生成命令
        return CrossProjectResumeResult.DifferentProject(projectPath);
    }

    /// <summary>
    /// 会话标题 — customTitle 优先，缺省显示完整会话 ID。
    /// 基准 getLogDisplayTitle 用 slice(0,8) 兜底（UUID 前 8 位唯一）；本仓库时间戳型 ID
    /// 前 8 位是日期（同日全相同），截断反而无法区分，故保留完整 ID（也便于复制给 /session resume）。
    /// 基准另有 agentName / summary / firstPrompt 三级回退：前两项本仓库会话元数据无对应字段，
    /// 第三项要读 messages（与 Lite 加载「只读 stat」的前提冲突），均未移植。
    /// </summary>
    /// <param name="lite">轻量会话数据。</param>
    /// <returns>用于列表主行的标题文本。</returns>
    internal static string BuildSessionPreview(SessionLiteData lite) =>
        string.IsNullOrEmpty(lite.CustomTitle)
            ? lite.Id
            : lite.CustomTitle;

    /// <summary>
    /// 列表副行 — 无标题会话的完整 ID 已在主行，副行只放元数据；
    /// 有标题时补完整 ID（可直接用于 /session resume 指定）。
    /// </summary>
    private static string BuildSessionDetail(SessionEntry entry) =>
        string.IsNullOrEmpty(entry.LiteData.CustomTitle)
            ? entry.Metadata
            : $"[{entry.SessionId}] {entry.Metadata}";

    /// <summary>
    /// 会话元数据行 — 对齐 TS <c>formatLogMetadata</c>（utils/format.ts:203）：
    /// 「相对时间 · [分支] · N 条消息」，用「 · 」连接、缺项整段省略（分支为空不占位）。
    /// 基准另有 <c>#tag</c> / <c>@agentSetting</c> / <c>repo#PR</c> 三段：本仓库会话数据
    /// 三者均无产生点（transcript 摘要与 SessionInfo 里都没有这些字段），未移植。
    /// </summary>
    /// <param name="lite">轻量会话数据。</param>
    /// <returns>列表副行（dim）显示的元数据文本。</returns>
    internal static string BuildSessionMetadata(SessionLiteData lite) {
        var parts = new List<string>(3) { GetTimeAgo(lite.LastModified) };
        if (!string.IsNullOrEmpty(lite.BranchName)) {
            parts.Add(lite.BranchName);
        }

        parts.Add($"{lite.MessageCount} 条消息");
        return string.Join(" · ", parts);
    }

    private static string GetTimeAgo(DateTime dateTime) {
        // Transcript 摘要的 LastModified 来自 GetLastWriteTimeUtc（Kind=Utc）；
        // 直接和本地 Now 相减会叠加时区偏移（东八区刚结束的会话显示「8 小时前」）
        var span = DateTime.UtcNow - (dateTime.Kind == DateTimeKind.Utc ? dateTime : dateTime.ToUniversalTime());

        if (span.TotalMinutes < 1)
            return "刚刚";
        if (span.TotalHours < 1)
            return $"{span.Minutes} 分钟前";
        if (span.TotalDays < 1)
            return $"{span.Hours} 小时前";
        if (span.TotalDays < 7)
            return $"{span.Days} 天前";

        return dateTime.ToString("yyyy-MM-dd");
    }

    /// <summary>
    /// 保存会话（供其他组件调用）
    /// </summary>
    public static async Task SaveSessionAsync(SessionId sessionId, List<SessionMessage> messages, IFileSystem fs, CancellationToken cancellationToken = default, IClockService? clock = null) {
        var c = clock ?? SystemClockService.Instance;
        if (!fs.DirectoryExists(SessionsPath)) {
            DirectoryHelper.EnsureDirectoryExists(fs, SessionsPath);
        }

        var session = new SessionData {
            Id = sessionId.Value,
            ProjectPath = Environment.CurrentDirectory,
            CreatedAt = c.GetUtcNow(),
            Messages = messages
        };

        var sessionPath = Path.Combine(SessionsPath, $"{sessionId}.json");
        var json = JsonSerializer.Serialize(session, CliIndentedJsonContext.Default.SessionData);

        await fs.WriteAllTextAsync(sessionPath, json, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// 跨项目恢复检查结果
/// 对齐 TS: CrossProjectResumeResult
/// </summary>
internal sealed record CrossProjectResumeResult {
    /// <summary>获取是否为跨项目恢复。</summary>
    public bool IsCrossProject { get; init; }
    /// <summary>获取是否为同一仓库的工作树。</summary>
    public bool IsSameRepoWorktree { get; init; }
    /// <summary>获取项目路径。</summary>
    public string ProjectPath { get; init; } = string.Empty;

    internal static CrossProjectResumeResult SameProject() => new() { IsCrossProject = false };
    internal static CrossProjectResumeResult SameRepoWorktree(string projectPath) => new() { IsCrossProject = true, IsSameRepoWorktree = true, ProjectPath = projectPath };
    internal static CrossProjectResumeResult DifferentProject(string projectPath) => new() { IsCrossProject = true, IsSameRepoWorktree = false, ProjectPath = projectPath };
}

/// <summary>
/// 完整会话数据，包含会话元信息与全部消息记录。
/// </summary>
public sealed record SessionData {
    /// <summary>会话唯一标识。</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>会话所属项目路径。</summary>
    public string ProjectPath { get; init; } = string.Empty;
    /// <summary>用户自定义会话标题。</summary>
    public string CustomTitle { get; init; } = string.Empty;
    /// <summary>会话创建时间。</summary>
    public DateTime CreatedAt { get; init; }
    /// <summary>会话全部消息列表。</summary>
    public List<SessionMessage> Messages { get; init; } = new();
}

/// <summary>
/// 轻量会话数据（仅 stat 信息，无 messages）
/// 对齐 TS: isLiteLog — messages 为空但 sessionId 存在
/// 用于快速加载会话列表，选择后按需加载完整数据
/// </summary>
public sealed record SessionLiteData {
    /// <summary>会话唯一标识。</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>会话所属项目路径。</summary>
    public string ProjectPath { get; init; } = string.Empty;
    /// <summary>用户自定义会话标题。</summary>
    public string CustomTitle { get; init; } = string.Empty;
    /// <summary>会话创建时间。</summary>
    public DateTime CreatedAt { get; init; }
    /// <summary>会话最后修改时间。</summary>
    public DateTime LastModified { get; init; }
    /// <summary>会话文件存储路径。</summary>
    public string FilePath { get; init; } = string.Empty;
    /// <summary>会话所在 git 分支（SessionInfo.BranchName 透传；空串 = 无分支信息，元数据里省略）。</summary>
    public string BranchName { get; init; } = string.Empty;
    /// <summary>会话消息条数（TranscriptSummary.MessageCount 透传 — 元数据行展示）。</summary>
    public int MessageCount { get; init; }
}

/// <summary>
/// 会话消息记录，继承自聊天消息基类。
/// </summary>
public sealed class SessionMessage : ChatMessage {
}