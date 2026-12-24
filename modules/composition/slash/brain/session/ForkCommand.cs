namespace JoinCode.ChatCommands;

/// <summary>
/// /fork 命令 — 创建当前对话的分支，复制主对话消息到新会话 ID。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Fork, Description = "创建当前对话的分支", Usage = "/fork [name]", Category = ChatCommandCategory.Session, ArgumentHint = "[name]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("name", Type = "string", Description = "分支名称,省略时从首条用户消息推导")]
public sealed class ForkCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /fork 命令，复制当前会话主对话消息到新分支会话。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var customTitle = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(customTitle)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("创建当前对话的分支；省略 name 时从首条用户消息推导分支标题");
            return ChatCommandResult.Continue();
        }
        if (customTitle.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {customTitle}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var transcriptService = ChatCommandBase.GetService<JoinCode.Abstractions.Interfaces.ITranscriptService>(context, typeof(JoinCode.Abstractions.Interfaces.ITranscriptService));

        if (transcriptService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}会话转录服务不可用{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var currentSessionId = context.SessionId;
        if (currentSessionId.IsEmpty) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}当前无活跃会话{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        try {
            var entries = await transcriptService.LoadTranscriptAsync(
                currentSessionId, context.CancellationToken).ConfigureAwait(false);

            if (entries.Count == 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}当前会话没有消息，无法创建分支{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            var forkSessionId = SessionId.From(global::Core.Utils.SessionIdFactory.CreateFork(currentSessionId.Value));

            var mainEntries = entries
                .Where(e => !e.IsSidechain)
                .ToList();

            if (mainEntries.Count == 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}没有可分支的主对话消息{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            var forkEntries = BuildForkEntries(mainEntries, forkSessionId);

            await transcriptService.AppendEntriesAsync(
                forkSessionId, forkEntries, context.CancellationToken).ConfigureAwait(false);

            WriteForkCompletion(forkSessionId, customTitle, mainEntries, forkEntries, currentSessionId);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("创建分支", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static void WriteForkCompletion(
        SessionId forkSessionId, string customTitle, List<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> mainEntries,
        List<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> forkEntries, SessionId currentSessionId) {
        var firstPrompt = DeriveFirstPrompt(mainEntries);
        var baseName = !string.IsNullOrEmpty(customTitle) ? customTitle : firstPrompt;
        var effectiveTitle = $"{baseName} (Branch)";
        WriteForkSummary(forkSessionId, effectiveTitle, forkEntries.Count, currentSessionId);
    }

    private static List<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> BuildForkEntries(
        List<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> mainEntries, SessionId forkSessionId) {
        var forkEntries = new List<JoinCode.Abstractions.LLM.Chat.TranscriptEntry>();
        foreach (var entry in mainEntries) {
            forkEntries.Add(new JoinCode.Abstractions.LLM.Chat.TranscriptEntry {
                SessionId = forkSessionId,
                Role = entry.Role,
                Content = entry.Content,
                Timestamp = entry.Timestamp,
                ModelId = entry.ModelId,
                PromptTokens = entry.PromptTokens,
                CompletionTokens = entry.CompletionTokens,
                AgentId = entry.AgentId,
                IsSidechain = false,
                ToolName = entry.ToolName,
                ToolUseId = entry.ToolUseId,
            });
        }
        return forkEntries;
    }

    private static void WriteForkSummary(SessionId forkSessionId, string effectiveTitle, int messageCount, SessionId currentSessionId) {
        TerminalHelper.WriteLine($"{TerminalColors.Success}已创建对话分支{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  分支 ID: {forkSessionId}");
        TerminalHelper.WriteLine($"  标题: {effectiveTitle}");
        TerminalHelper.WriteLine($"  消息数: {messageCount}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"使用 /resume {forkSessionId} 恢复到分支");
        TerminalHelper.WriteLine($"使用 /resume {currentSessionId} 返回原始会话");
    }

    private static string DeriveFirstPrompt(IReadOnlyList<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> entries) {
        var firstUser = entries.FirstOrDefault(e =>
            e.Role.Equals(MessageRoleEnumConstants.User, StringComparison.OrdinalIgnoreCase));

        if (firstUser is null)
            return "Branched conversation";

        var content = firstUser.Content.Trim();
        if (string.IsNullOrEmpty(content))
            return "Branched conversation";

        var singleLine = content.Replace('\n', ' ').Replace('\r', ' ');
        while (singleLine.Contains("  ", StringComparison.Ordinal))
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);

        return singleLine.Length > 100
            ? string.Concat(singleLine.AsSpan(0, 97), "...")
            : singleLine;
    }
}