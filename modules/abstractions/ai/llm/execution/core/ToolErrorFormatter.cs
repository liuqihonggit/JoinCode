namespace JoinCode.Abstractions.LLM.Execution;

/// <summary>
/// 工具错误消息格式化器 — 把机器格式的错误结果还原成用户可读的两类文本：
/// ① <c>&lt;tool_use_error&gt;...&lt;/tool_use_error&gt;</c> 标签（旧路径）；
/// ② ADR 0156 统一 JSON（<see cref="ToolErrorJson"/>），只取 message 与建议。
/// 三套 UI（CLI/TUI/GUI）共用，避免把原始标签或 <c>{"type":...}</c> 直接暴露给用户。
/// 回归背景：SchemaValidationMiddleware / 工具执行网关把错误包在 &lt;tool_use_error&gt; 标签里，
/// 直接显示让用户看到 XML 标签，且 200 字符截断常切断关键错误信息；
/// TASK231 真机再发现统一 JSON 之后终端改成满屏 <c>{"type":"execution_failed","message":"...\r\n..."}</c>，
/// 转义字符、空 details/suggestions 全部糊在用户脸上。
/// </summary>
public static class ToolErrorFormatter {
    private const string StartTag = "<tool_use_error>";
    private const string EndTag = "</tool_use_error>";

    /// <summary>失败结果的传输前缀 — <c>QueryChunkFactory</c> 加在正文前，给模型区分「工具失败」，不属于用户内容。</summary>
    private const string TransportPrefix = "Error: ";

    /// <summary>
    /// 从结果文本中提取错误消息。识别 &lt;tool_use_error&gt; 标签与统一 JSON 两种机器格式；
    /// 都不匹配时原样返回。仅当 isError=true 时解析，正常结果原样返回。
    /// </summary>
    /// <param name="resultText">工具结果原始文本。</param>
    /// <param name="isError">是否为错误结果。</param>
    /// <returns>友好的错误消息，或原文。</returns>
    public static string ExtractMessage(string? resultText, bool isError) {
        if (string.IsNullOrEmpty(resultText))
            return string.Empty;

        if (!isError)
            return resultText;

        if (TryExtractTaggedMessage(resultText) is { } tagged)
            return tagged;

        return TryUnwrapStructuredError(resultText, out var friendly) ? friendly : resultText;
    }

    /// <summary>解析 &lt;tool_use_error&gt; 标签；无标签返回 null（区别于「标签内为空」）。</summary>
    private static string? TryExtractTaggedMessage(string text) {
        var startIdx = text.IndexOf(StartTag, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0)
            return null;

        var contentStart = startIdx + StartTag.Length;
        var endIdx = text.IndexOf(EndTag, contentStart, StringComparison.OrdinalIgnoreCase);
        return endIdx <= contentStart
            ? text[contentStart..].Trim()
            : text[contentStart..endIdx].Trim();
    }

    /// <summary>
    /// 解析统一 JSON 错误（ADR 0156）— 用户只需要 message，外加与正文不重复的可操作建议。
    /// 用源生成上下文反序列化（NativeAOT 下无反射），解析失败按原文处理。
    /// </summary>
    private static bool TryUnwrapStructuredError(string text, [NotNullWhen(true)] out string? message) {
        message = null;

        var trimmed = text.AsSpan().TrimStart();
        // QueryChunkFactory 给失败结果加了 "Error: " 传输前缀（给模型看的标注），解析前必须剥掉
        if (trimmed.StartsWith(TransportPrefix, StringComparison.Ordinal))
            trimmed = trimmed[TransportPrefix.Length..].TrimStart();
        if (trimmed.Length == 0 || trimmed[0] != '{')
            return false;

        ToolErrorJson? error;
        try {
            error = JsonSerializer.Deserialize(trimmed, ToolErrorJsonContext.Default.ToolErrorJson);
        } catch (JsonException) {
            return false;
        }

        if (error?.Message is not { Length: > 0 } body)
            return false;

        var builder = new StringBuilder(body.TrimEnd());

        // 护栏消息的 suggestions 常是正文最后一句的复述，重复追加只会让用户多看一遍。
        // 字段缺省时反序列化结果是 null（不是空集合），这里一并兜住。
        var extraSuggestions = (error.Suggestions ?? [])
            .Where(suggestion => !string.IsNullOrWhiteSpace(suggestion)
                && !body.Contains(suggestion, StringComparison.Ordinal))
            .ToArray();
        if (extraSuggestions.Length > 0)
            builder.Append("\n建议: ").Append(string.Join("；", extraSuggestions));

        message = builder.ToString();
        return true;
    }
}