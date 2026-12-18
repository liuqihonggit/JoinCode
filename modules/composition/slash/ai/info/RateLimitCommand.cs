
namespace JoinCode.ChatCommands;

/// <summary>
/// /rate-limit-options 命令 — 配置速率限制选项
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.RateLimitOptions, Description = "配置速率限制选项", Usage = "/rate-limit-options [show]", Category = ChatCommandCategory.Model, ArgumentHint = "[show]", IsHidden = true)]
[ChatCommandArg("action", Type = "string", Description = "操作类型,目前仅支持 show(显示速率限制快照)", Enum = new[] { "show" }, Default = "show")]
public sealed class RateLimitCommand : ChatCommandBase {
    /// <summary>
    /// 执行速率限制命令,显示当前速率限制快照(请求/Token 的限制、剩余与重置时间)
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与速率限制追踪器</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("显示当前速率限制快照（请求/Token 限制、剩余与重置时间）");
            return Task.FromResult(ChatCommandResult.Continue());
        }
        var tracker = context.GetCommandServices().RateLimitTracker;

        if (!string.IsNullOrEmpty(args) && !args.Equals("show", StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"未知操作: {args}");
            TerminalHelper.WriteLine("支持: show");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        TerminalHelper.WriteLine("速率限制:");

        if (tracker is null) {
            TerminalHelper.WriteLine("  速率限制追踪器未初始化");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var snapshot = tracker.GetLatestSnapshot();
        if (snapshot is null) {
            TerminalHelper.WriteLine("  暂无速率限制数据");
            TerminalHelper.WriteLine("  数据将在下次 API 请求后更新");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        TerminalHelper.WriteLine($"  请求限制: {FormatNullable(snapshot.RequestLimit)}");
        TerminalHelper.WriteLine($"  请求剩余: {FormatNullable(snapshot.RequestRemaining)}");
        TerminalHelper.WriteLine($"  请求重置: {FormatDateTime(snapshot.RequestResetsAt)}");
        TerminalHelper.WriteLine($"  Token 限制: {FormatNullable(snapshot.TokenLimit)}");
        TerminalHelper.WriteLine($"  Token 剩余: {FormatNullable(snapshot.TokenRemaining)}");
        TerminalHelper.WriteLine($"  Token 重置: {FormatDateTime(snapshot.TokenResetsAt)}");
        TerminalHelper.WriteLine($"  捕获时间: {snapshot.CapturedAt:HH:mm:ss}");

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static string FormatNullable(int? value) => value?.ToString("N0") ?? "无限制";
    private static string FormatDateTime(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm:ss") ?? "未知";
}