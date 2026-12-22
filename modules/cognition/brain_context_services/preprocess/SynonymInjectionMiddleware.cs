namespace Core.Context;

/// <summary>
/// 同义词注入中间件 — 检测同义词并注入补充上下文
/// </summary>
public sealed partial class SynonymInjectionMiddleware : ServiceEntity, IAnalyzePreprocessMiddleware {
    private readonly ISynonymMap _synonymMap;
    private readonly ISystemReminderManager _reminderManager;
    private readonly ILogger<SynonymInjectionMiddleware>? _logger;

    /// <summary>错误行为策略：继续执行后续中间件</summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>
    /// 初始化同义词注入中间件
    /// </summary>
    /// <param name="synonymMap">同义词映射表</param>
    /// <param name="reminderManager">系统提醒管理器</param>
    /// <param name="logger">可选日志记录器</param>
    public SynonymInjectionMiddleware(
        ISynonymMap synonymMap,
        ISystemReminderManager reminderManager,
        ILogger<SynonymInjectionMiddleware>? logger = null) {
        _synonymMap = synonymMap;
        _reminderManager = reminderManager;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task InvokeAsync(PreprocessContext context, MiddlewareDelegate<PreprocessContext> next, CancellationToken ct) {
        var userInput = SendReminderInjector.StripSystemReminderBlocks(context.Message);
        var allMatches = SynonymAnalyzer.Analyze(userInput, _synonymMap);
        var synonymMatches = allMatches
            .Where(m => CooldownService.ShouldTrigger($"synonym-{m.MatchedKey}"))
            .ToList();
        foreach (var m in synonymMatches) {
            CooldownService.RecordTrigger($"synonym-{m.MatchedKey}");
        }
        var synonymInjectionIds = new List<string>();

        foreach (var match in synonymMatches) {
            var synonymId = $"synonym-injection-{Guid.NewGuid():N}";
            synonymInjectionIds.Add(synonymId);
            _logger?.LogInformation("[SynonymInjection] 检测到同义词 '{Key}'，已注入补充内容", match.MatchedKey);
        }

        if (synonymMatches.Count > 0) {
            await Task.WhenAll(synonymMatches.Zip(synonymInjectionIds, (match, id) =>
                _reminderManager.AddReminderAsync(id, match.SupplementaryContent, priority: 50, ct: ct))).ConfigureAwait(false);

            var synonymKeys = string.Join("', '", synonymMatches.Select(m => m.MatchedKey));
            var synonymInfo = context.KeywordPromptInjectionInfo != null
                ? $"{context.KeywordPromptInjectionInfo}\n[同义词补充: 检测到 '{synonymKeys}'，已自动注入补充上下文]"
                : $"[同义词补充: 检测到 '{synonymKeys}'，已自动注入补充上下文]";

            context.SynonymPromptInjectionInfo = synonymInfo;
            context.PromptInjectionInfo = synonymInfo;
        } else {
            context.PromptInjectionInfo = context.KeywordPromptInjectionInfo;
        }

        context.SynonymInjectionIds = synonymInjectionIds;

        await next(context, ct).ConfigureAwait(false);
    }
}