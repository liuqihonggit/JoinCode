namespace JoinCode.ChatCommands;

/// <summary>
/// /rewind 命令 - 撤回对话历史 / 概括到此
/// 对齐 TS: src/commands/rewind/rewind.ts
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Rewind, Description = "恢复代码和/或对话到之前的状态", Usage = "/rewind [last|<n>|all|summarize <n>]", Aliases = ["checkpoint"], Category = ChatCommandCategory.Session, IsAvailableWithoutLogin = true)]
[ChatCommandArg("target", Type = "string", Description = "撤回目标: last=最后一轮(默认), all=全部历史, <n>=撤回到第 n 条消息索引, summarize <n>=把前 n 条消息概括为摘要并原样保留其后的消息", Default = "last", Enum = new[] { "last", "all", "summarize" })]
public sealed class RewindCommand : ChatCommandBase {
    private const string BaseUsageText = "/rewind [last|<n>|all]";
    private const string UsageText = "/rewind [last|<n>|all|summarize <n>]";

    /// <summary>命令名称。</summary>
    public override string Name => ChatCommandNameEnumConstants.Rewind;
    /// <summary>命令描述。</summary>
    public override string Description => "恢复代码和/或对话到之前的状态";
    /// <summary>命令用法提示。</summary>
    public override string Usage => UsageText;
    /// <summary>命令别名列表。</summary>
    public override string[] Aliases => new[] { "checkpoint" };
    /// <summary>参数提示文本。</summary>
    public override string ArgumentHint => "[last|<n>|all|summarize <n>]";

    /// <summary>
    /// 执行 /rewind 命令，根据参数撤回到最后一轮、指定索引或全部清空对话历史；
    /// 总开关开启时支持 summarize &lt;n&gt; 把前 n 条消息概括为摘要并保留其后的消息。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArg = ChatCommandBase.Unquote(GetNormalizedArgs(context));
        var summarizeEnabled = JccFeatureFlags.RewindSummarizeEnabled;
        if (ChatCommandBase.IsHelpFlag(rawArg)) {
            PrintHelp(summarizeEnabled);
            return ChatCommandResult.Continue();
        }
        if (summarizeEnabled && ChatCommandBase.TryTakeSubCommand(rawArg, "summarize", out var boundaryArg)) {
            return await ExecuteSummarizeAsync(context, boundaryArg).ConfigureAwait(false);
        }
        var arg = rawArg.ToLowerInvariant();

        RewindResult result;

        if (string.IsNullOrEmpty(arg) || arg == "last") {
            result = await context.GetCommandServices().ChatService.RewindLastTurnAsync(context.CancellationToken).ConfigureAwait(false);
            PrintResult("最后一轮对话", result);
        } else if (arg == "all") {
            result = await context.GetCommandServices().ChatService.RewindToStartAsync(context.CancellationToken).ConfigureAwait(false);
            PrintResult("会话初始状态", result);
        } else if (int.TryParse(arg, out var index)) {
            if (index < 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效消息索引: {index}（必须为非负整数）{AnsiStyleEnumConstants.Reset}");
                PrintHelp(summarizeEnabled);
                return ChatCommandResult.Continue();
            }
            result = await context.GetCommandServices().ChatService.RewindToMessageIndexAsync(index, context.CancellationToken).ConfigureAwait(false);
            PrintResult($"消息索引 {index}", result);
        } else {
            PrintUnknown(arg, summarizeEnabled);
            return ChatCommandResult.Continue();
        }

        return ChatCommandResult.Continue();
    }

    // 概括到此 — 截断到边界（让模型只看到前缀）→ 生成部分压缩摘要 → 重建「摘要 + 边界后的保留消息」窗口；
    // 摘要生成失败时回滚为原对话历史。
    private static async Task<ChatCommandResult> ExecuteSummarizeAsync(ChatCommandContext context, string boundaryArg) {
        boundaryArg = ChatCommandBase.Unquote(boundaryArg);
        if (string.IsNullOrEmpty(boundaryArg) || ChatCommandBase.IsHelpFlag(boundaryArg)) {
            TerminalHelper.WriteLine("用法: /rewind summarize <n>");
            return ChatCommandResult.Continue();
        }
        if (!int.TryParse(boundaryArg, out var boundary)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效消息索引: {boundaryArg}（必须为正整数）{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /rewind summarize <n>");
            return ChatCommandResult.Continue();
        }
        if (context.Services?.GetService(typeof(IChatContextManager)) is not IChatContextManager contextManager) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}当前环境不支持概括到此（缺少上下文管理器）{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        var dialogue = await contextManager.GetDialogueMessagesAsync(context.CancellationToken).ConfigureAwait(false) ?? [];
        var invalid = RewindSummarizePlan.ValidateBoundary(boundary, dialogue.Count);
        if (invalid is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{invalid}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        var chat = context.GetCommandServices().ChatService;
        var rewind = await chat.RewindToMessageIndexAsync(boundary, context.CancellationToken).ConfigureAwait(false);
        if (!rewind.Success) {
            PrintResult($"消息索引 {boundary}", rewind);
            return ChatCommandResult.Continue();
        }
        TerminalHelper.WriteLine($"正在概括前 {boundary} 条消息...");
        var summary = await TryGenerateSummaryAsync(chat, context).ConfigureAwait(false);
        if (summary is null) {
            await RecoverDialogueAsync(chat, dialogue, context.CancellationToken).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        return await ApplySummaryAsync(chat, summary, dialogue, boundary, context).ConfigureAwait(false);
    }

    // 向模型请求「概括到此」摘要（部分压缩 UpTo 模板）；失败 / 空响应返回 null。
    private static async Task<string?> TryGenerateSummaryAsync(IChatService chat, ChatCommandContext context) {
        var prompt = Core.Prompts.Templates.Memory.CompactPromptTemplate.GetPartialCompactPrompt(null, CompactDirection.UpTo);
        try {
            var raw = await chat.SendMessageAsync(prompt, context.CancellationToken).ConfigureAwait(false);
            if (ChatCommandBase.IsEmptyResponseFallback(raw)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成摘要（模型或网络不可用），请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
                return null;
            }
            return Core.Prompts.Templates.Memory.CompactPromptTemplate.FormatCompactSummary(raw);
        } catch (Exception ex) {
            HandleError("生成摘要", ex);
            return null;
        }
    }

    // 写入「摘要 + 边界后保留消息」窗口；失败回滚为原对话历史，成功输出回执。
    private static async Task<ChatCommandResult> ApplySummaryAsync(
        IChatService chat,
        string summary,
        IReadOnlyList<ApiMessage> dialogue,
        int boundary,
        ChatCommandContext context) {
        var tail = dialogue.Skip(boundary).ToList();
        try {
            await chat.SummarizeHistoryUpToAsync(summary, tail, context.CancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            HandleError("概括到此", ex);
            await RecoverDialogueAsync(chat, dialogue, context.CancellationToken).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }
        TerminalHelper.WriteLine(RewindSummarizePlan.FormatReceipt(JccFeatureFlags.RewindSummarizeReportEnabled, boundary, tail.Count));
        return ChatCommandResult.Continue();
    }

    // 失败回滚 — 用空摘要回放原对话历史并如实告知是否恢复成功。
    private static async Task RecoverDialogueAsync(IChatService chat, IReadOnlyList<ApiMessage> dialogue, CancellationToken ct) {
        try {
            await chat.SummarizeHistoryUpToAsync(null, dialogue, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine("已恢复原对话历史");
        } catch (Exception ex) {
            HandleError("恢复对话历史", ex);
        }
    }

    private static void PrintHelp(bool summarizeEnabled) {
        TerminalHelper.WriteLine($"用法: {(summarizeEnabled ? UsageText : BaseUsageText)}");
        TerminalHelper.WriteLine("  last — 撤回最后一轮对话（默认）");
        TerminalHelper.WriteLine("  <n>  — 撤回到第 n 条消息");
        TerminalHelper.WriteLine("  all  — 撤回全部对话历史");
        if (summarizeEnabled) TerminalHelper.WriteLine("  summarize <n> — 把前 n 条消息概括为摘要，保留其后的消息");
    }

    private static void PrintUnknown(string arg, bool summarizeEnabled) {
        TerminalHelper.WriteLine($"未知参数: {arg}");
        PrintHelp(summarizeEnabled);
    }

    private static void PrintResult(string target, RewindResult result) {
        if (!result.Success) {
            TerminalHelper.WriteLine($"撤回失败：{result.ErrorMessage}");
            return;
        }

        // 移除 0 条不是「撤回成功」——空会话或已在目标位置时要如实说明，避免假成功回执
        if (result.RemovedCount == 0) {
            TerminalHelper.WriteLine(result.RemainingCount == 0
                ? "当前没有可撤回的对话"
                : $"已在{target}：没有消息需要移除（剩余 {result.RemainingCount} 条）");
            return;
        }

        TerminalHelper.WriteLine($"已撤回到 {target}：移除 {result.RemovedCount} 条消息，剩余 {result.RemainingCount} 条");
    }
}
