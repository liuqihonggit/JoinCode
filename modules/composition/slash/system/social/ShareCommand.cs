namespace JoinCode.ChatCommands;

/// <summary>
/// /share 命令 — 对齐 TS share/
/// TS 使用 ClipboardService + 文件导出分享对话/代码片段
/// 对齐内容：对话导出为 Markdown + 保存到文件
/// 架构差异：TS 有 React 分享面板+URL分享，C# 为文件导出
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Share, Description = "生成可分享的对话内容", Usage = "/share", Category = ChatCommandCategory.Social)]
public sealed class ShareCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /share 命令 — 收集对话历史生成 Markdown 分享内容并保存到 shares 目录
    /// </summary>
    /// <param name="context">命令执行上下文，包含会话 ID 与取消令牌</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (!string.IsNullOrEmpty(args)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Primary}生成分享内容...{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();

        try {
            var history = await context.GetCommandServices().ChatService.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);

            // 只分享用户与助手的对话 —— 系统提示词/工具载荷属于内部上下文，不能出现在分享文件里
            var dialogue = history.Where(m =>
                string.Equals(m.Role, MessageRoleEnumConstants.User, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Role, MessageRoleEnumConstants.Assistant, StringComparison.OrdinalIgnoreCase)).ToList();

            if (dialogue.Count == 0) {
                TerminalHelper.WriteLine($"  {TerminalColors.Muted}暂无对话内容可分享{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            var content = BuildShareContent(context.SessionId, dialogue);

            TerminalHelper.WriteLine($"{TerminalColors.Success}分享内容已生成{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"  长度: {content.Length:N0} 字符");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("--- 预览（前500字符）---");
            TerminalHelper.WriteLine(content.SafeTruncate(500));
            TerminalHelper.WriteLine("--- 结束 ---");

            await TrySaveShareFileAsync(context, content).ConfigureAwait(false);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("生成分享内容", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static string BuildShareContent(string? sessionId, List<ApiMessageRecord> dialogue) {
        var sb = new StringBuilder();
        sb.AppendLine($"# JoinCode 对话分享");
        sb.AppendLine($"> 会话ID: {sessionId}");
        sb.AppendLine($"> 时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"> 消息数: {dialogue.Count}");
        sb.AppendLine();

        foreach (var msg in dialogue) {
            var roleLabel = string.Equals(msg.Role, MessageRoleEnumConstants.User, StringComparison.OrdinalIgnoreCase)
                ? "👤 用户" : "🤖 助手";

            sb.AppendLine($"## {roleLabel}");
            sb.AppendLine(msg.Content);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static async Task TrySaveShareFileAsync(ChatCommandContext context, string content) {
        try {
            var sharePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                AppDataConstants.AppDataFolder, "shares",
                $"share-{DateTime.Now:yyyyMMdd-HHmmss}.md");

            var dir = Path.GetDirectoryName(sharePath);
            var fs = context.GetCommandServices().FileSystem;
            if (!string.IsNullOrEmpty(dir) && !fs.DirectoryExists(dir))
                DirectoryHelper.EnsureDirectoryExists(fs, dir);

            await fs.WriteAllTextAsync(sharePath, content, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine($"{TerminalColors.Success}已保存到: {sharePath}{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            TerminalHelper.NewLine();
            ChatCommandBase.HandleError("保存分享文件", ex);
        }
    }
}