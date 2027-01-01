namespace JoinCode.ChatCommands;

/// <summary>RenderOverview 渲染上下文 — 封装 12 个参数，消除 JCC1006 违规</summary>
internal record class RenderOverviewContext(
    string Version, string Cwd, SessionId SessionId, DateTime StartedAt, TimeSpan Duration,
    string ProviderName, string CurrentModel, bool IsFastMode, string EffortLevel,
    string ApiStatus, string McpStatus, string MessageInfo);

/// <summary>
/// /status 命令 — 显示当前会话状态概览与 Token 用量
/// 渲染包含版本、工作目录、会话信息、Provider、模型、API 密钥、MCP 工具等信息的双标签面板
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Status, Description = "显示版本、模型、账户、API连接和工具状态", Usage = "/status", Category = ChatCommandCategory.Info, ExposeToMcp = true, IsAvailableWithoutLogin = true)]
public sealed class StatusCommand : ChatCommandBase {
    private readonly IClockService _clock = SystemClockService.Instance;
    /// <summary>
    /// 执行 /status 命令，渲染概览与 Token 用量双标签面板
    /// </summary>
    /// <param name="context">命令执行上下文，提供会话、服务与取消令牌</param>
    /// <returns>表示命令执行结果的 <see cref="ChatCommandResult"/>，始终为 Continue</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (RejectUnexpectedArguments(context)) return ChatCommandResult.Continue();
        var services = context.GetCommandServices();
        var version = GetType().Assembly.GetName().Version?.ToString() ?? "unknown";
        var cwd = services.FileSystem.GetCurrentDirectory();
        var now = _clock.GetUtcNow();
        var duration = now - context.SessionStartedAt;
        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        var currentModel = fastModeService?.PrimaryModelId ?? "unknown";
        var isFastMode = fastModeService?.IsFastModeActive ?? false;
        if (isFastMode && fastModeService?.FastModelId is not null) currentModel = fastModeService.FastModelId;
        var provider = FirstNonBlank(
            services.WorkflowConfig?.Provider?.Vendor,
            Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue()),
            VendorKind.OpenAi.ToValue());
        var catalog = ResolveModelCatalog(context);
        var providerName = catalog.GetProviderDisplayName(provider);
        if (string.IsNullOrWhiteSpace(providerName)) providerName = provider;
        var modelCount = catalog.GetModelsForProvider(provider)?.Length;
        var providerDefinition = ResolveProviderDefinition(context, provider);
        var credential = CredentialStatus.Resolve(services.WorkflowConfig?.Provider, providerDefinition);
        var hubIssue = credential.Source == CredentialSource.Hub
            ? await HubCredentialProbe.TryGetIssueAsync(context.CancellationToken).ConfigureAwait(false)
            : null;
        var effortLevel = services.ExecutionSettingsProvider?.EffortLevel.ToValue() ?? "";
        var mcpToolCount = await CountMcpToolsAsync(context).ConfigureAwait(false);
        var messageInfo = await BuildMessageInfoAsync(context).ConfigureAwait(false);
        if (JccFeatureFlags.MemoryIndexCapWarningEnabled && JccFeatureFlags.MemoryIndexCapPanelEnabled) {
            var capWarning = await MemoryIndexCap.DescribeAsync(services.FileSystem, cwd).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(capWarning))
                messageInfo += $"\n  记忆索引:   {TerminalColors.Warning}{capWarning}{AnsiStyleEnumConstants.Reset}";
        }
        messageInfo = AppendMonthlySpend(messageInfo, context, now);
        var tokenInfo = BuildTokenInfo(context);
        var apiStatus = FormatApiStatus(credential, hubIssue);
        var mcpStatus = FormatMcpStatus(mcpToolCount);
        await ShowStatusPanelAsync(context, version, cwd, duration, providerName, currentModel, provider, modelCount, isFastMode, effortLevel, apiStatus, mcpStatus, messageInfo, tokenInfo).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static string AppendMonthlySpend(string messageInfo, ChatCommandContext context, DateTime now) {
        if (!JccFeatureFlags.MonthlySpendEnabled) return messageInfo;
        if (context.GetCommandServices().CostTracker is not { } tracker) return messageInfo;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthlySpent = tracker.GetStatistics(monthStart, now).TotalCostUsd;
        var configuredCeiling = tracker.GetBudgetStatus().MonthlyLimit;
        var ceiling = configuredCeiling > 0 ? configuredCeiling : WorkflowConstants.Budget.DefaultMonthlyLimit;
        var line = MonthlySpendReport.BuildReadoutLine(monthlySpent, ceiling);
        if (!string.IsNullOrEmpty(line)) messageInfo += $"\n  {line}";
        var warning = MonthlySpendReport.BuildWarning(monthlySpent, ceiling);
        if (!string.IsNullOrEmpty(warning))
            messageInfo += $"\n  月度花费告警: {TerminalColors.Warning}{warning}{AnsiStyleEnumConstants.Reset}";
        return messageInfo;
    }

    private static async Task<int> CountMcpToolsAsync(ChatCommandContext context) {
        var registry = context.GetCommandServices().ToolRegistry;
        return registry is null
            ? -1
            : (await registry.GetAllToolsAsync(context.CancellationToken).ConfigureAwait(false)).Count;
    }

    private static async Task<string> BuildMessageInfoAsync(ChatCommandContext context) {
        var chatService = context.GetCommandServices().ChatService;
        try {
            var history = await chatService.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
            var userCount = history.Count(m => string.Equals(m.Role, MessageRoleEnumConstants.User, StringComparison.OrdinalIgnoreCase));
            var assistantCount = history.Count(m => string.Equals(m.Role, MessageRoleEnumConstants.Assistant, StringComparison.OrdinalIgnoreCase));
            var lastRole = history.Count > 0
                ? history[^1].Role.ToLowerInvariant() switch {
                    MessageRoleEnumConstants.User => "用户",
                    MessageRoleEnumConstants.Assistant => "AI",
                    MessageRoleEnumConstants.Tool => "工具",
                    MessageRoleEnumConstants.System => "系统",
                    _ => history[^1].Role
                }
                : "";
            var lastMsg = history.Count > 0 ? $"{history[^1].Timestamp:HH:mm:ss} ({lastRole})" : "无";
            return $"  总消息数:   {history.Count}\n  用户输入:   {userCount}\n  AI回复:     {assistantCount}\n  最后活动:   {lastMsg}";
        } catch {
            return $"  {TerminalColors.Muted}无法获取对话历史{AnsiStyleEnumConstants.Reset}";
        }
    }

    private static string BuildTokenInfo(ChatCommandContext context) {
        var services = context.GetCommandServices();
        var sessionCost = services.CostTracker is not null && !context.SessionId.IsEmpty
            ? services.CostTracker.GetSessionStatistics(context.SessionId)
            : null;
        string tokenInfo;
        if (sessionCost is { TotalTokens: > 0 }) {
            tokenInfo = $"  输入: {sessionCost.PromptTokens:N0}\n  输出: {sessionCost.CompletionTokens:N0}\n  总计: {sessionCost.TotalTokens:N0}\n  会话费用: ${sessionCost.TotalCostUsd:F4} USD";
            if (sessionCost.CacheCreationTokens > 0 || sessionCost.CacheReadTokens > 0) {
                tokenInfo += $"\n  缓存创建: {sessionCost.CacheCreationTokens:N0}\n  缓存读取: {sessionCost.CacheReadTokens:N0}";
            }
        } else if (services.UsageTracker is not null) {
            var stats = services.UsageTracker.GetSessionStatistics(context.SessionId);
            tokenInfo = stats.TotalInputTokens > 0 || stats.TotalOutputTokens > 0
                ? $"  输入: {stats.TotalInputTokens:N0}\n  输出: {stats.TotalOutputTokens:N0}\n  总计: {stats.TotalInputTokens + stats.TotalOutputTokens:N0}"
                : $"  {TerminalColors.Muted}暂无 Token 用量数据{AnsiStyleEnumConstants.Reset}";
        } else {
            tokenInfo = $"  {TerminalColors.Muted}用量追踪器不可用{AnsiStyleEnumConstants.Reset}";
        }
        if (services.CostTracker is not null && sessionCost is not { TotalTokens: > 0 }) {
            var costStats = services.CostTracker.GetTotalStatistics();
            if (costStats.TotalCostUsd > 0) tokenInfo += $"\n  累计费用: ${costStats.TotalCostUsd:F4} USD";
        }
        return tokenInfo;
    }

    private static string FormatApiStatus(CredentialStatus credential, string? hubIssue) =>
        hubIssue is not null
            ? $"{TerminalColors.Warning}{ShortenHubIssue(hubIssue)}{AnsiStyleEnumConstants.Reset}"
            : credential.IsWarning
                ? $"{TerminalColors.Warning}{credential.Display}{AnsiStyleEnumConstants.Reset}"
                : $"{TerminalColors.Success}{credential.Display}{AnsiStyleEnumConstants.Reset}";

    private static string FormatMcpStatus(int mcpToolCount) => mcpToolCount switch {
        < 0 => $"{TerminalColors.Muted}未注册{AnsiStyleEnumConstants.Reset}",
        0 => $"{TerminalColors.Muted}0 个{AnsiStyleEnumConstants.Reset}",
        _ => $"{TerminalColors.Muted}{mcpToolCount} 个（内置 + MCP）{AnsiStyleEnumConstants.Reset}"
    };

    private async Task ShowStatusPanelAsync(ChatCommandContext context, string version, string cwd, TimeSpan duration, string providerName, string currentModel, string provider, int? modelCount, bool isFastMode, string effortLevel, string apiStatus, string mcpStatus, string messageInfo, string tokenInfo) {
        var panel = new TabPanel(
            ["概览", "Token 用量"],
            tabIndex => tabIndex switch {
                0 => RenderOverview(new RenderOverviewContext(version, cwd, context.SessionId, context.SessionStartedAt, duration, OrDash(providerName), DescribeModel(currentModel, provider, modelCount), isFastMode, effortLevel, apiStatus, mcpStatus, messageInfo)),
                1 => RenderTokenUsage(tokenInfo),
                _ => string.Empty
            });
        await panel.ShowAsync(context.CancellationToken).ConfigureAwait(false);
    }

    private static string OrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    /// <summary>Hub 凭据告警压缩成一行 — 面板字段宽度固定，长句会被终端折成两三行把对齐冲掉；处理步骤有 /doctor 承接。</summary>
    /// <param name="issue">Hub 返回的告警原文（形如「结论 —— 处理步骤」）。</param>
    /// <returns>结论一句 + 指向 /doctor 的下一步。</returns>
    private static string ShortenHubIssue(string issue) {
        var separator = issue.IndexOf('—');
        return separator > 0 ? $"{issue[..separator].TrimEnd()} → 处理步骤见 /doctor" : issue;
    }

    /// <summary>未选模型时给出下一步 — 只印一个「-」用户不知道是自己没配还是坏了；空目录时不再指向选不到的模型。</summary>
    private static string DescribeModel(string? model, string provider, int? modelCount) =>
        string.IsNullOrWhiteSpace(model) || model is "-" or "unknown"
            ? $"未设置（{ModelAvailabilityHint.UnsetModelSuffix(provider, modelCount, includeStatusHint: false)}）"
            : model;

    /// <summary>按顺序取第一个非空白值 — 空串配置项不能挡住环境变量与默认值。</summary>
    private static string FirstNonBlank(params string?[] values) {
        foreach (var value in values) {
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }

        return string.Empty;
    }

    private static string RenderOverview(RenderOverviewContext ctx) {
        var sb = new StringBuilder();
        sb.AppendLine($"  版本:       {ctx.Version}");
        sb.AppendLine($"  工作目录:   {ctx.Cwd}");
        sb.AppendLine($"  会话ID:     {(ctx.SessionId.IsEmpty ? "-" : ctx.SessionId.ToString())}");
        sb.AppendLine($"  开始时间:   {ctx.StartedAt:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"  持续时间:   {DurationFormatter.Format(ctx.Duration, new DurationFormatOptions { UseAbbreviations = false })}");
        sb.AppendLine($"  供应商:     {ctx.ProviderName}");
        sb.AppendLine($"  当前模型:   {ctx.CurrentModel}");
        sb.AppendLine($"  快速模式:   {(ctx.IsFastMode ? "开启" : "关闭")}");

        if (!string.IsNullOrEmpty(ctx.EffortLevel)) {
            sb.AppendLine($"  推理力度:   {ctx.EffortLevel}");
        }

        sb.AppendLine($"  API密钥:    {ctx.ApiStatus}");
        // 「MCP工具: 401 个」在没有 MCP 服务的新用户眼里既像报错又像 401 错误码：它统计的是注册表里的全部工具（内置 + MCP）
        sb.AppendLine($"  可用工具:   {ctx.McpStatus}");
        sb.AppendLine();
        sb.AppendLine(ctx.MessageInfo);
        return sb.ToString();
    }

    private static string RenderTokenUsage(string tokenInfo) {
        // 标签页名（Token 用量）由 TabPanel 统一渲染，内容不再重复标题
        return tokenInfo;
    }

    private static IProviderDefinition? ResolveProviderDefinition(ChatCommandContext context, string provider) {
        var registry = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        return registry?.TryGet(provider);
    }

    private static IModelCatalog ResolveModelCatalog(ChatCommandContext context) {
        return ChatCommandBase.GetService<IModelCatalog>(context, typeof(IModelCatalog))
            ?? throw new InvalidOperationException("[APP006] 模型目录服务未初始化");
    }

}
