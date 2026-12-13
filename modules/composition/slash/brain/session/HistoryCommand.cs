
namespace JoinCode.ChatCommands;

/// <summary>
/// /history 命令 - 查看聊天历史
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.History, Description = "查看聊天历史", Usage = "/history", Category = ChatCommandCategory.Session, Aliases = ["hist"], ExposeToMcp = true, IsAvailableWithoutLogin = true)]
public sealed class HistoryCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /history 命令，输出当前会话的聊天历史消息列表。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>表示异步操作的任务，承载命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (RejectUnexpectedArguments(context)) return ChatCommandResult.Continue();

        await DisplayMessageListAsync(context.GetCommandServices().ChatService).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task DisplayMessageListAsync(IChatService chatService) {
        var history = await chatService.GetMessageListAsync().ConfigureAwait(false);
        TerminalHelper.WriteLine("=== 聊天历史 ===");

        // 只展示对话消息 — system 是整段系统提示词（机器内部上下文），tool 是工具原始载荷，
        // 原样打印会把用户终端刷屏并暴露内部提示词
        var visible = history?.Where(m =>
            !string.Equals(m.Role, MessageRoleEnumConstants.System, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(m.Role, MessageRoleEnumConstants.Tool, StringComparison.OrdinalIgnoreCase)).ToList();

        if (visible is null || visible.Count == 0) {
            TerminalHelper.WriteLine("(暂无聊天历史)");
            return;
        }

        foreach (var message in visible) {
            var role = message.Role.ToLowerInvariant() switch {
                MessageRoleEnumConstants.User => "用户",
                MessageRoleEnumConstants.Assistant => "AI",
                _ => message.Role
            };
            TerminalHelper.WriteLine($"[{role}]: {message.Content}");
        }
    }
}