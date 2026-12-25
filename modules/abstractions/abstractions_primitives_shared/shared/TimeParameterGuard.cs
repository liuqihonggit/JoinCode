namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 时间/百分比参数护栏（TASK367）— 参数目录对负数照单全收会直接把防护变成故障
/// （<c>Task.Delay</c> 负数立即抛异常、预算负数恒不触发提示），业务侧读出后必须先过这里：
/// 非法值回退安全默认值，并把原因登记到全局错误表供摘要注入提示 AI。
/// </summary>
public static class TimeParameterGuard {
    /// <summary>时长参数上限（30 天，毫秒）— 超过视为配置错误，避免 TimeSpan 溢出与"等于没护栏"。</summary>
    public const long MaxDurationMs = 2_592_000_000;

    /// <summary>百分比参数下限（含）。</summary>
    public const int MinPercent = 1;

    /// <summary>百分比参数上限（含）。</summary>
    public const int MaxPercent = 100;

    private static readonly ConcurrentDictionary<string, string> Errors = new(StringComparer.Ordinal);

    /// <summary>
    /// 校验毫秒时长参数：合法范围 0..<see cref="MaxDurationMs"/>；负值/超限回退 <paramref name="fallbackMs"/> 并登记错误。
    /// </summary>
    /// <param name="key">参数键名（同时作为错误表的去重键）。</param>
    /// <param name="rawMs">参数目录读出的原始毫秒值。</param>
    /// <param name="fallbackMs">非法时回退的安全默认毫秒值。</param>
    /// <returns>校验后的时长。</returns>
    public static TimeSpan DurationMs(string key, long rawMs, long fallbackMs) {
        if (rawMs >= 0 && rawMs <= MaxDurationMs)
            return TimeSpan.FromMilliseconds(rawMs);

        var reason = rawMs < 0
            ? $"为负值（{rawMs}ms）"
            : $"超出上限（{rawMs}ms > {MaxDurationMs}ms）";
        Record(key, $"{key} {reason}，已回退默认 {fallbackMs}ms；请修正参数后重启");
        return TimeSpan.FromMilliseconds(fallbackMs);
    }

    /// <summary>
    /// 校验百分比参数：合法范围 <see cref="MinPercent"/>..<see cref="MaxPercent"/>；
    /// 0/负数/超 100 回退 <paramref name="fallback"/> 并登记错误（0 会让软提示静默失效，等于撤掉护栏）。
    /// </summary>
    /// <param name="key">参数键名（同时作为错误表的去重键）。</param>
    /// <param name="raw">参数目录读出的原始值。</param>
    /// <param name="fallback">非法时回退的安全默认值。</param>
    /// <returns>校验后的百分比。</returns>
    public static int Percent(string key, int raw, int fallback) {
        if (raw is >= MinPercent and <= MaxPercent)
            return raw;

        var reason = raw < 0
            ? $"为负值（{raw}）"
            : $"超出范围 {MinPercent}-{MaxPercent}（{raw}）";
        Record(key, $"{key} {reason}，已回退默认 {fallback}；请修正参数后重启");
        return fallback;
    }

    private static void Record(string key, string message) => Errors[key] = message;

    /// <summary>当前已登记的非法参数（按 key 去重、按文本排序）— 摘要注入提示 AI 用。</summary>
    /// <returns>错误信息快照。</returns>
    public static IReadOnlyList<string> GetErrors() =>
        Errors.Values.OrderBy(static value => value, StringComparer.Ordinal).ToArray();

    /// <summary>清空错误表（测试隔离用；生产只写不读，仅在启动期登记一次）。</summary>
    public static void ResetErrors() => Errors.Clear();
}