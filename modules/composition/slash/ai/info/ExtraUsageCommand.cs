
namespace JoinCode.ChatCommands;

/// <summary>
/// /extra-usage 命令 — 查看额外用量信息(隐藏命令)
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.ExtraUsage, Description = "查看额外用量信息", Usage = "/extra-usage", Category = ChatCommandCategory.Model, IsHidden = true)]
public sealed class ExtraUsageCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /extra-usage 命令 — 输出今日和累计的请求数、Token 用量与估算成本
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示命令执行完成的任务,结果为继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (RejectUnexpectedArguments(context)) return Task.FromResult(ChatCommandResult.Continue());
        var services = context.GetCommandServices();
        var costTracker = services.CostTracker;
        var usageTracker = services.UsageTracker;

        TerminalHelper.WriteLine("额外用量:");
        TerminalHelper.NewLine();

        // 记账真相在 CostTracker（含会话标识落库）；UsageTracker 无生产者，仅兜底
        if (costTracker is not null) {
            try {
                var todayStats = costTracker.GetTodayStatistics();
                var totalStats = costTracker.GetTotalStatistics();
                PrintStats(todayStats.RequestCount, todayStats.PromptTokens, todayStats.CompletionTokens, todayStats.TotalCostUsd,
                    totalStats.RequestCount, totalStats.PromptTokens, totalStats.CompletionTokens, totalStats.TotalCostUsd);
            } catch (Exception ex) {
                ChatCommandBase.HandleError("获取用量数据", ex);
            }
        } else if (usageTracker is not null) {
            try {
                var todayStats = usageTracker.GetTodayStatistics();
                var totalStats = usageTracker.GetTotalStatistics();
                PrintStats(todayStats.TotalRequests, todayStats.TotalInputTokens, todayStats.TotalOutputTokens, todayStats.TotalCostUsd,
                    totalStats.TotalRequests, totalStats.TotalInputTokens, totalStats.TotalOutputTokens, totalStats.TotalCostUsd);
            } catch (Exception ex) {
                ChatCommandBase.HandleError("获取用量数据", ex);
            }
        } else {
            TerminalHelper.WriteLine("  用量追踪器未初始化");
        }

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void PrintStats(
        int todayRequests, long todayInput, long todayOutput, decimal todayCost,
        int totalRequests, long totalInput, long totalOutput, decimal totalCost) {
        TerminalHelper.WriteLine("  今日统计:");
        TerminalHelper.WriteLine($"    请求数: {todayRequests}");
        TerminalHelper.WriteLine($"    输入 Token: {todayInput:N0}");
        TerminalHelper.WriteLine($"    输出 Token: {todayOutput:N0}");
        TerminalHelper.WriteLine($"    估算成本: ${todayCost:F4}");

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("  累计统计:");
        TerminalHelper.WriteLine($"    总请求数: {totalRequests}");
        TerminalHelper.WriteLine($"    总输入 Token: {totalInput:N0}");
        TerminalHelper.WriteLine($"    总输出 Token: {totalOutput:N0}");
        TerminalHelper.WriteLine($"    总估算成本: ${totalCost:F4}");
    }
}