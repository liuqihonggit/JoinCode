namespace Core.Query.Perception;

/// <summary>看门狗文本格式化辅助 — 时间与截断统一口径。</summary>
internal static class ToolTaskWatchdogText {
    /// <summary>截断文本；空值返回占位符。</summary>
    /// <param name="text">原始文本。</param>
    /// <param name="max">最大字符数。</param>
    public static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "-" : text.Length <= max ? text : text[..max] + "…";

    /// <summary>把时长格式化为秒或分秒。</summary>
    /// <param name="value">时长。</param>
    public static string Format(TimeSpan value) {
        var seconds = (int)Math.Max(0, value.TotalSeconds);
        return seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m{seconds % 60:00}s";
    }
}