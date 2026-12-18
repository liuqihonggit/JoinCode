
namespace JoinCode.ChatCommands;

/// <summary>
/// /thinkback 命令 — 回放 AI 的思考过程记录
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Thinkback, Description = "回放 AI 的思考过程", Usage = "/thinkback [count]", Category = ChatCommandCategory.Model, ArgumentHint = "[count]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("count", Type = "number", Description = "回放最近 N 条思考记录（正整数，省略默认 1）", Default = "1")]
public sealed class ThinkbackCommand : ChatCommandBase {
    /// <summary>
    /// 执行回放命令,从思考存储中读取最近 N 条记录并输出到终端
    /// </summary>
    /// <param name="context">命令执行上下文,提供会话 ID、取消令牌与命令服务</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("回放最近 N 条思考记录，N 为正整数，省略默认 1 条");
            return ChatCommandResult.Continue();
        }

        var services = context.GetCommandServices();
        if (services.ThinkingStore is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}思考存储不可用{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var count = 1;
        if (!string.IsNullOrEmpty(rawArgs)) {
            // 拼错/0/负数/多打 token 都不能静默按 1 条回放：用户以为筛选生效，实际答非所问
            if (!int.TryParse(rawArgs, out var parsed) || parsed < 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效参数: {rawArgs}。用法: {Usage}（正整数条数，省略默认 1）{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            count = parsed;
        }

        var entries = await services.ThinkingStore.GetRecentAsync(context.SessionId, count, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine("思考回放:");
        TerminalHelper.NewLine();

        if (entries.Count == 0) {
            TerminalHelper.WriteLine("  当前会话暂无思考过程记录");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("  当 AI 启用扩展思考时将自动记录");
        } else {
            for (var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                var index = entries.Count - i;
                TerminalHelper.WriteLine($"  ── 思考 #{index} ──");
                if (!string.IsNullOrEmpty(entry.ModelId)) {
                    TerminalHelper.WriteLine($"  模型: {entry.ModelId}");
                }
                TerminalHelper.WriteLine($"  时间: {entry.Timestamp:yyyy-MM-dd HH:mm:ss UTC}");
                TerminalHelper.NewLine();

                var lines = entry.Content.Split('\n');
                foreach (var line in lines) {
                    TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Dim}{AnsiStyleEnumConstants.Italic}  {line}{AnsiStyleEnumConstants.Reset}");
                }

                TerminalHelper.NewLine();
            }

            TerminalHelper.WriteLine($"  共 {entries.Count} 条思考记录");
        }

        TerminalHelper.NewLine();
        return ChatCommandResult.Continue();
    }
}