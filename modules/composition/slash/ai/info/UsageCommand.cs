namespace JoinCode.ChatCommands;

/// <summary>
/// /usage 命令 — 对齐 TS Usage.tsx
/// TS 是 Settings 组件的 Usage 标签页，C# 是终端文本输出
/// 对齐内容：Current session/Current week 限制条+重置时间+Sonnet-only占位+ExtraUsage占位
/// 架构差异：TS 从 Anthropic API 获取 utilization，C# 从本地 RateLimitTracker 获取
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Usage, Description = "查看速率限制用量", Usage = "/usage", Category = ChatCommandCategory.Info, Aliases = ["rate-limit"])]
public sealed class UsageCommand : ChatCommandBase {
    private readonly IClockService _clock = SystemClockService.Instance;
    /// <summary>
    /// 执行 /usage 命令 — 通过 TabPanel 展示 Rate Limits(速率限制用量)和 Token Usage(今日 Token 用量)两个标签页
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示命令执行完成的任务,结果为继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();
        // 预收集 Rate Limits 数据
        var rateLimitsContent = BuildRateLimitsContent(services.RateLimitTracker, _clock);

        // 预收集 Token Usage 数据
        var tokenUsageContent = BuildTokenUsageContent(services.CostTracker, services.UsageTracker);

        var panel = new TabPanel(
            ["Rate Limits", "Token Usage"],
            tabIndex => tabIndex switch {
                0 => rateLimitsContent,
                1 => tokenUsageContent,
                _ => string.Empty
            });

        return panel.ShowAsync(context.CancellationToken)
            .ContinueWith(_ => ChatCommandResult.Continue(), TaskContinuationOptions.ExecuteSynchronously);
    }

    /// <summary>
    /// 构建 Rate Limits 标签页内容 — 对齐 TS Usage.tsx 中的速率限制展示
    /// </summary>
    private static string BuildRateLimitsContent(IRateLimitTracker? tracker, IClockService clock) {
        var unavailable = $"  {TerminalColors.Muted}速率限制数据暂不可用{AnsiStyleEnumConstants.Reset}\n  {TerminalColors.Muted}数据将在首次 API 请求后自动填充{AnsiStyleEnumConstants.Reset}";
        if (tracker is null)
            return unavailable;

        var snapshot = tracker.GetLatestSnapshot();
        if (snapshot is null)
            return unavailable;

        var sb = new StringBuilder();

        if (snapshot.RequestLimit.HasValue && snapshot.RequestRemaining.HasValue && snapshot.RequestLimit.Value > 0) {
            var usedRequests = snapshot.RequestLimit.Value - snapshot.RequestRemaining.Value;
            var percentage = Math.Round((double)usedRequests / snapshot.RequestLimit.Value * 100, 1);
            var resetsAt = snapshot.RequestResetsAt ?? clock.GetUtcNow().AddHours(5);
            RenderLimitBar(sb, "Current session", percentage, resetsAt, clock);
        }

        if (snapshot.TokenLimit.HasValue && snapshot.TokenRemaining.HasValue && snapshot.TokenLimit.Value > 0) {
            var usedTokens = snapshot.TokenLimit.Value - snapshot.TokenRemaining.Value;
            var percentage = Math.Round((double)usedTokens / snapshot.TokenLimit.Value * 100, 1);
            var resetsAt = snapshot.TokenResetsAt ?? clock.GetUtcNow().AddDays(7);
            RenderLimitBar(sb, "Current week (all models)", percentage, resetsAt, clock);
        }

        return sb.ToString();
    }

    /// <summary>
    /// 构建 Token Usage 标签页内容 — 记账真相在 CostTracker（UsageTracker 无生产者，仅兜底）
    /// </summary>
    private static string BuildTokenUsageContent(Core.CostTracking.CostTracker? costTracker, IUsageTracker? tracker) {
        if (costTracker is not null) {
            var today = costTracker.GetTodayStatistics();
            if (today.TotalTokens <= 0)
                return $"  {TerminalColors.Muted}暂无今日 Token 用量数据{AnsiStyleEnumConstants.Reset}";
            return RenderTokenUsage(today.PromptTokens, today.CompletionTokens, today.RequestCount,
                today.CacheReadTokens, today.CacheCreationTokens, today.TotalCostUsd);
        }

        if (tracker is null)
            return $"  {TerminalColors.Muted}用量追踪器不可用{AnsiStyleEnumConstants.Reset}";

        var stats = tracker.GetTodayStatistics();
        if (stats.TotalTokens <= 0)
            return $"  {TerminalColors.Muted}暂无今日 Token 用量数据{AnsiStyleEnumConstants.Reset}";

        return RenderTokenUsage(
            (long)stats.TotalInputTokens, (long)stats.TotalOutputTokens, stats.TotalRequests,
            (long)stats.TotalCacheReadTokens, (long)stats.TotalCacheCreationTokens, stats.TotalCostUsd);
    }

    private static string RenderTokenUsage(
        long inputTokens, long outputTokens, int requests,
        long cacheRead, long cacheCreation, decimal costUsd) {
        var total = inputTokens + outputTokens;
        var sb = new StringBuilder();
        sb.AppendLine($"{AnsiStyleEnumConstants.Bold}Token Usage (Today){AnsiStyleEnumConstants.Reset}");
        sb.AppendLine();

        RenderTokenBar(sb, "Input", inputTokens, total);
        RenderTokenBar(sb, "Output", outputTokens, total);

        sb.Append(TerminalColors.Muted);
        sb.Append($"  Total: {total:N0} tokens");
        sb.Append($" · Requests: {requests}");
        sb.AppendLine(AnsiStyleEnumConstants.Reset);

        if (cacheRead > 0)
            sb.AppendLine($"{TerminalColors.Muted}  Cache read: {cacheRead:N0} tokens{AnsiStyleEnumConstants.Reset}");

        if (cacheCreation > 0)
            sb.AppendLine($"{TerminalColors.Muted}  Cache creation: {cacheCreation:N0} tokens{AnsiStyleEnumConstants.Reset}");

        if (costUsd > 0)
            sb.AppendLine($"{TerminalColors.Muted}  Cost: ${costUsd:F4} USD{AnsiStyleEnumConstants.Reset}");

        return sb.ToString();
    }

    /// <summary>
    /// 渲染限制进度条 — 对齐 TS Usage.tsx LimitBar
    /// </summary>
    private static void RenderLimitBar(StringBuilder sb, string title, double percentage, DateTime resetsAt, IClockService clock) {
        var color = GetLimitColor(percentage);
        var bar = new UsageBar(percentage / 100.0, 30, color, TerminalColors.Muted);

        sb.Append(AnsiStyleEnumConstants.Bold);
        sb.Append($"  {title}");
        sb.Append(AnsiStyleEnumConstants.Reset);
        sb.AppendLine();

        sb.Append("  ");
        sb.Append(bar.Render());

        sb.Append(' ');
        sb.Append(color);
        sb.Append($"{(int)percentage}% used");
        sb.Append(AnsiStyleEnumConstants.Reset);

        // 重置时间 — 对齐 TS "Resets in X"
        var remaining = resetsAt - clock.GetUtcNow();
        if (remaining > TimeSpan.Zero) {
            sb.Append(TerminalColors.Muted);
            sb.Append($" · resets in {FormatRemaining(remaining)}");
            sb.Append(AnsiStyleEnumConstants.Reset);
        }

        sb.AppendLine();
        sb.AppendLine();
    }

    /// <summary>
    /// 渲染 Token 用量条 — 对齐 TS Usage.tsx 中的 token 统计
    /// </summary>
    private static void RenderTokenBar(StringBuilder sb, string label, long count, long total) {
        if (total <= 0) return;

        var percentage = (double)count / total * 100;
        var color = label == "Input" ? TerminalColors.Primary : TerminalColors.Success;
        var bar = new UsageBar(percentage / 100.0, 30, color, TerminalColors.Muted);

        sb.Append(TerminalColors.Muted);
        sb.Append($"  {label,-8}");
        sb.Append(AnsiStyleEnumConstants.Reset);

        sb.Append(bar.Render());

        sb.Append(' ');
        sb.Append(color);
        sb.Append($"{count,10:N0}");
        sb.Append(AnsiStyleEnumConstants.Reset);
        sb.Append(TerminalColors.Muted);
        sb.Append($" ({percentage,5:F1}%)");
        sb.AppendLine(AnsiStyleEnumConstants.Reset);
    }

    private static string GetLimitColor(double percentage) {
        if (percentage >= 90) return TerminalColors.Error;
        if (percentage >= 70) return TerminalColors.Warning;
        return TerminalColors.Success;
    }

    private static string FormatRemaining(TimeSpan remaining) {
        if (remaining.TotalDays >= 1)
            return $"{(int)remaining.TotalDays}d {(int)remaining.Hours}h";
        if (remaining.TotalHours >= 1)
            return $"{(int)remaining.TotalHours}h {remaining.Minutes}m";
        return $"{remaining.Minutes}m";
    }
}