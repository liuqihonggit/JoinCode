namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 错误遥测记录扩展 — 命令、MCP、工具等失败路径统一上报到遥测与分析文件。
/// 约定指标名 <c>errors.{category}</c>，事件标签包含 category/message，便于按来源过滤与聚合。
/// </summary>
public static class TelemetryErrorExtensions {
    /// <summary>记录一次错误事件（字符串消息）。</summary>
    public static void RecordError(
        this ITelemetryService? telemetry,
        string category,
        string message,
        IReadOnlyDictionary<string, string>? tags = null) {
        if (telemetry is null) {
            return;
        }

        var eventTags = new Dictionary<string, string> {
            ["category"] = category,
            ["message"] = message ?? string.Empty,
        };
        if (tags is not null) {
            foreach (var (key, value) in tags) {
                eventTags[key] = value;
            }
        }

        telemetry.GetCounter($"errors.{category}", "count", "Error occurrences recorded for diagnostics")
            .Add(1, eventTags);
    }

    /// <summary>记录一次异常错误事件（保留异常类型与消息）。</summary>
    public static void RecordError(
        this ITelemetryService? telemetry,
        string category,
        Exception exception,
        IReadOnlyDictionary<string, string>? tags = null) {
        ArgumentNullException.ThrowIfNull(exception);
        var message = $"{exception.GetType().Name}: {exception.Message}";
        var eventTags = tags is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(tags);
        eventTags["exception.type"] = exception.GetType().FullName ?? exception.GetType().Name;
        telemetry.RecordError(category, message, eventTags);
    }
}