namespace Infrastructure.Diagnostics;

/// <summary>脱敏截断后的参数/结果捕获结果。</summary>
public sealed record ToolTraceCapture(string Preview, int TotalChars);

/// <summary>工具 trace 的参数/结果脱敏与截断（DSG071）。</summary>
public static class ToolTraceSanitizer {
    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.Ordinal) {
        "token", "accesstoken", "refreshtoken", "idtoken", "authtoken", "apitoken",
        "secret", "clientsecret", "apikey", "accesskey", "privatekey",
        "password", "passwd", "authorization", "cookie", "credential", "credentials",
    };

    private static readonly Regex BearerPattern = new(@"\bBearer\s+[A-Za-z0-9._\-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex KnownTokenPattern = new(
        @"\b(?:sk-[A-Za-z0-9_\-]{8,}|gh[pousr]_[A-Za-z0-9]{10,}|AKIA[0-9A-Z]{12,})\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex AssignmentPattern = new(
        @"(?i)\b(api[_-]?key|access[_-]?token|refresh[_-]?token|token|secret|password|passwd|authorization)\s*[:=]\s*[^\s,;|]+",
        RegexOptions.CultureInvariant);

    /// <summary>键名是否属于敏感字段（大小写/下划线/连字符归一）。</summary>
    public static bool IsSensitiveKey(string key) {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var normalized = key.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
        return SensitiveKeys.Contains(normalized)
            || normalized.EndsWith("password", StringComparison.Ordinal)
            || normalized.EndsWith("secret", StringComparison.Ordinal)
            || normalized.EndsWith("apikey", StringComparison.Ordinal)
            || normalized.EndsWith("accesskey", StringComparison.Ordinal)
            || normalized.EndsWith("privatekey", StringComparison.Ordinal);
    }

    /// <summary>对任意文本做凭据模式脱敏。</summary>
    public static string SanitizeText(string? text) {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var value = BearerPattern.Replace(text, "Bearer [REDACTED]");
        value = KnownTokenPattern.Replace(value, "[REDACTED]");
        value = AssignmentPattern.Replace(value, "$1=[REDACTED]");
        return value;
    }

    /// <summary>截断文本并标注省略字符数。</summary>
    public static string Truncate(string text, int maxChars) {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return string.Empty;
        if (text.Length <= maxChars) return text;
        var omitted = text.Length - maxChars;
        return $"{text[..maxChars]}…(+{omitted} chars)";
    }

    /// <summary>脱敏窗口在预览上限外多取的前瞻字符数，保证跨边界的凭据 token 也能完整匹配。</summary>
    private static readonly int SanitizeMargin = Math.Max(16, FeatureFlagCatalog.GetInt("ToolTrace.SanitizeMarginChars"));

    /// <summary>把工具参数脱敏成单行预览 — 只对预览窗口+余量做正则脱敏，避免对整文件写入参数做全量扫描。</summary>
    public static ToolTraceCapture CaptureArguments(
        IReadOnlyDictionary<string, JsonElement> arguments, int maxChars) {
        if (arguments.Count == 0) return new ToolTraceCapture(string.Empty, 0);
        var previewLimit = Math.Max(1, maxChars);
        var builder = new StringBuilder();
        long totalChars = 0;
        var first = true;
        var appended = false;
        foreach (var pair in arguments) {
            if (!first) totalChars += 3; // " | "
            first = false;
            totalChars += pair.Key.Length + 1; // "key="
            var sensitive = IsSensitiveKey(pair.Key);
            var raw = sensitive
                ? "[REDACTED]"
                : pair.Value.ValueKind == JsonValueKind.String ? pair.Value.GetString() ?? string.Empty : pair.Value.GetRawText();
            totalChars += raw.Length;
            if (builder.Length > previewLimit) continue;
            if (appended) builder.Append(" | ");
            appended = true;
            builder.Append(pair.Key).Append('=');
            if (sensitive) {
                builder.Append(raw);
            } else {
                var window = raw.Length <= previewLimit + SanitizeMargin ? raw : raw[..(previewLimit + SanitizeMargin)];
                builder.Append(SanitizeText(window));
            }
        }
        var clippedTotal = (int)Math.Min(int.MaxValue, totalChars);
        var preview = builder.ToString();
        if (preview.Length <= previewLimit)
            return new ToolTraceCapture(preview, clippedTotal);
        return new ToolTraceCapture(
            $"{preview[..previewLimit]}…(+{Math.Max(0, clippedTotal - previewLimit)} chars)", clippedTotal);
    }

    /// <summary>把工具结果脱敏成预览 — 只脱敏预览窗口+余量，返回预览与原始文本长度。</summary>
    public static ToolTraceCapture CaptureOutput(string? text, int maxChars) {
        if (string.IsNullOrEmpty(text)) return new ToolTraceCapture(string.Empty, 0);
        var previewLimit = Math.Max(1, maxChars);
        var window = text.Length <= previewLimit + SanitizeMargin ? text : text[..(previewLimit + SanitizeMargin)];
        var sanitized = SanitizeText(window);
        if (sanitized.Length <= previewLimit)
            return new ToolTraceCapture(sanitized, text.Length);
        return new ToolTraceCapture(
            $"{sanitized[..previewLimit]}…(+{Math.Max(0, text.Length - previewLimit)} chars)", text.Length);
    }
}

/// <summary>一次工具调用的 trace 采集作用域 — Begin 开始计时，Complete 落盘一条记录。</summary>
public sealed class ToolTraceScope {
    private readonly bool _enabled;
    private readonly string _toolName;
    private readonly long _startedAt;
    private readonly int _argsChars;
    private readonly string _argsPreview;
    private readonly SessionId? _sessionId;
    private readonly AgentId? _agentId;
    private readonly string? _bot;
    private string _group;
    private string _tier;
    private TraceId? _traceId;
    private SpanId? _spanId;

    private ToolTraceScope() {
        _enabled = false;
        _toolName = string.Empty;
        _argsPreview = string.Empty;
        _group = "unknown";
        _tier = "unknown";
    }

    private ToolTraceScope(
        string toolName, long startedAt, string argsPreview, int argsChars,
        SessionId? sessionId, AgentId? agentId, string? bot, string? group, string? tier) {
        _enabled = true;
        _toolName = toolName;
        _startedAt = startedAt;
        _argsPreview = argsPreview;
        _argsChars = argsChars;
        _sessionId = sessionId;
        _agentId = agentId;
        _bot = bot;
        _group = string.IsNullOrWhiteSpace(group) ? "unknown" : group;
        _tier = string.IsNullOrWhiteSpace(tier) ? "unknown" : tier;
    }

    /// <summary>开始一次采集；总开关关闭时返回空作用域，不读取参数/不脱敏。</summary>
    public static ToolTraceScope Begin(
        string toolName, IReadOnlyDictionary<string, JsonElement> arguments,
        string? group = null, string? tier = null) {
        if (!JccFeatureFlags.ToolTraceEnabled) return new ToolTraceScope();
        var maxArgs = FeatureFlagCatalog.GetInt("ToolTrace.MaxArgsChars");
        var (preview, total) = ToolTraceSanitizer.CaptureArguments(arguments, maxArgs);
        var context = SubAgentContext.Current;
        var bot = context?.SubagentName ?? context?.Role.ToString();
        return new ToolTraceScope(
            toolName,
            Stopwatch.GetTimestamp(),
            preview,
            total,
            context?.SessionId,
            context?.AgentId,
            bot,
            group,
            tier);
    }

    /// <summary>补充工具分组/层级元数据（如注册表直调路径从 handler 读取分组）。</summary>
    public ToolTraceScope WithToolMetadata(string? group, string? tier = null) {
        if (!string.IsNullOrWhiteSpace(group)) _group = group;
        if (!string.IsNullOrWhiteSpace(tier)) _tier = tier;
        return this;
    }

    /// <summary>补充遥测 span 的 trace/span id（可选）。</summary>
    public ToolTraceScope WithSpan(ITelemetrySpan? span) {
        if (span is not null) {
            _traceId = span.TraceId;
            _spanId = span.SpanId;
        }
        return this;
    }

    /// <summary>结束采集并落盘；返回原结果，绝不改变工具返回值。</summary>
    public ToolResult Complete(ToolResult result, string? forcedStatus = null) {
        if (!_enabled) return result;
        try {
            var elapsed = Stopwatch.GetElapsedTime(_startedAt);
            var output = ToolTraceSanitizer.CaptureOutput(result.GetTextContent(), FeatureFlagCatalog.GetInt("ToolTrace.MaxResultChars"));
            var status = forcedStatus ?? (result.IsError ? "error" : "ok");
            var traceId = _traceId
                ?? (Activity.Current is { } activity ? TraceId.From(activity.TraceId.ToHexString()) : null)
                ?? TraceId.From(Guid.NewGuid().ToString("N")[..16]);
            var record = new ToolTraceRecord {
                Ts = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                TraceId = traceId,
                SpanId = _spanId,
                SessionId = _sessionId,
                AgentId = _agentId,
                Bot = _bot,
                Tool = _toolName,
                Group = _group,
                Tier = _tier,
                Status = status,
                ErrorCode = result.ErrorCode,
                DurationMs = Math.Round(elapsed.TotalMilliseconds, 2),
                ArgsChars = _argsChars,
                ArgsPreview = _argsPreview,
                OutputChars = output.TotalChars,
                OutputPreview = output.Preview,
            };
            ToolTraceStore.Default.Write(record);
        } catch (Exception ex) {
            Diag.WriteLine($"[TOOL-TRACE] complete failed for {_toolName}: {ex.GetType().Name}: {ex.Message}");
        }
        return result;
    }
}

/// <summary>trace 聚合与 XML/文本摘要（供 jcc trace 与外部 AI 使用）。</summary>
public static class ToolTraceAnalyzer {
    /// <summary>聚合最近记录为紧凑摘要。</summary>
    public static ToolTraceSummary Summarize(IReadOnlyList<ToolTraceRecord> records) {
        var tools = records
            .GroupBy(static r => r.Tool, StringComparer.OrdinalIgnoreCase)
            .Select(static group => {
                var list = group.ToList();
                var durations = list.Select(static r => r.DurationMs).OrderBy(static d => d).ToList();
                var p95Index = durations.Count == 0 ? 0 : Math.Clamp((int)Math.Ceiling(durations.Count * 0.95) - 1, 0, durations.Count - 1);
                var first = list[0];
                return new ToolTraceToolSummary {
                    Tool = group.Key,
                    Group = first.Group,
                    Tier = first.Tier,
                    Calls = list.Count,
                    Errors = list.Count(static r => !string.Equals(r.Status, "ok", StringComparison.Ordinal)),
                    AvgMs = durations.Count == 0 ? 0 : Math.Round(durations.Average(), 2),
                    P95Ms = durations.Count == 0 ? 0 : durations[p95Index],
                    MaxMs = durations.Count == 0 ? 0 : durations[^1],
                    OutputChars = list.Sum(static r => (long)r.OutputChars),
                };
            })
            .OrderByDescending(static t => t.Calls)
            .ThenBy(static t => t.Tool, StringComparer.Ordinal)
            .ToList();

        var recentErrors = records
            .Where(static r => !string.Equals(r.Status, "ok", StringComparison.Ordinal))
            .TakeLast(5)
            .Select(static r => new ToolTraceErrorSummary {
                Tool = r.Tool,
                Code = r.ErrorCode,
                Ms = r.DurationMs,
                At = r.Ts,
                Preview = r.OutputPreview,
            })
            .ToList();

        return new ToolTraceSummary {
            Count = records.Count,
            Errors = records.Count(static r => !string.Equals(r.Status, "ok", StringComparison.Ordinal)),
            Tools = tools,
            RecentErrors = recentErrors,
        };
    }

    /// <summary>渲染紧凑 XML 摘要 — 给外部 AI 读，避免整日志灌上下文。</summary>
    public static string RenderSummaryXml(ToolTraceSummary summary) {
        var builder = new StringBuilder();
        builder.Append("<tool_trace count=\"").Append(summary.Count)
            .Append("\" errors=\"").Append(summary.Errors).AppendLine("\">");
        foreach (var tool in summary.Tools) {
            builder.Append("  <tool name=\"").Append(Escape(tool.Tool))
                .Append("\" group=\"").Append(Escape(tool.Group))
                .Append("\" tier=\"").Append(Escape(tool.Tier))
                .Append("\" calls=\"").Append(tool.Calls)
                .Append("\" errors=\"").Append(tool.Errors)
                .Append("\" avg_ms=\"").Append(FormatNumber(tool.AvgMs))
                .Append("\" p95_ms=\"").Append(FormatNumber(tool.P95Ms))
                .Append("\" max_ms=\"").Append(FormatNumber(tool.MaxMs))
                .Append("\" output_chars=\"").Append(tool.OutputChars).AppendLine("\" />");
        }
        foreach (var error in summary.RecentErrors) {
            builder.Append("  <error tool=\"").Append(Escape(error.Tool))
                .Append("\" code=\"").Append(Escape(error.Code ?? string.Empty))
                .Append("\" ms=\"").Append(FormatNumber(error.Ms))
                .Append("\" at=\"").Append(Escape(error.At))
                .Append("\" preview=\"").Append(Escape(error.Preview)).AppendLine("\" />");
        }
        builder.Append("</tool_trace>");
        return builder.ToString();
    }

    /// <summary>渲染单条记录为一行 XML。</summary>
    public static string RenderRecordXml(ToolTraceRecord record) =>
        $"<call tool=\"{Escape(record.Tool)}\" group=\"{Escape(record.Group)}\" tier=\"{Escape(record.Tier)}\" status=\"{Escape(record.Status)}\" code=\"{Escape(record.ErrorCode ?? string.Empty)}\" ms=\"{FormatNumber(record.DurationMs)}\" output_chars=\"{record.OutputChars}\" at=\"{Escape(record.Ts)}\" preview=\"{Escape(record.OutputPreview)}\" />";

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;

    private static string FormatNumber(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
}