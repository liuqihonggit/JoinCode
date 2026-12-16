
namespace JoinCode.ChatCommands;

/// <summary>
/// /context 命令 — 显示当前会话上下文统计信息
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Context, Description = "显示当前会话上下文统计", Usage = "/context", Category = ChatCommandCategory.Info, IsAvailableWithoutLogin = true)]
public sealed class ContextCommand : ChatCommandBase {
    private readonly IClockService _clock = SystemClockService.Instance;
    /// <summary>
    /// 执行 /context 命令，统计并可视化当前会话的上下文占用情况
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (RejectUnexpectedArguments(context)) return ChatCommandResult.Continue();

        var history = await context.GetCommandServices().ChatService.GetMessageListAsync(context.CancellationToken).ConfigureAwait(false);
        var sessionDuration = _clock.GetUtcNow() - context.SessionStartedAt;

        // 面板自己带标题与缩进；命令入口再打一个空行会在真机上变成首行空行。

        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        var currentModel = fastModeService?.PrimaryModelId ?? "unknown";
        var isFastMode = fastModeService?.IsFastModeActive ?? false;
        if (isFastMode && fastModeService?.FastModelId is not null) {
            currentModel = fastModeService.FastModelId;
        }

        // 供应商解析与 /status、/model 同口径：空串 vendor 不能挡住环境变量/默认值（否则窗口查询与提示都按空供应商走）
        var provider = ModelAvailabilityHint.ResolveProvider(context.GetCommandServices().WorkflowConfig?.Provider?.Vendor);
        // catalog 缺失（精简启动形态）降级 128k 窗口（对齐"未知模型回退"同一语义 —
        // TASK065 补测代理登记 bug：原 [APP001] 未捕获异常传播 REPL，与 EffortCommand 降级先例不一致）
        var catalog = ChatCommandBase.GetService<IModelCatalog>(context, typeof(IModelCatalog));

        // 模型名是面板的第一行信息：「-」「unknown」既不说原因也不说下一步，用户只能猜是不是坏了；
        // 空目录时不能再叫用户「用 /model <model-id> 选择」（选不到任何模型）
        var modelCount = catalog?.GetModelsForProvider(provider)?.Length;
        var modelLabel = fastModeService is null
            ? "未知（当前形态未加载模型服务）"
            : string.IsNullOrWhiteSpace(currentModel) || currentModel is "-" or "unknown"
                ? $"未设置（{ModelAvailabilityHint.UnsetModelSuffix(provider, modelCount)}；窗口按默认 128k 估算）"
                : currentModel;

        var maxTokens = catalog?.FindModelContextWindow(currentModel, provider)
            ?? 128_000;

        var contextData = new ContextData {
            Model = modelLabel,
            TotalTokens = EstimateTokens(history),
            MaxTokens = maxTokens,
        };

        AddRoleCategories(history, contextData);

        var visualizer = new ContextVisualizer();
        TerminalHelper.WriteLine(visualizer.Render(contextData));

        TerminalHelper.WriteLine($"  会话开始: {context.SessionStartedAt:yyyy-MM-dd HH:mm:ss} UTC");
        TerminalHelper.WriteLine($"  会话时长: {DurationFormatter.Format(sessionDuration, new DurationFormatOptions { UseAbbreviations = false, HideTrailingZeros = false })}");
        TerminalHelper.WriteLine($"  消息数量: {history.Count}");
        TerminalHelper.NewLine();

        return ChatCommandResult.Continue();
    }

    private static void AddRoleCategories(IReadOnlyList<ApiMessageRecord> history, ContextData contextData) {
        var roleCounts = history
            .GroupBy(m => m.Role)
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var (role, count) in roleCounts) {
            var tokens = EstimateTokensForRole(role, count);
            contextData.Categories.Add(new ContextCategory(
                role.ToLower() switch {
                    MessageRoleEnumConstants.System => "系统",
                    MessageRoleEnumConstants.User => "用户",
                    MessageRoleEnumConstants.Assistant => "助手",
                    MessageRoleEnumConstants.Tool => "工具",
                    _ => role
                },
                tokens,
                role.ToLower() switch {
                    MessageRoleEnumConstants.System => 0,
                    MessageRoleEnumConstants.User => 1,
                    MessageRoleEnumConstants.Assistant => 2,
                    MessageRoleEnumConstants.Tool => 3,
                    _ => 4
                }
            ));
        }
    }

    private static int EstimateTokens(IReadOnlyList<ApiMessageRecord> history) {
        var totalChars = 0;
        foreach (var msg in history)
            totalChars += msg.Content?.Length ?? 0;
        return totalChars / 4;
    }

    private static int EstimateTokensForRole(string role, int count) {
        var avgCharsPerMessage = role.ToLower() switch {
            MessageRoleEnumConstants.System => 200,
            MessageRoleEnumConstants.User => 150,
            MessageRoleEnumConstants.Assistant => 500,
            MessageRoleEnumConstants.Tool => 300,
            _ => 200
        };
        return count * avgCharsPerMessage / 4;
    }

}