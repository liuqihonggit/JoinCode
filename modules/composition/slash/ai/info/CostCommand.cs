
namespace JoinCode.ChatCommands;

/// <summary>
/// /cost 命令 - 显示成本统计
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Cost, Description = "显示使用成本统计", Usage = "/cost [today|session|total]", Category = ChatCommandCategory.Model, ArgumentHint = "[today|session|total]", ExposeToMcp = true, IsAvailableWithoutLogin = true)]
[ChatCommandArg("scope", Type = "string", Description = "成本统计范围", Enum = new[] { "today", "session", "total" })]
public sealed class CostCommand(IModelConfigLoader? modelConfigLoader = null) : ChatCommandBase {
    private readonly IModelConfigLoader? _modelConfigLoader = modelConfigLoader;
    /// <summary>
    /// 执行成本统计命令,根据 scope 参数选择今日/会话/累计范围并输出格式化成本报告
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与成本追踪器</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();
        if (services.CostTracker is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}成本追踪器不可用。{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[1..])}。用法: /cost [today|session|total]{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var scope = args.Length > 0 ? args[0].ToLowerInvariant() : "session";
        // -h/--help 是用户想「看怎么用」，不是写错了范围；两者都报「未知统计范围」会让人以为用法只有记住的一条
        if (scope is "-h" or "--help" or "help") {
            TerminalHelper.WriteLine("用法: /cost [today|session|total]（默认 session）");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        if (scope is not (CostScopeEnumConstants.Today or CostScopeEnumConstants.Session or CostScopeEnumConstants.Total)) {
            TerminalHelper.WriteLine($"未知统计范围: {scope}。用法: /cost [today|session|total]");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        CostStatistics stats;

        stats = scope switch {
            CostScopeEnumConstants.Today => services.CostTracker.GetTodayStatistics(),
            CostScopeEnumConstants.Total => services.CostTracker.GetTotalStatistics(),
            _ => services.CostTracker.GetSessionStatistics(context.SessionId)
        };

        var output = FormatTotalCost(stats);
        TerminalHelper.WriteLine(output);

        return Task.FromResult(ChatCommandResult.Continue());
    }

    internal string FormatTotalCost(CostStatistics stats) {
        var costDisplay = FormatCost(stats.TotalCostUsd);
        if (stats.HasUnknownModelCost) {
            costDisplay += "（部分模型无定价，费用可能不准）";
        }

        // 与 /status 一致：中文标签 + 中文时长单位
        var sb = new StringBuilder();
        sb.Append($"{TerminalColors.Inactive}");
        sb.AppendLine($"总费用:            {costDisplay}");
        sb.AppendLine($"API 总耗时:        {DurationFormatter.Format(stats.ApiDuration, new DurationFormatOptions { UseAbbreviations = false })}");
        sb.AppendLine($"总耗时(墙钟):      {DurationFormatter.Format(stats.WallDuration, new DurationFormatOptions { UseAbbreviations = false })}");
        sb.AppendLine($"代码变更:          新增 {stats.LinesAdded} 行, 删除 {stats.LinesRemoved} 行");

        if (stats.ModelBreakdown.Count > 0) {
            sb.AppendLine(FormatModelUsage(stats.ModelBreakdown));
        } else {
            sb.AppendLine("用量:              输入 0, 输出 0, 缓存读取 0, 缓存写入 0");
        }

        sb.Append(AnsiStyleEnumConstants.Reset);
        return sb.ToString();
    }

    internal static string FormatCost(decimal cost) {
        return cost >= 0.5m ? $"${Math.Round((double)cost, 2):F2}" : $"${cost:F4}";
    }

    internal string FormatModelUsage(List<ModelCostStatistics> modelBreakdown) {
        var usageByShortName = new Dictionary<string, ModelCostStatistics>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in modelBreakdown) {
            var shortName = new ModelNameHelper(_modelConfigLoader).GetCanonicalName(model.Model);
            if (!usageByShortName.TryGetValue(shortName, out var existing)) {
                usageByShortName[shortName] = new ModelCostStatistics {
                    Model = shortName,
                    RequestCount = model.RequestCount,
                    PromptTokens = model.PromptTokens,
                    CompletionTokens = model.CompletionTokens,
                    CacheCreationTokens = model.CacheCreationTokens,
                    CacheReadTokens = model.CacheReadTokens,
                    TotalCost = model.TotalCost
                };
            } else {
                usageByShortName[shortName] = new ModelCostStatistics {
                    Model = shortName,
                    RequestCount = existing.RequestCount + model.RequestCount,
                    PromptTokens = existing.PromptTokens + model.PromptTokens,
                    CompletionTokens = existing.CompletionTokens + model.CompletionTokens,
                    CacheCreationTokens = existing.CacheCreationTokens + model.CacheCreationTokens,
                    CacheReadTokens = existing.CacheReadTokens + model.CacheReadTokens,
                    TotalCost = existing.TotalCost + model.TotalCost
                };
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("按模型用量:");
        foreach (var kvp in usageByShortName) {
            var usage = kvp.Value;
            var usageString =
                $"{usage.PromptTokens:N0} 输入, " +
                $"{usage.CompletionTokens:N0} 输出, " +
                $"{usage.CacheReadTokens:N0} 缓存读取, " +
                $"{usage.CacheCreationTokens:N0} 缓存写入" +
                $" ({FormatCost(usage.TotalCost)})";
            sb.AppendLine($"{kvp.Key,-22} {usageString}");
        }
        return sb.ToString();
    }

}