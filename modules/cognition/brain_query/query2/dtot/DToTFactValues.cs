namespace Core.Query.DToT;

/// <summary>事实表读取助手 — 类型不符/缺失时返回调用方给的兜底值，不做隐式转换。</summary>
internal static class DToTFactValues {
    /// <summary>读取字符串事实。</summary>
    /// <param name="facts">事实表。</param>
    /// <param name="key">事实名。</param>
    /// <param name="fallback">缺失或类型不符时的兜底值。</param>
    public static string GetString(IReadOnlyDictionary<string, FactValue> facts, string key, string fallback = "") =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.String ? value.StringValue : fallback;

    /// <summary>读取布尔事实。</summary>
    /// <param name="facts">事实表。</param>
    /// <param name="key">事实名。</param>
    public static bool GetBool(IReadOnlyDictionary<string, FactValue> facts, string key) =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.Bool && value.BoolValue;
}
