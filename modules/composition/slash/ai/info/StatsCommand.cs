namespace JoinCode.ChatCommands;

/// <summary>
/// /stats 命令 — 对齐 TS stats.tsx OverviewTab
/// TS 是全屏交互式 TUI（React），C# 是终端文本输出
/// 对齐内容：活动热力图、Streaks、PeakActivity、FunFactoid、FavoriteModel、日期范围
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Stats, Description = "查看会话统计", Usage = "/stats [--today|--total|--7d|--30d|--all|--session]", Category = ChatCommandCategory.Info, Aliases = ["stat"], ExposeToMcp = true, IsAvailableWithoutLogin = true)]
[ChatCommandArg("scope", Type = "string", Description = "统计范围: today=今日, total=累计, session=当前会话, 7d=近7天, 30d=近30天, all=全部", Enum = new[] { "today", "total", "7d", "30d", "all", "session" }, Default = "today")]
public sealed class StatsCommand : ChatCommandBase {
    private readonly IClockService _clock = SystemClockService.Instance;
    /// <summary>
    /// 执行统计命令,根据 scope 参数选择今日/累计/会话/7天/30天/全部统计模式并渲染输出
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、会话 ID 与命令服务</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length == 1 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("范围: today=今日, total=累计, session=当前会话, 7d=近7天, 30d=近30天, all=全部");
            return ChatCommandResult.Continue();
        }
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: {Usage}（一次只能指定一个范围）{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var rawScope = args.Length > 0 ? args[0] : "today";
        var scope = rawScope.ToLowerInvariant().TrimStart('-');

        // 未知范围不能静默回退 today：/stats --bogus 会看起来统计成功，实际答非所问
        if (scope is not ("today" or "total" or "session" or "7d" or "30d" or "all")) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知统计范围: {rawScope}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 跨会话统计模式 — 对齐 TS Stats.tsx aggregateJoinCodeStatsForRange
        if (scope is "7d" or "30d" or "all") {
            await ShowCrossSessionStatsAsync(context, scope).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        // 记账真相在 CostTracker（含会话标识落库）；UsageTracker 无生产者，仅兜底
        var resolved = ResolveScopeStats(context, scope);
        if (resolved is null) {
            var fallbackData = new StatsData {
                TotalSessions = 1,
                ActiveDays = 1,
            };
            TerminalHelper.WriteLine(new StatsRenderer().Render(fallbackData));
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  (使用量追踪服务不可用，显示默认数据){AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var (data, cacheCreation, cacheRead) = resolved.Value;
        TerminalHelper.WriteLine(new StatsRenderer().Render(data));

        if (cacheCreation > 0 || cacheRead > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  缓存创建: {cacheCreation:N0}, 缓存读取: {cacheRead:N0}{AnsiStyleEnumConstants.Reset}");
        }

        return ChatCommandResult.Continue();
    }

    private (StatsData Data, long CacheCreation, long CacheRead)? ResolveScopeStats(ChatCommandContext context, string scope) {
        var costTracker = context.GetCommandServices().CostTracker;
        if (costTracker is not null) {
            var costStats = scope switch {
                "total" => costTracker.GetTotalStatistics(),
                "session" => string.IsNullOrEmpty(context.SessionId)
                    ? new CostStatistics()
                    : costTracker.GetSessionStatistics(context.SessionId),
                _ => costTracker.GetTodayStatistics()
            };
            return (MapToStatsData(costStats, context), costStats.CacheCreationTokens, costStats.CacheReadTokens);
        }

        var usageTracker = context.GetCommandServices().UsageTracker;
        if (usageTracker is null) {
            return null;
        }

        var stats = scope switch {
            "total" => usageTracker.GetTotalStatistics(),
            "session" => usageTracker.GetSessionStatistics(context.SessionId),
            _ => usageTracker.GetTodayStatistics()
        };
        return (MapToStatsData(stats, context), stats.TotalCacheCreationTokens, stats.TotalCacheReadTokens);
    }

    /// <summary>
    /// 跨会话统计 — 对齐 TS Stats.tsx OverviewTab
    /// 包含：活动热力图、Streaks、PeakActivity、FunFactoid、FavoriteModel
    /// </summary>
    private async Task ShowCrossSessionStatsAsync(ChatCommandContext context, string scope) {
        var scanner = ChatCommandBase.GetService<IInsightSessionScanner>(context);
        if (scanner is null) {
            TerminalHelper.WriteLine("会话扫描服务不可用，无法获取跨会话统计。");
            TerminalHelper.WriteLine("使用 /stats --today 查看今日统计。");
            return;
        }

        TerminalHelper.WriteLine("正在扫描会话文件...");
        TerminalHelper.NewLine();

        try {
            var sessions = await scanner.ScanAllSessionsAsync(context.CancellationToken).ConfigureAwait(false);

            if (sessions.Count == 0) {
                TerminalHelper.WriteLine("未找到会话记录。开始使用以解锁统计数据！");
                return;
            }

            // 按日期范围过滤 — 对齐 TS StatsDateRange
            var filtered = FilterByDateRange(sessions, scope);
            var aggregated = InsightDataAggregator.Aggregate(filtered);

            // 渲染输出 — 对齐 TS OverviewTab
            await RenderOverviewAsync(aggregated, scope).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("扫描已取消。");
        } catch (Exception ex) {
            TerminalHelper.WriteLine($"扫描会话失败: {ChatCommandBase.FormatUserError(ex)}");
            TerminalHelper.WriteLine("使用 /stats --today 查看今日统计。");
        }
    }

    /// <summary>
    /// 按日期范围过滤会话 — 对齐 TS StatsDateRange: 7d/30d/all
    /// </summary>
    private IReadOnlyList<InsightSessionMeta> FilterByDateRange(IReadOnlyList<InsightSessionMeta> sessions, string scope) {
        if (scope == "all") return sessions;

        var cutoff = scope switch {
            "7d" => _clock.GetUtcNow().AddDays(-7),
            "30d" => _clock.GetUtcNow().AddDays(-30),
            _ => DateTime.MinValue
        };

        if (cutoff == DateTime.MinValue) return sessions;

        var result = new List<InsightSessionMeta>();
        foreach (var s in sessions) {
            if (s.StartTime != default && s.StartTime >= cutoff) {
                result.Add(s);
            }
        }

        return result;
    }

    /// <summary>
    /// 渲染 Overview — 对齐 TS Stats.tsx OverviewTab 布局
    /// </summary>
    private async Task RenderOverviewAsync(AggregatedInsightData data, string scope) {
        var rangeLabel = scope switch {
            "7d" => "最近 7 天",
            "30d" => "最近 30 天",
            "all" => "全部时间",
            _ => scope
        };

        var overviewContent = BuildOverviewContent(data, rangeLabel, scope);
        var tokenContent = BuildTokenContent(data);
        var toolsContent = BuildToolsContent(data);

        var panel = new TabPanel(
            ["概览", "Token用量", "工具使用"],
            tabIndex => tabIndex switch {
                0 => overviewContent,
                1 => tokenContent,
                2 => toolsContent,
                _ => string.Empty
            });

        await panel.ShowAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static void AppendMutedValueLine(StringBuilder sb, string label, string value) {
        sb.Append(TerminalColors.Muted).Append(label).Append(AnsiStyleEnumConstants.Reset).AppendLine(value);
    }

    private static void AppendBoldValueLine(StringBuilder sb, string label, string value, string suffix) {
        sb.Append(TerminalColors.Muted).Append(label).Append(AnsiStyleEnumConstants.Reset)
            .Append(AnsiStyleEnumConstants.Bold).Append(value).Append(AnsiStyleEnumConstants.Reset).AppendLine(suffix);
    }

    private static string BuildOverviewContent(AggregatedInsightData data, string rangeLabel, string scope) {
        var overviewContent = new StringBuilder();
        overviewContent.AppendLine($"{AnsiStyleEnumConstants.Bold}统计 — {rangeLabel}{AnsiStyleEnumConstants.Reset}");
        overviewContent.AppendLine();

        if (data.DailyActivities.Count > 0) {
            var heatmap = TerminalCharts.ActivityHeatmap(data.DailyActivities, title: "活跃热力图");
            overviewContent.AppendLine(heatmap);
            overviewContent.AppendLine();
        }
        if (!string.IsNullOrEmpty(data.FavoriteModel)) {
            AppendMutedValueLine(overviewContent, "  常用模型: ", data.FavoriteModel);
        }
        AppendMutedValueLine(overviewContent, "  会话数: ", NumberFormatter.FormatCompact(data.TotalSessions));
        if (data.TotalDurationHours > 0) {
            AppendMutedValueLine(overviewContent, "  总时长: ", $"{data.TotalDurationHours:F1} 小时");
        }

        var rangeDays = scope switch {
            "7d" => 7,
            "30d" => 30,
            _ => data.DaysActive
        };
        overviewContent.Append(TerminalColors.Muted).Append("  活跃天数: ").Append(AnsiStyleEnumConstants.Reset)
            .Append(data.DaysActive.ToString())
            .AppendLine($"{TerminalColors.Muted}/{rangeDays}{AnsiStyleEnumConstants.Reset}");
        AppendBoldValueLine(overviewContent, "  最长连续: ", data.LongestStreak.ToString(), " 天");
        if (data.PeakActivityDay.HasValue) {
            AppendMutedValueLine(overviewContent, "  最活跃日: ", data.PeakActivityDay.Value.ToString("MMM dd"));
        }
        AppendBoldValueLine(overviewContent, "  当前连续: ", data.CurrentStreak.ToString(), " 天");
        if (data.PeakActivityHour > 0) {
            AppendMutedValueLine(overviewContent, "  高峰时段: ", $"{data.PeakActivityHour}:00");
        }

        var factoid = TerminalCharts.FunFactoid(data.TotalInputTokens + data.TotalOutputTokens, data.DaysActive, data.TotalDurationHours);
        if (!string.IsNullOrEmpty(factoid)) {
            overviewContent.AppendLine();
            overviewContent.AppendLine($"{TerminalColors.Accent}  {factoid}{AnsiStyleEnumConstants.Reset}");
        }
        return overviewContent.ToString();
    }

    private static string BuildTokenContent(AggregatedInsightData data) {
        var tokenContent = new StringBuilder();
        var totalTokens = data.TotalInputTokens + data.TotalOutputTokens;
        AppendMutedValueLine(tokenContent, "  总计: ", NumberFormatter.FormatCompact(totalTokens));
        AppendMutedValueLine(tokenContent, "  输入: ", NumberFormatter.FormatCompact(data.TotalInputTokens));
        AppendMutedValueLine(tokenContent, "  输出: ", NumberFormatter.FormatCompact(data.TotalOutputTokens));
        if (data.TotalCostUsd > 0) {
            AppendMutedValueLine(tokenContent, "  估算费用: ", $"${data.TotalCostUsd:F4}");
        }

        if (data.GitCommits > 0 || data.GitPushes > 0) {
            tokenContent.AppendLine();
            tokenContent.AppendLine($"{AnsiStyleEnumConstants.Bold}Git{AnsiStyleEnumConstants.Reset}");
            AppendMutedValueLine(tokenContent, "  提交: ", data.GitCommits.ToString());
            AppendMutedValueLine(tokenContent, "  推送: ", data.GitPushes.ToString());
        }

        if (data.TotalLinesAdded > 0 || data.TotalLinesRemoved > 0) {
            tokenContent.AppendLine();
            tokenContent.AppendLine($"{AnsiStyleEnumConstants.Bold}代码变更{AnsiStyleEnumConstants.Reset}");
            AppendMutedValueLine(tokenContent, "  新增行: ", NumberFormatter.FormatCompact(data.TotalLinesAdded));
            AppendMutedValueLine(tokenContent, "  删除行: ", NumberFormatter.FormatCompact(data.TotalLinesRemoved));
            AppendMutedValueLine(tokenContent, "  修改文件: ", data.TotalFilesModified.ToString());
        }
        return tokenContent.ToString();
    }

    private static string BuildToolsContent(AggregatedInsightData data) {
        var toolsContent = new StringBuilder();
        var topTools = data.ToolCounts
            .OrderByDescending(kvp => kvp.Value)
            .Take(16)
            .ToList();

        if (topTools.Count > 0) {
            toolsContent.AppendLine($"{AnsiStyleEnumConstants.Bold}工具 Top{AnsiStyleEnumConstants.Reset}");
            toolsContent.AppendLine();
            var maxToolCount = topTools.Max(kvp => kvp.Value);
            foreach (var (tool, count) in topTools) {
                var barLength = maxToolCount > 0 ? (int)Math.Ceiling((double)count / maxToolCount * 16) : 0;
                var bar = new string('█', barLength);
                toolsContent.Append(TerminalColors.Primary);
                toolsContent.Append($"  {tool,-16} {bar} ");
                toolsContent.Append(AnsiStyleEnumConstants.Reset);
                toolsContent.AppendLine(count.ToString());
            }
        } else {
            toolsContent.AppendLine("  暂无工具使用数据");
        }

        toolsContent.AppendLine();
        toolsContent.Append($"  {TerminalColors.Muted}使用 /insights deep 获取AI生成的深度洞察{AnsiStyleEnumConstants.Reset}");
        return toolsContent.ToString();
    }

    private StatsData MapToStatsData(CostStatistics stats, ChatCommandContext context) {
        var data = new StatsData {
            TotalSessions = stats.RequestCount > 0 ? 1 : 0,
            TotalInputTokens = stats.PromptTokens,
            TotalOutputTokens = stats.CompletionTokens,
            TotalCostUsd = stats.TotalCostUsd,
            ActiveDays = stats.RequestCount > 0 ? 1 : 0,
            LongestSessionMinutes = (int)(_clock.GetUtcNow() - context.SessionStartedAt).TotalMinutes
        };

        foreach (var m in stats.ModelBreakdown) {
            data.ModelBreakdown.Add(new ModelStats(m.Model, m.PromptTokens, m.CompletionTokens, m.TotalCost));
        }

        return data;
    }

    private StatsData MapToStatsData(TokenUsageStatistics stats, ChatCommandContext context) {
        var data = new StatsData {
            TotalSessions = stats.TotalRequests > 0 ? 1 : 0,
            TotalInputTokens = (int)Math.Min(stats.TotalInputTokens, int.MaxValue),
            TotalOutputTokens = (int)Math.Min(stats.TotalOutputTokens, int.MaxValue),
            TotalCostUsd = stats.TotalCostUsd,
            ActiveDays = stats.TotalRequests > 0 ? 1 : 0,
            LongestSessionMinutes = (int)(_clock.GetUtcNow() - context.SessionStartedAt).TotalMinutes
        };

        var modelStats = stats.ModelStatistics;
        if (modelStats is not null) {
            foreach (var kvp in modelStats) {
                var ms = kvp.Value;
                if (ms is null) continue;
                data.ModelBreakdown.Add(new ModelStats(
                    ms.Model,
                    (int)Math.Min(ms.InputTokens, int.MaxValue),
                    (int)Math.Min(ms.OutputTokens, int.MaxValue),
                    ms.EstimatedCostUsd
                ));
            }
        }

        return data;
    }
}
