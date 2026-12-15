namespace McpToolRegistry;

/// <summary>
/// 多字段分析器 — 检测工具结果文本中字段/属性过多的类、结构体、record
/// 触发情绪：Sadness（难过）— "此处令人难过，字段过多，疑似承担多个职责了，要不建议拆分？"
/// </summary>
public sealed class MultiFieldAnalyzer : IAestheticAnalyzer {
    private const string CooldownKey = "multi-field-sadness";
    private static readonly TimeSpan Cooldown = FeatureFlagCatalog.GetTimeSpan("MultiFieldAnalyzer.CooldownMs");
    private readonly CooldownService _cooldown;
    private static readonly Regex FieldPattern = new(
        @"(?:public|private|internal|protected)\s+(?:readonly\s+|static\s+|volatile\s+|const\s+)?(?:\w+(?:<[^>]+>)?(?:\[\])?)\s+\w+\s*(?:\{|;|=)",
        // NonBacktracking：工具结果可能是整文件/整段日志（真机：write 工具结果触发 Regex 50ms 超时，
        // 用户屏幕上出现诊断堆栈）。线性时间匹配 + 超时兜底，分析器永不因输入长度失败。
        RegexOptions.NonBacktracking,
        FeatureFlagCatalog.GetTimeSpan("MultiFieldAnalyzer.DurationMs"));

    private static readonly int FieldThreshold = FeatureFlagCatalog.GetInt("MultiFieldAnalyzer.FieldThreshold"); // yaml默认 7

    /// <summary>
    /// 构造多字段分析器 — 注入可选冷却服务，默认用全局单例
    /// </summary>
    /// <param name="cooldown">冷却服务实例 — DI 注入或测试传入独立实例</param>
    public MultiFieldAnalyzer(CooldownService? cooldown = null) {
        _cooldown = cooldown ?? CooldownService.Instance;
    }

    /// <summary>
    /// 分析工具结果文本，检测字段/属性数量是否超过阈值
    /// </summary>
    /// <param name="context">工具执行上下文 — Result 已由上游中间件填充</param>
    /// <param name="feedback">输出难过情绪反馈 — 返回 true 时有效</param>
    /// <returns>true 表示字段过多；false 表示正常</returns>
    public bool TryAnalyze(ToolExecutionContext context, [MaybeNullWhen(false)] out AestheticFeedback feedback) {
        feedback = default;

        if (context.Result is null) return false;
        var text = context.Result.GetFirstText();
        if (string.IsNullOrEmpty(text)) return false;

        var matches = FieldPattern.Matches(text);
        if (matches.Count <= FieldThreshold) return false;

        if (!_cooldown.TryTrigger(CooldownKey, Cooldown)) return false;

        feedback = new AestheticFeedback {
            Emotion = AestheticEmotion.Sadness,
            Message = $"此处令人难过，字段过多（{matches.Count} 个），疑似承担多个职责了，要不建议拆分？",
            Suggestion = "按职责拆分为多个类，每个类只承担单一职责。"
        };
        return true;
    }
}
