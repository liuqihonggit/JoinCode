namespace JoinCode.ChatCommands;

/// <summary>
/// /feedback 命令 — 提交用户反馈
/// 将反馈文本经 FeedbackRedactor 脱敏后保存到 feedback 目录
/// 支持别名 /bug
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Feedback, Description = "提交反馈", Usage = "/feedback [反馈内容]", Category = ChatCommandCategory.Social, Aliases = ["bug"], ArgumentHint = "[反馈内容]", IsHidden = true)]
[ChatCommandArg("feedback", Type = "string", Description = "反馈内容文本")]
public sealed class FeedbackCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /feedback 命令 — 无参数时显示输入引导，有参数时脱敏并保存反馈
    /// </summary>
    /// <param name="context">命令执行上下文，包含反馈文本与取消令牌</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var feedbackText = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));

        // --help/-h 不能被当成反馈正文存盘（会写出 feedback_*_*.md 垃圾文件）
        if (feedbackText is "--help" or "-h" or "help") {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /feedback 侧边栏在小终端下会折行");
            return ChatCommandResult.Continue();
        }

        if (string.IsNullOrWhiteSpace(feedbackText)) {
            // 非交互（管道/脚本）里没有「请输入」的后续输入通道，必须直接给用法
            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine($"用法: {Usage}");
                TerminalHelper.WriteLine("示例: /feedback 侧边栏在小终端下会折行");
                return ChatCommandResult.Continue();
            }

            var userInputState = new FeedbackState {
                Step = FeedbackStep.UserInput,
                Description = "",
            };

            TerminalHelper.WriteLine(new FeedbackRenderer().Render(userInputState));
            return ChatCommandResult.Continue();
        }

        var appDataPath = AppDataConstants.Paths.JccDirectory;
        var feedbackDir = Path.Combine(appDataPath, "feedback");
        var fs = context.GetCommandServices().FileSystem;
        DirectoryHelper.EnsureDirectoryExists(fs, feedbackDir);

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var fileName = $"feedback_{timestamp}.md";
        var filePath = Path.Combine(feedbackDir, fileName);

        var redactedText = FeedbackRedactor.Redact(feedbackText);
        var content = $"# 反馈\n\n**时间**: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\n{redactedText}\n";
        await fs.WriteAllTextAsync(filePath, content, context.CancellationToken).ConfigureAwait(false);

        var state = new FeedbackState {
            Step = FeedbackStep.Done,
            Description = feedbackText,
            IsSuccess = true,
        };

        TerminalHelper.WriteLine(new FeedbackRenderer().Render(state));
        TerminalHelper.WriteLine($"  {TerminalColors.Muted}已保存到: {filePath}{AnsiStyleEnumConstants.Reset}");

        return ChatCommandResult.Continue();
    }
}