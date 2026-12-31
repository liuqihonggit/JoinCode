namespace Core.Context;

/// <summary>
/// XML 格式工具调用解析器 — 解析 LLM 在 content 里输出的标准 XML 格式工具调用。
/// 支持 6 种格式：antml:invoke、tool_use、function_calls、function_call（单数）、孤立 invoke、antml:function_calls。
/// 此格式为某些模型不支持 function calling 协议时在 content 里的 fallback 输出，
/// 或模型异常输出时（如 CodeArts AI 输出 &lt;parameter name="newString"&gt;0）的防御性解析。
/// </summary>
public sealed class AntmlToolCallParser : ITextToolCallParser {
    private const string AntmlInvokeOpen = "<antml:invoke";
    private const string AntmlFunctionCallsOpen = "<antml:function_calls>";
    private const string UseElementOpen = "<tool_use>";
    private const string FunctionCallsOpen = "<function_calls>";
    private const string FunctionCallOpen = "<function_call";
    private const string InvokeOpen = "<invoke";

    private static readonly Regex AntmlInvokeRegex = new(
        @"<antml:invoke\s+name=""([^""]+)"">\s*(.*?)\s*</antml:invoke>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex AntmlParameterRegex = new(
        @"<antml:parameter\s+name=""([^""]+)"">(.*?)</antml:parameter>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ToolUseRegex = new(
        @"<tool_use>\s*<name>([^<]+)</name>\s*<input>\s*(.*?)\s*</input>\s*</tool_use>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex FunctionCallsRegex = new(
        @"<function_calls>\s*(.*?)\s*</function_calls>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex FunctionCallSingularRegex = new(
        @"<function_call\s+name=""([^""]+)"">\s*(.*?)\s*</function_call>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex AntmlFunctionCallsRegex = new(
        @"<antml:function_calls>\s*(.*?)\s*</antml:function_calls>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex InvokeRegex = new(
        @"<invoke\s+name=""([^""]+)"">\s*(.*?)\s*</invoke>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ParameterRegex = new(
        @"<parameter\s+name=""([^""]+)"">(.*?)</parameter>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <inheritdoc />
    public TextToolCallParseResult? TryParse(ReadOnlySpan<char> content) {
        if (content.IsEmpty) return null;

        // 六种格式的正则都要求出现下列字面开标签之一（正则未启用 IgnoreCase，Ordinal 精确等价）。
        // 普通回复不含任何标签时直接返回，跳过 ToString 分配与逐格式全串扫描。
        if (!HasAnyToolCallTag(content)) return null;

        var contentStr = content.ToString();

        var result = TryParseAntmlInvoke(contentStr);
        if (result is not null) return result;

        result = TryParseAntmlFunctionCalls(contentStr);
        if (result is not null) return result;

        result = TryParseToolUse(contentStr);
        if (result is not null) return result;

        result = TryParseFunctionCalls(contentStr);
        if (result is not null) return result;

        result = TryParseFunctionCallSingular(contentStr);
        if (result is not null) return result;

        result = TryParseStandaloneInvoke(contentStr);
        if (result is not null) return result;

        return null;
    }

    private static bool HasAnyToolCallTag(ReadOnlySpan<char> content) {
        return content.IndexOf("<antml:", StringComparison.Ordinal) >= 0
            || content.IndexOf(UseElementOpen.AsSpan(), StringComparison.Ordinal) >= 0
            || content.IndexOf(FunctionCallOpen.AsSpan(), StringComparison.Ordinal) >= 0
            || content.IndexOf(InvokeOpen.AsSpan(), StringComparison.Ordinal) >= 0;
    }

    private static TextToolCallParseResult? TryParseAntmlInvoke(string content) {
        if (content.IndexOf(AntmlInvokeOpen, StringComparison.Ordinal) < 0) return null;

        var matches = AntmlInvokeRegex.Matches(content);
        if (matches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match m in matches) {
            var toolName = m.Groups[1].Value;
            var invokeBody = m.Groups[2].Value;
            var arguments = ExtractParametersToJson(invokeBody, AntmlParameterRegex);
            toolCalls.Add(new ToolCallEntry {
                Id = null,
                Name = toolName,
                Arguments = arguments
            });
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(content, matches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    private static TextToolCallParseResult? TryParseAntmlFunctionCalls(string content) {
        if (content.IndexOf(AntmlFunctionCallsOpen, StringComparison.Ordinal) < 0) return null;

        var fcMatches = AntmlFunctionCallsRegex.Matches(content);
        if (fcMatches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match fcMatch in fcMatches) {
            var fcBody = fcMatch.Groups[1].Value;
            var invokeMatches = AntmlInvokeRegex.Matches(fcBody);
            foreach (Match m in invokeMatches) {
                var toolName = m.Groups[1].Value;
                var invokeBody = m.Groups[2].Value;
                var arguments = ExtractParametersToJson(invokeBody, AntmlParameterRegex);
                toolCalls.Add(new ToolCallEntry {
                    Id = null,
                    Name = toolName,
                    Arguments = arguments
                });
            }
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(content, fcMatches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    private static TextToolCallParseResult? TryParseToolUse(string content) {
        if (content.IndexOf(UseElementOpen, StringComparison.Ordinal) < 0) return null;

        var matches = ToolUseRegex.Matches(content);
        if (matches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match m in matches) {
            var toolName = m.Groups[1].Value.Trim();
            var inputBody = m.Groups[2].Value;
            var arguments = ExtractParametersToJson(inputBody, ParameterRegex);
            toolCalls.Add(new ToolCallEntry {
                Id = null,
                Name = toolName,
                Arguments = arguments
            });
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(content, matches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    private static TextToolCallParseResult? TryParseFunctionCalls(string content) {
        if (content.IndexOf(FunctionCallsOpen, StringComparison.Ordinal) < 0) return null;

        var fcMatches = FunctionCallsRegex.Matches(content);
        if (fcMatches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match fcMatch in fcMatches) {
            var fcBody = fcMatch.Groups[1].Value;
            var invokeMatches = InvokeRegex.Matches(fcBody);
            foreach (Match m in invokeMatches) {
                var toolName = m.Groups[1].Value;
                var invokeBody = m.Groups[2].Value;
                var arguments = ExtractParametersToJson(invokeBody, ParameterRegex);
                toolCalls.Add(new ToolCallEntry {
                    Id = null,
                    Name = toolName,
                    Arguments = arguments
                });
            }
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(content, fcMatches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    private static TextToolCallParseResult? TryParseFunctionCallSingular(string content) {
        if (content.IndexOf(FunctionCallOpen, StringComparison.Ordinal) < 0) return null;

        var matches = FunctionCallSingularRegex.Matches(content);
        if (matches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match m in matches) {
            var toolName = m.Groups[1].Value;
            var body = m.Groups[2].Value;
            var arguments = ExtractParametersToJson(body, ParameterRegex);
            toolCalls.Add(new ToolCallEntry {
                Id = null,
                Name = toolName,
                Arguments = arguments
            });
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(content, matches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    /// <summary>
    /// 解析孤立的 &lt;invoke name="..."&gt; 标签 — 不在 &lt;function_calls&gt; 包裹内的 invoke 标签。
    /// 某些模型直接输出 invoke 标签而没有外层 function_calls 包裹。
    /// 注意：此解析器放在最后，避免误匹配 function_calls 内的 invoke 标签。
    /// </summary>
    private static TextToolCallParseResult? TryParseStandaloneInvoke(string content) {
        if (content.IndexOf(InvokeOpen, StringComparison.Ordinal) < 0) return null;

        var matches = InvokeRegex.Matches(content);
        if (matches.Count == 0) return null;

        var contentWithoutFunctionCalls = FunctionCallsRegex.Replace(content, "");
        var standaloneMatches = InvokeRegex.Matches(contentWithoutFunctionCalls);
        if (standaloneMatches.Count == 0) return null;

        var toolCalls = new List<ToolCallEntry>();
        foreach (Match m in standaloneMatches) {
            var toolName = m.Groups[1].Value;
            var invokeBody = m.Groups[2].Value;
            var arguments = ExtractParametersToJson(invokeBody, ParameterRegex);
            toolCalls.Add(new ToolCallEntry {
                Id = null,
                Name = toolName,
                Arguments = arguments
            });
        }

        if (toolCalls.Count == 0) return null;

        var remainingText = RemoveMatchesAndTrim(contentWithoutFunctionCalls, standaloneMatches);

        return new TextToolCallParseResult {
            ToolCalls = toolCalls,
            RemainingText = remainingText
        };
    }

    /// <summary>
    /// 删除已匹配的片段后对剩余文本 Trim；全空返回 null。
    /// 与 <c>Regex.Replace(content, "").Trim()</c> 等价，但复用已枚举的匹配位置，避免二次全串扫描。
    /// </summary>
    private static string? RemoveMatchesAndTrim(string content, MatchCollection matches) {
        var sb = new StringBuilder(content.Length);
        var last = 0;
        foreach (Match m in matches) {
            sb.Append(content, last, m.Index - last);
            last = m.Index + m.Length;
        }
        sb.Append(content, last, content.Length - last);

        var remainingText = sb.ToString().Trim();
        return remainingText.Length == 0 ? null : remainingText;
    }

    /// <summary>
    /// 从 XML 参数标签中提取键值对，序列化为 JSON 字符串。
    /// 使用 JsonSerializer.Serialize 替代手写 StringBuilder 拼接，确保 JSON 格式正确性。
    /// </summary>
    private static string ExtractParametersToJson(string body, Regex parameterRegex) {
        var paramMatches = parameterRegex.Matches(body);
        if (paramMatches.Count == 0) return "{}";

        var dict = new Dictionary<string, string>(paramMatches.Count);
        foreach (Match m in paramMatches)
            dict[m.Groups[1].Value] = m.Groups[2].Value;

        return JsonSerializer.Serialize(dict, ChatServiceJsonContext.Default.DictionaryStringString);
    }
}
