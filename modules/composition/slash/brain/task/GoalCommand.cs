
namespace JoinCode.ChatCommands;

/// <summary>
/// /goal 命令 — 目标自主循环引擎，支持直接启动、生命周期管理（pause/resume/clear）和定时目标模式。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Goal, Description = "目标自主循环引擎 — 持续执行直到目标达成并由 AI 主动关闭", Usage = "/goal <目标> [--constraint '约束'] [--verify '验证方式'] [--budget <token数>] | /goal status | /goal list | /goal pause | /goal resume | /goal clear | /goal --cron <表达式> <描述>", Category = ChatCommandCategory.Task, ArgumentHint = "[目标|status|list|show|子命令]")]
[ChatCommandArg("subcommand", Type = "string", Description = "生命周期/状态子命令,省略时启动新目标或显示状态", Enum = new[] { "status", "list", "show", "pause", "resume", "clear", "stop", "off", "cancel" })]
[ChatCommandArg("objective", Type = "string", Description = "目标描述,作为自主循环的目标")]
[ChatCommandArg("constraint", Type = "array", Description = "约束条件,可多次指定 --constraint", ItemsType = "string", ItemsDescription = "单条约束文本")]
[ChatCommandArg("verify", Type = "string", Description = "验证方式/验收标准,可指定 --verify")]
[ChatCommandArg("budget", Type = "number", Description = "Token 预算上限")]
[ChatCommandArg("cron", Type = "string", Description = "Cron 表达式(5 字段),启用定时目标模式")]
public sealed partial class GoalCommand : ChatCommandBase {
    private readonly ILogger<GoalCommand>? _logger;
    /// <summary>
    /// 构造 GoalCommand 实例。
    /// </summary>
    /// <param name="logger">可选的日志器。</param>
    public GoalCommand(ILogger<GoalCommand>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 执行 /goal 命令，根据参数分发到生命周期管理、GoalSpec 收集或定时目标模式。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /goal 优化启动性能 --constraint '不许改公共 API' --budget 100000");
            TerminalHelper.WriteLine("生命周期: status | pause | resume | clear；定时目标用 --cron 前缀");
            return ChatCommandResult.Continue();
        }
        var goalEngine = context.GetCommandServices().GoalEngine;
        if (goalEngine is null) {
            var legacyRegistry = context.GetCommandServices().GoalRegistry;
            if (legacyRegistry is not null) return await ExecuteViaRegistryAsync(legacyRegistry, context).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Error}错误: 目标引擎未注册{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrEmpty(args)) {
            await goalEngine.RehydrateAsync(context.CancellationToken).ConfigureAwait(false);
            if (goalEngine.CurrentState is not null) ShowStatus(goalEngine);
            else {
                TerminalHelper.WriteLine("当前没有活跃目标");
                TerminalHelper.WriteLine($"用法: {Usage}");
            }
            return ChatCommandResult.Continue();
        }
        var parts = args.Split(' ', 2);
        var subCommand = parts[0].ToLowerInvariant();
        if (subCommand is "status" or "list" or "show") {
            if (!HasExtraLifecycleArgs(parts, subCommand)) {
                await goalEngine.RehydrateAsync(context.CancellationToken).ConfigureAwait(false);
                ShowStatus(goalEngine);
            }
            return ChatCommandResult.Continue();
        }
        if (await TryExecuteLifecycleCommandAsync(goalEngine, context, subCommand, parts).ConfigureAwait(false))
            return ChatCommandResult.Continue();
        await ExecuteGoalDefinitionAsync(goalEngine, context, args, subCommand).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private async Task<bool> TryExecuteLifecycleCommandAsync(IGoalEngine goalEngine, ChatCommandContext context, string subCommand, string[] parts) {
        if (subCommand == ResumeLifecycleEnumConstants.Pause) { await HandlePauseAsync(goalEngine, context, parts).ConfigureAwait(false); return true; }
        if (subCommand == ResumeLifecycleEnumConstants.Resume) { await HandleResumeAsync(goalEngine, context, parts).ConfigureAwait(false); return true; }
        if (subCommand is ResumeLifecycleEnumConstants.Clear or ResumeLifecycleEnumConstants.Stop or ResumeLifecycleEnumConstants.Off or ResumeLifecycleEnumConstants.Cancel) {
            await HandleClearAsync(goalEngine, context, subCommand, parts).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private async Task HandlePauseAsync(IGoalEngine goalEngine, ChatCommandContext context, string[] parts) {
        if (HasExtraLifecycleArgs(parts, ResumeLifecycleEnumConstants.Pause)) return;
        await RehydrateIfNeededAsync(goalEngine, context).ConfigureAwait(false);
        if (goalEngine.CurrentState is null) { WriteNoGoalToControl("暂停"); return; }
        await goalEngine.PauseAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Warning}◎ /goal 已暂停{AnsiStyleEnumConstants.Reset}");
    }

    private async Task HandleResumeAsync(IGoalEngine goalEngine, ChatCommandContext context, string[] parts) {
        if (HasExtraLifecycleArgs(parts, ResumeLifecycleEnumConstants.Resume)) return;
        await RehydrateIfNeededAsync(goalEngine, context).ConfigureAwait(false);
        if (goalEngine.CurrentState is not { } resumeState) { WriteNoGoalToControl("恢复"); return; }
        if (resumeState.Status != GoalStatus.Paused) {
            TerminalHelper.WriteLine($"目标当前状态: {FormatStatus(resumeState.Status)}，无需恢复");
            return;
        }
        await goalEngine.ResumeAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Success}◎ /goal 已恢复{AnsiStyleEnumConstants.Reset}");
    }

    private async Task HandleClearAsync(IGoalEngine goalEngine, ChatCommandContext context, string subCommand, string[] parts) {
        if (HasExtraLifecycleArgs(parts, subCommand)) return;
        await RehydrateIfNeededAsync(goalEngine, context).ConfigureAwait(false);
        if (goalEngine.CurrentState is null) { WriteNoGoalToControl("清除"); return; }
        await goalEngine.ClearAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine("目标已清除");
    }

    private static async Task RehydrateIfNeededAsync(IGoalEngine goalEngine, ChatCommandContext context) {
        if (goalEngine.CurrentState is null) await goalEngine.RehydrateAsync(context.CancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteGoalDefinitionAsync(IGoalEngine goalEngine, ChatCommandContext context, string args, string subCommand) {
        if (TrySuggestLifecycleSubcommand(subCommand, out var engineSuggestion)) { WriteUnknownSubcommand(subCommand, engineSuggestion); return; }
        var parsed = ParseGoalArgs(args);
        if (parsed.Error is { } parseError) { WriteParseError(parseError); return; }
        if (parsed.IsCron) await ExecuteCronGoalAsync(goalEngine, context, parsed).ConfigureAwait(false);
        else await StartGoalAsync(goalEngine, context, parsed).ConfigureAwait(false);
    }

    private async Task<ChatCommandResult> ExecuteViaRegistryAsync(IGoalRegistry registry, ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (!string.IsNullOrWhiteSpace(context.SessionId)) registry.SetSessionId(context.SessionId);
        await registry.RehydrateAllAsync(context.CancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(args)) {
            var goals = await registry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
            if (goals.Count > 0) ShowGoalsList(goals);
            else await StartGoalSpecCollectionViaRegistryAsync(registry, context, null, null, null).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        var parts = args.Split(' ', 2);
        var subCommand = parts[0].ToLowerInvariant();
        if (subCommand is "status" or "list" or "show") {
            await HandleRegistryStatusAsync(registry, context, subCommand, parts).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        if (await TryExecuteRegistryLifecycleAsync(registry, context, subCommand, parts).ConfigureAwait(false))
            return ChatCommandResult.Continue();
        await ExecuteRegistryDefaultAsync(registry, context, args, subCommand).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private async Task HandleRegistryStatusAsync(IGoalRegistry registry, ChatCommandContext context, string subCommand, string[] parts) {
        if (HasExtraLifecycleArgs(parts, subCommand)) return;
        var statusGoals = await registry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
        if (statusGoals.Count == 1) ShowGoalState(statusGoals[0]);
        else if (statusGoals.Count > 1) ShowGoalsList(statusGoals);
        else ShowNoActiveGoals();
    }

    private async Task<bool> TryExecuteRegistryLifecycleAsync(IGoalRegistry registry, ChatCommandContext context, string subCommand, string[] parts) {
        if (subCommand == ResumeLifecycleEnumConstants.Pause) { await HandleRegistryPauseAsync(registry, context, parts).ConfigureAwait(false); return true; }
        if (subCommand == ResumeLifecycleEnumConstants.Resume) { await HandleRegistryResumeAsync(registry, context, parts).ConfigureAwait(false); return true; }
        if (subCommand is ResumeLifecycleEnumConstants.Clear or ResumeLifecycleEnumConstants.Stop or ResumeLifecycleEnumConstants.Off or ResumeLifecycleEnumConstants.Cancel) {
            await HandleRegistryClearAsync(registry, context, subCommand, parts).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private async Task HandleRegistryPauseAsync(IGoalRegistry registry, ChatCommandContext context, string[] parts) {
        if (HasExtraLifecycleArgs(parts, ResumeLifecycleEnumConstants.Pause)) return;
        var goals = await registry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
        if (goals.Count == 0) { WriteNoGoalToControl("暂停"); return; }
        if (goals.All(g => g.Status == GoalStatus.Paused)) { TerminalHelper.WriteLine("目标已处于暂停状态，无需重复暂停"); return; }
        await registry.PauseAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Warning}◎ /goal 已暂停{AnsiStyleEnumConstants.Reset}");
    }

    private async Task HandleRegistryResumeAsync(IGoalRegistry registry, ChatCommandContext context, string[] parts) {
        if (HasExtraLifecycleArgs(parts, ResumeLifecycleEnumConstants.Resume)) return;
        var goals = await registry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
        if (goals.Count == 0) { WriteNoGoalToControl("恢复"); return; }
        if (!goals.Any(g => g.Status == GoalStatus.Paused)) { TerminalHelper.WriteLine("没有暂停中的目标，无需恢复"); ShowGoalsList(goals); return; }
        await registry.ResumeAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Success}◎ /goal 已恢复{AnsiStyleEnumConstants.Reset}");
    }

    private async Task HandleRegistryClearAsync(IGoalRegistry registry, ChatCommandContext context, string subCommand, string[] parts) {
        if (HasExtraLifecycleArgs(parts, subCommand)) return;
        var goals = await registry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
        if (goals.Count == 0) { WriteNoGoalToControl("清除"); return; }
        await registry.ClearAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine("目标已清除");
    }

    private async Task ExecuteRegistryDefaultAsync(IGoalRegistry registry, ChatCommandContext context, string args, string subCommand) {
        if (TrySuggestLifecycleSubcommand(subCommand, out var suggestion)) { WriteUnknownSubcommand(subCommand, suggestion); return; }
        var parsed = ParseGoalArgs(args);
        if (parsed.Error is { } parseError) { WriteParseError(parseError); return; }
        if (parsed.IsCron) {
            var goalEngine = context.GetCommandServices().GoalEngine;
            if (goalEngine is not null) await ExecuteCronGoalAsync(goalEngine, context, parsed).ConfigureAwait(false);
            return;
        }
        await StartGoalSpecCollectionViaRegistryAsync(registry, context, parsed.Objective, parsed.Constraints, parsed.TokenBudget).ConfigureAwait(false);
    }

    private async Task StartGoalSpecCollectionViaRegistryAsync(
        IGoalRegistry registry,
        ChatCommandContext context,
        string? initialHint,
        List<string>? presetConstraints,
        int? tokenBudget) {
        if (context.Prompt is null) {
            WriteGoalRequiresInteractiveSession();
            return;
        }

        var prompt = GoalSpecPromptBuilder.Build(initialHint, presetConstraints);

        _logger?.LogInformation("启动 GoalSpec 收集流程 via Registry (初始提示: {Hint}, 预填约束: {Count}, 预算: {Budget})",
            initialHint ?? "无", presetConstraints?.Count ?? 0, tokenBudget?.ToString() ?? "无限制");

        TerminalHelper.WriteLine($"{TerminalColors.Info}◎ /goal active — GoalSpec 收集模式{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("  LLM 将逐个询问目标规格字段，收集完成后开始自主工作。");

        if (!string.IsNullOrWhiteSpace(initialHint))
            TerminalHelper.WriteLine($"  初始提示: {initialHint}");
        if (presetConstraints is { Count: > 0 })
            TerminalHelper.WriteLine($"  预填约束: {string.Join(", ", presetConstraints)}");
        if (tokenBudget.HasValue)
            TerminalHelper.WriteLine($"  预算: {tokenBudget.Value} Token");

        try {
            var state = await registry.StartAsync(
                prompt,
                presetConstraints,
                tokenBudget,
                cancellationToken: context.CancellationToken).ConfigureAwait(false);
            ShowCollectionStarted(state);
        } catch (InvalidOperationException ex) {
            ChatCommandBase.HandleError("目标执行", ex);
        }
    }

    private static void ShowGoalsList(IReadOnlyList<GoalState> goals) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Info}◎ 活跃目标列表 ({goals.Count}){AnsiStyleEnumConstants.Reset}");
        foreach (var state in goals) {
            TerminalHelper.WriteLine($"  [{state.GoalId}] {state.Objective} — {FormatStatus(state.Status)}");
        }
        TerminalHelper.NewLine();
    }

    private async Task StartGoalAsync(
        IGoalEngine goalEngine,
        ChatCommandContext context,
        GoalParseResult parsed) {
        if (string.IsNullOrWhiteSpace(parsed.Objective)) {
            WriteParseError("缺少目标描述");
            return;
        }
        if (context.Prompt is null) {
            WriteGoalRequiresInteractiveSession();
            return;
        }

        _logger?.LogInformation("直接启动目标 (目标: {Objective}, 约束: {Count}, 预算: {Budget})",
            parsed.Objective, parsed.Constraints.Count, parsed.TokenBudget?.ToString() ?? "无限制");

        try {
            var state = await goalEngine.StartAsync(
                parsed.Objective,
                parsed.Constraints,
                parsed.TokenBudget,
                verification: parsed.Verification,
                cancellationToken: context.CancellationToken).ConfigureAwait(false);
            ShowGoalStarted(state);
        } catch (InvalidOperationException ex) {
            ChatCommandBase.HandleError("目标执行", ex);
        }
    }

    private async Task ExecuteCronGoalAsync(IGoalEngine goalEngine, ChatCommandContext context, GoalParseResult parsed) {
        if (string.IsNullOrWhiteSpace(parsed.CronExpression)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}错误: 定时模式需要指定 Cron 表达式{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var cronTaskStore = context.GetCommandServices().CronTaskStore;
        if (cronTaskStore is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}错误: Cron 任务存储未注册{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var request = new CreateCronTaskRequest {
            CronExpression = parsed.CronExpression,
            Prompt = parsed.Objective,
            IsRecurring = true,
            IsDurable = true
        };

        CronTask cronTask;
        try {
            cronTask = await cronTaskStore.AddTaskAsync(request, context.CancellationToken).ConfigureAwait(false);
        } catch (ArgumentException) {
            // 存储层校验失败抛的是英文 ArgumentException，直接冒泡会变成「命令执行失败: Invalid cron expression」
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效的 Cron 表达式: {parsed.CronExpression}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("格式: 分 时 日 月 周（5 段空白分隔），例如 */5 * * * * 表示每 5 分钟");
            return;
        }

        TerminalHelper.WriteLine($"{TerminalColors.Success}定时目标已注册{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  Cron: {parsed.CronExpression}");
        TerminalHelper.WriteLine($"  目标: {parsed.Objective}");
        TerminalHelper.WriteLine($"  任务ID: {cronTask.Id}");
    }

    /// <summary>
    /// 解析 /goal 参数 — cron 前缀形态优先判定;其余按位置无关扫描全串提取 --constraint/--budget 选项 token,
    /// 剩余文本拼接为 objective(对齐 usage 文档形态 "/goal [初始提示] [--constraint ...] [--budget N]",目标在前选项在后同样生效)。
    /// </summary>
    /// <param name="args">归一化后的命令参数串。</param>
    /// <returns>解析结果(objective/约束/预算或 cron 表达式)。</returns>
    internal static GoalParseResult ParseGoalArgs(string args) =>
        TryParseCronArgs(args) ?? ParsePositionIndependentOptions(args);

    /// <summary>
    /// 尝试按 --cron/-c 前缀形态解析定时目标参数;cron 用法固定为选项在前,不参与位置无关剥离。
    /// </summary>
    /// <param name="args">命令参数串。</param>
    /// <returns>cron 解析结果;非 cron 前缀形态返回 null。</returns>
    private static GoalParseResult? TryParseCronArgs(string args) {
        var trimmed = args.TrimEnd();
        var isLong = trimmed.Equals("--cron", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("--cron ", StringComparison.OrdinalIgnoreCase);
        var isShort = trimmed.Equals("-c", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("-c ", StringComparison.OrdinalIgnoreCase);
        if (!isLong && !isShort) {
            return null;
        }

        var prefixLength = isLong ? "--cron".Length : "-c".Length;
        var rest = trimmed.Length <= prefixLength ? string.Empty : trimmed[prefixLength..].TrimStart();
        if (rest.Length == 0) {
            return new GoalParseResult(string.Empty, [], null, null, true);
        }

        // 斜杠命令不做 shell 解析：用户按习惯给含空格的表达式加引号时，引号会原样进入参数。
        // 先剥掉外层引号，否则 "'*/5 * * * *'" 会被拆成带引号的五段并被判为非法表达式。
        if (rest[0] is '\'' or '"') {
            var quote = rest[0];
            var endQuote = rest.IndexOf(quote, 1);
            rest = endQuote > 0
                ? $"{rest[1..endQuote]} {rest[(endQuote + 1)..]}"
                : rest[1..];
        }

        var tokens = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 5) {
            return new GoalParseResult(string.Empty, [], null, null, true);
        }

        var cronExpr = string.Join(' ', tokens[..5]);
        var desc = tokens.Length > 5 ? string.Join(' ', tokens[5..]) : string.Empty;
        return new GoalParseResult(desc.Trim(), [], null, cronExpr, true);
    }

    /// <summary>
    /// 位置无关解析 --constraint/--budget 选项 — 逐 token 扫描全串,选项 token(含其值)被剥离,普通 token 累积为 objective。
    /// </summary>
    /// <param name="args">命令参数串。</param>
    /// <returns>解析结果(objective 为剥离选项后的剩余文本拼接)。</returns>
    private static GoalParseResult ParsePositionIndependentOptions(string args) {
        var constraints = new List<string>();
        int? tokenBudget = null;
        string? verification = null;
        string? error = null;
        var objectiveParts = new List<string>();
        var remaining = args;

        while (remaining.Length > 0) {
            remaining = remaining.TrimStart();
            if (remaining.Length == 0) {
                break;
            }

            if (TryExtractOptionValue(remaining, "--constraint", out var constraint, out var afterOption)) {
                if (string.IsNullOrWhiteSpace(constraint)) {
                    error ??= "--constraint 需要一个值（如 --constraint '不许改公共 API'）";
                } else {
                    constraints.Add(constraint);
                }
                remaining = afterOption;
            } else if (TryExtractOptionValue(remaining, "--verify", out var verify, out afterOption)) {
                if (string.IsNullOrWhiteSpace(verify)) {
                    error ??= "--verify 需要一个值（如 --verify '运行相关测试并贴出输出'）";
                } else {
                    verification = verify;
                }
                remaining = afterOption;
            } else if (TryExtractOptionValue(remaining, "--budget", out var budget, out afterOption)) {
                // 显式给了预算却解析失败不能静默变成「无限制」—— 用户以为有成本上限
                if (int.TryParse(budget, out var parsed) && parsed > 0) {
                    tokenBudget = parsed;
                } else {
                    error ??= $"无效的 --budget 值: {(budget.Length == 0 ? "(空)" : budget)}（需要正整数 token 数）";
                }
                remaining = afterOption;
            } else {
                remaining = ExtractWord(remaining, out var word);
                if (word.StartsWith("--", StringComparison.Ordinal)) {
                    error ??= $"未知选项: {word}（支持 --constraint、--verify 与 --budget；定时目标用 --cron 前缀）";
                    continue;
                }
                objectiveParts.Add(word);
            }
        }

        return new GoalParseResult(string.Join(' ', objectiveParts).Trim(), constraints, tokenBudget, null, false, error, verification);
    }

    /// <summary>
    /// 尝试从 remaining 开头提取指定选项名的值(引号或单词形态);
    /// 要求选项名后为空格或结尾(词边界),避免 "--constraintX" 之类前缀误匹配。
    /// </summary>
    /// <param name="remaining">待扫描的剩余参数串。</param>
    /// <param name="optionName">选项名(如 --constraint)。</param>
    /// <param name="value">提取到的选项值。</param>
    /// <param name="after">提取后剩余的参数串。</param>
    /// <returns>remaining 开头匹配指定选项时返回 true。</returns>
    private static bool TryExtractOptionValue(string remaining, string optionName, out string value, out string after) {
        if (!remaining.StartsWith(optionName, StringComparison.OrdinalIgnoreCase) ||
            (remaining.Length > optionName.Length && remaining[optionName.Length] != ' ')) {
            (value, after) = (string.Empty, remaining);
            return false;
        }

        value = ExtractQuotedOrWord(remaining[optionName.Length..].TrimStart(), out after);
        return true;
    }

    /// <summary>
    /// 提取 remaining 的首个普通 token(至空格为止)入 objective,返回其后的剩余部分。
    /// </summary>
    /// <param name="remaining">待扫描的剩余参数串。</param>
    /// <param name="word">提取到的普通 token。</param>
    /// <returns>token 之后的剩余参数串。</returns>
    private static string ExtractWord(string remaining, out string word) {
        var spaceIdx = remaining.IndexOf(' ');
        if (spaceIdx < 0) {
            word = remaining;
            return string.Empty;
        }

        word = remaining[..spaceIdx];
        return remaining[(spaceIdx + 1)..];
    }

    private static string ExtractQuotedOrWord(string input, out string remaining) {
        if (string.IsNullOrEmpty(input)) {
            remaining = string.Empty;
            return string.Empty;
        }

        if (input[0] is '\'' or '"') {
            var quote = input[0];
            var endIdx = input.IndexOf(quote, 1);
            if (endIdx > 0) {
                remaining = input[(endIdx + 1)..];
                return input[1..endIdx];
            }
        }

        var spaceIdx = input.IndexOf(' ');
        if (spaceIdx > 0) {
            remaining = input[(spaceIdx + 1)..];
            return input[..spaceIdx];
        }

        remaining = string.Empty;
        return input;
    }

    private static void WriteGoalRequiresInteractiveSession() {
        TerminalHelper.WriteLine($"{TerminalColors.Warning}当前没有交互式会话，无法持续运行自主目标，未启动 Goal{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("请在交互式终端运行 /goal <目标>；已有目标可用 /goal status 查看。");
    }

    private static void ShowNoActiveGoals() {
        TerminalHelper.WriteLine("当前没有活跃目标");
    }

    private static void ShowStatus(IGoalEngine goalEngine) {
        var state = goalEngine.CurrentState;
        if (state is null) {
            TerminalHelper.WriteLine("当前没有活跃目标");
            return;
        }

        ShowGoalState(state);
    }

    private static void ShowGoalState(GoalState state) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Info}◎ /goal {FormatStatus(state.Status)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  目标: {FormatObjectiveForDisplay(state.Objective)}");
        if (!string.IsNullOrWhiteSpace(state.Verification))
            TerminalHelper.WriteLine($"  验证: {FormatObjectiveForDisplay(state.Verification)}");
        TerminalHelper.WriteLine($"  ID: {state.GoalId}");
        TerminalHelper.WriteLine($"  状态: {FormatStatus(state.Status)}");
        TerminalHelper.WriteLine($"  轮数: {state.TurnsCompleted}");
        TerminalHelper.WriteLine($"  Token: {state.TokensUsed}{(state.TokenBudget.HasValue ? $" / {state.TokenBudget.Value}" : "")}");
        TerminalHelper.WriteLine($"  已用时间: {state.Elapsed:hh\\:mm\\:ss}");

        if (state.Mode == GoalMode.Swarm) {
            TerminalHelper.WriteLine("  模式: 蜂群 DAG");
            ShowSwarmNodes(state);
        }

        if (state.Constraints.Count > 0) {
            TerminalHelper.WriteLine($"  约束: {string.Join(", ", state.Constraints)}");
        }

        if (state.LastEvaluation is not null) {
            var evalColor = state.LastEvaluation.IsCompleted ? TerminalColors.Success : TerminalColors.Warning;
            TerminalHelper.WriteLine($"  评估器: {evalColor}{state.LastEvaluation.Reason}{AnsiStyleEnumConstants.Reset}");
        }

        TerminalHelper.WriteLine($"  下一步: {BuildNextStepHint(state.Status, state.Mode)}");
        TerminalHelper.NewLine();
    }

    /// <summary>按当前状态给出一条可操作的下一步提示；达成/终态由 AI 关闭目标，用户可直接开启新目标。</summary>
    private static string BuildNextStepHint(GoalStatus status, GoalMode mode) => status switch {
        GoalStatus.Pursuing when mode == GoalMode.Swarm => "/goal pause 暂停（同时停止全部子代理）；Esc 两次也可停止蜂群",
        GoalStatus.Pursuing => "/goal pause 暂停目标执行",
        GoalStatus.Paused when mode == GoalMode.Swarm => "/goal resume 恢复未屏蔽子代理；或自然语言让主代理用 swarm_control 重启单个/分组、屏蔽跑偏子代理",
        GoalStatus.Paused => "/goal resume 恢复执行",
        GoalStatus.Achieved => "目标已达成，发送新消息继续对话，或 /goal <新目标> 开启新目标",
        _ => "发送新消息继续对话，或 /goal <新目标> 开启新目标",
    };

    /// <summary>
    /// 目标启动回执 — 直接展示用户目标与状态，不再展示 GoalSpec 收集提示词。
    /// </summary>
    internal static void ShowGoalStarted(GoalState state) {
        TerminalHelper.NewLine();
        var commandLabel = state.Mode == GoalMode.Swarm ? "/goal_swarm" : "/goal";
        TerminalHelper.WriteLine($"{TerminalColors.Info}◎ {commandLabel} 已启动{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  目标: {FormatObjectiveForDisplay(state.Objective)}");
        if (!string.IsNullOrWhiteSpace(state.Verification))
            TerminalHelper.WriteLine($"  验证: {FormatObjectiveForDisplay(state.Verification)}");
        TerminalHelper.WriteLine($"  ID: {state.GoalId}");
        TerminalHelper.WriteLine($"  状态: {FormatStatus(state.Status)}");
        if (state.Mode == GoalMode.Swarm)
            TerminalHelper.WriteLine("  模式: 蜂群 DAG（拓扑生成中，/goal status 查看进度）");
        TerminalHelper.NewLine();
    }

    private static void ShowSwarmNodes(GoalState state) {
        if (state.SwarmNodes.Count == 0) {
            TerminalHelper.WriteLine("  子目标: 规划中...");
            return;
        }
        var completed = state.SwarmNodes.Count(n => n.Status == GoalNodeStatus.Completed);
        var blocked = state.SwarmNodes.Count(n => n.IsBlocked);
        var blockedSuffix = blocked > 0 ? $"，屏蔽 {blocked}" : string.Empty;
        TerminalHelper.WriteLine($"  子目标: {completed}/{state.SwarmNodes.Count} 已完成{blockedSuffix}（可用 #序号 或 NodeId 控制）");
        for (var i = 0; i < state.SwarmNodes.Count; i++) {
            var node = state.SwarmNodes[i];
            var status = node.Status switch {
                GoalNodeStatus.Pending => "待执行",
                GoalNodeStatus.Running => "进行中",
                GoalNodeStatus.Communicating => "沟通",
                GoalNodeStatus.Stopped => "停止",
                GoalNodeStatus.Completed => "已完成",
                GoalNodeStatus.Failed => "失败",
                GoalNodeStatus.Skipped => "跳过",
                _ => node.Status.ToString(),
            };
            var blockedFlag = node.IsBlocked ? " [已屏蔽]" : string.Empty;
            var deps = node.DependsOn.Count > 0 ? $" ← {string.Join(",", node.DependsOn)}" : string.Empty;
            TerminalHelper.WriteLine($"    #{i + 1} [{status}]{blockedFlag} {node.NodeId} — {node.Title}{deps}（轮 {node.TurnsCompleted}，Token {node.TokensUsed}，快照 {node.ConversationSnapshot.Count} 条）");
            if (!string.IsNullOrWhiteSpace(node.StopReason))
                TerminalHelper.WriteLine($"      原因: {node.StopReason}");
            if (node.Status == GoalNodeStatus.Failed && !string.IsNullOrWhiteSpace(node.Error))
                TerminalHelper.WriteLine($"      错误: {node.Error}");
        }
    }

    /// <summary>GoalSpec 收集模式启动回执（旧 Registry 路径保留）。</summary>
    private static void ShowCollectionStarted(GoalState state) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Info}◎ /goal 已启动{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  ID: {state.GoalId}");
        TerminalHelper.WriteLine($"  状态: {FormatStatus(state.Status)}");
        TerminalHelper.NewLine();
    }

    /// <summary>目标展示摘要 — 只取首行并限长，避免多行内部提示词整段灌屏</summary>
    private static string FormatObjectiveForDisplay(string objective) {
        var text = objective.Trim();
        var span = text.AsSpan();
        var firstLineBreak = span.IndexOfAny('\r', '\n');
        if (firstLineBreak >= 0)
            text = span[..firstLineBreak].ToString();
        const int maxLength = 80;
        return text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength), "…");
    }

    /// <summary>选项解析失败时的统一回执 — 引擎与注册表路径共用，避免带着错误配置静默启动。</summary>
    private static void WriteParseError(string message) {
        TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("用法: /goal <目标> [--constraint '约束'] [--verify '验证方式'] [--budget <token数>]");
    }

    /// <summary>暂停/恢复无目标时的诚实回执 — 引擎与注册表路径共用。</summary>
    /// <summary>
    /// 生命周期子命令不接受额外参数 — /goal clear extra 以前会静默 clear，拼错也可能清掉目标。
    /// </summary>
    private static bool HasExtraLifecycleArgs(string[] parts, string subCommand) {
        if (parts.Length <= 1 || string.IsNullOrWhiteSpace(parts[1])) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {parts[1]}。用法: /goal {subCommand}{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private static void WriteNoGoalToControl(string action) {
        TerminalHelper.WriteLine(
            $"{TerminalColors.Warning}当前没有进行中的目标，无法{action}（/goal <描述> 启动新目标）{AnsiStyleEnumConstants.Reset}");
    }

    private static readonly string[] KnownLifecycleSubcommands =
        ["status", "list", "show", "pause", "resume", "clear", "stop", "off", "cancel"];

    /// <summary>
    /// 子命令拼错（如 rest/resum）时给出纠错建议 —— 否则会被 default 当成目标描述直接启动新目标，
    /// 用户以为在操作旧目标，实际开了新目标。仅对短 ASCII 单词做 1 次编辑距离匹配，不拦中文目标。
    /// </summary>
    private static bool TrySuggestLifecycleSubcommand(string subCommand, out string suggestion) {
        suggestion = string.Empty;
        if (subCommand.Length < 3 || subCommand.Length > 10) return false;
        foreach (var ch in subCommand) {
            if (ch > 127) return false;
        }
        foreach (var known in KnownLifecycleSubcommands) {
            if (Math.Abs(known.Length - subCommand.Length) > 1) continue;
            if (IsWithinOneEdit(subCommand, known)) {
                suggestion = known;
                return true;
            }
        }
        return false;
    }

    private static bool IsWithinOneEdit(string a, string b) {
        if (a.Length == b.Length) {
            var diffs = 0;
            for (var i = 0; i < a.Length; i++) {
                if (a[i] != b[i]) diffs++;
            }
            return diffs <= 1;
        }

        var shorter = a.Length < b.Length ? a : b;
        var longer = a.Length < b.Length ? b : a;
        int si = 0, li = 0, skipped = 0;
        while (si < shorter.Length && li < longer.Length) {
            if (shorter[si] == longer[li]) {
                si++;
                li++;
                continue;
            }
            if (++skipped > 1) return false;
            li++;
        }
        return true;
    }

    private static void WriteUnknownSubcommand(string subCommand, string suggestion) {
        TerminalHelper.WriteLine($"{TerminalColors.Error}未知子命令: {subCommand}。你是想用 /goal {suggestion}？{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("  可用: /goal status | pause | resume | clear；启动新目标: /goal <目标> [--constraint '约束'] [--verify '验证方式'] [--budget <token数>]");
    }

    private static string FormatStatus(GoalStatus status) => status switch {
        GoalStatus.Pursuing => $"{TerminalColors.Success}运行中{AnsiStyleEnumConstants.Reset}",
        GoalStatus.Paused => $"{TerminalColors.Warning}已暂停{AnsiStyleEnumConstants.Reset}",
        GoalStatus.Achieved => $"{TerminalColors.Success}已完成{AnsiStyleEnumConstants.Reset}",
        GoalStatus.Unmet => $"{TerminalColors.Error}未完成{AnsiStyleEnumConstants.Reset}",
        GoalStatus.BudgetLimited => $"{TerminalColors.Warning}预算耗尽{AnsiStyleEnumConstants.Reset}",
        _ => status.ToString()
    };
}

internal sealed record GoalParseResult(
    string Objective,
    List<string> Constraints,
    int? TokenBudget,
    string? CronExpression,
    bool IsCron,
    string? Error = null,
    string? Verification = null);