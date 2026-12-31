namespace Core.Hooks.Configuration;

/// <summary>
/// 钩子输入字段名常量
/// </summary>
public static class InputFieldNames {
    /// <summary>
    /// command 字段名
    /// </summary>
    public const string Command = "command";
}

/// <summary>
/// 钩子条件求值器接口 — 对钩子配置中的 if 条件表达式进行求值
/// </summary>
public interface IHookConditionEvaluator {
    /// <summary>
    /// 异步求值条件表达式
    /// </summary>
    /// <param name="condition">条件表达式,支持 &amp;&amp; / || / ! / event: / matcher: / input. 等语法</param>
    /// <param name="input">钩子输入</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>条件成立返回 true,否则返回 false;空条件默认返回 true</returns>
    Task<bool> EvaluateAsync(
        string? condition,
        HookInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 钩子条件求值器 — 解析并求值 if 条件表达式,支持逻辑组合、事件/匹配器/输入字段匹配与正则模式
/// </summary>
public sealed partial class HookConditionEvaluator : ServiceEntity, IHookConditionEvaluator {
    private readonly ILogger<HookConditionEvaluator>? _logger;

    private static ImmutableHamT<string, Regex> ConditionPatternCache = ImmutableHamT<string, Regex>.Empty;

    /// <summary>
    /// 正则匹配超时（毫秒）— ReDoS 防护:超过此时间则视为恶意正则,抛 RegexMatchTimeoutException 被 MatchesPattern catch 后返回 false
    /// </summary>
    internal static readonly int RegexMatchTimeoutMs = FeatureFlagCatalog.GetInt("HookConditionEvaluator.RegexMatchTimeoutMs"); // yaml默认 500

    /// <summary>无锁 CAS 获取或添加缓存的 Regex — 带 matchTimeout 防 ReDoS 指数级回溯</summary>
    private static Regex GetOrAddRegex(ref ImmutableHamT<string, Regex> cache, string pattern) {
        if (cache.TryGetValue(pattern, out var existing)) return existing;
        // matchTimeout: 超过 RegexMatchTimeoutMs 则抛 RegexMatchTimeoutException,被 MatchesPattern catch 后返回 false
        var regex = new Regex(
            pattern,
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            matchTimeout: TimeSpan.FromMilliseconds(RegexMatchTimeoutMs));
        while (true) {
            var current = cache;
            if (current.TryGetValue(pattern, out existing)) return existing;
            var updated = current.Add(pattern, regex);
            if (Interlocked.CompareExchange(ref cache, updated, current) == current) return regex;
        }
    }

    /// <summary>
    /// 构造函数 — 注入可选的日志记录器
    /// </summary>
    /// <param name="logger">可选的日志记录器</param>
    public HookConditionEvaluator(ILogger<HookConditionEvaluator>? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<bool> EvaluateAsync(
        string? condition,
        HookInput input,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(condition)) {
            return Task.FromResult(true);
        }

        try {
            var result = EvaluateCondition(condition.Trim(), input);
            _logger?.LogDebug(
                "Condition '{Condition}' evaluated to {Result} for event {Event}",
                condition,
                result,
                input.Event);

            return Task.FromResult(result);
        } catch (Exception ex) {
            _logger?.LogError(ex, "Failed to evaluate condition: {Condition}", condition);
            return Task.FromResult(true);
        }
    }

    private enum ConditionCombine { Leaf, Single, Any, All }

    private sealed class ConditionFrame {
        internal string Condition { get; init; } = "";
        internal ConditionCombine Combine { get; set; }
        internal string[] Parts { get; set; } = [];
        internal int NextIndex { get; set; }
        internal bool Accumulator { get; set; }
        internal bool Negate { get; set; }
        internal bool Initialized { get; set; }
    }

    internal bool EvaluateCondition(string condition, HookInput input) {
        var stack = new Stack<ConditionFrame>();
        stack.Push(new ConditionFrame { Condition = condition });

        while (stack.Count > 0) {
            var frame = stack.Peek();
            if (!frame.Initialized) {
                frame.Initialized = true;
                InitializeConditionFrame(frame);
            }

            if (frame.Combine == ConditionCombine.Leaf) {
                var leafValue = EvaluateSingleCondition(frame.Condition, input);
                var finalLeaf = frame.Negate ? !leafValue : leafValue;
                stack.Pop();
                if (stack.Count == 0) return finalLeaf;
                AccumulateCondition(stack.Peek(), finalLeaf);
                continue;
            }

            if (frame.NextIndex < frame.Parts.Length) {
                var child = frame.Parts[frame.NextIndex++];
                stack.Push(new ConditionFrame { Condition = child });
                continue;
            }

            var value = frame.Negate ? !frame.Accumulator : frame.Accumulator;
            stack.Pop();
            if (stack.Count == 0) return value;
            AccumulateCondition(stack.Peek(), value);
        }

        return false;
    }

    private static void InitializeConditionFrame(ConditionFrame frame) {
        var condition = frame.Condition;
        if (condition.Contains("||")) {
            frame.Combine = ConditionCombine.Any;
            frame.Parts = condition.Split("||", StringSplitOptions.TrimEntries);
            frame.Accumulator = false;
        } else if (condition.Contains("&&")) {
            frame.Combine = ConditionCombine.All;
            frame.Parts = condition.Split("&&", StringSplitOptions.TrimEntries);
            frame.Accumulator = true;
        } else if (condition.StartsWith('!')) {
            frame.Combine = ConditionCombine.Single;
            frame.Parts = [condition[1..].Trim()];
            frame.Negate = !frame.Negate;
        } else if (condition.StartsWith('(') && condition.EndsWith(')')) {
            frame.Combine = ConditionCombine.Single;
            frame.Parts = [condition[1..^1].Trim()];
        } else {
            frame.Combine = ConditionCombine.Leaf;
        }
    }

    private static void AccumulateCondition(ConditionFrame frameParent, bool childValue) {
        frameParent.Accumulator = frameParent.Combine switch {
            ConditionCombine.Any => frameParent.Accumulator || childValue,
            ConditionCombine.All => frameParent.Accumulator && childValue,
            _ => childValue,
        };
    }

    internal bool EvaluateSingleCondition(string condition, HookInput input) {
        if (TryParseToolPattern(condition, out var toolName, out var pattern)) {
            return EvaluateToolPattern(toolName, pattern, input);
        }

        if (condition.StartsWith("event:", StringComparison.OrdinalIgnoreCase)) {
            var eventName = condition[6..].Trim();
            return input.Event.ToEventName().Equals(eventName, StringComparison.OrdinalIgnoreCase);
        }

        if (condition.StartsWith("matcher:", StringComparison.OrdinalIgnoreCase)) {
            var matcherPattern = condition[8..].Trim();
            return MatchesPattern(input.Matcher ?? "", matcherPattern);
        }

        if (condition.StartsWith("input.", StringComparison.OrdinalIgnoreCase)) {
            return EvaluateInputCondition(condition[6..], input);
        }

        return string.Equals(input.ToolName?.Value, condition, StringComparison.OrdinalIgnoreCase);
    }

    internal bool TryParseToolPattern(string condition, out string toolName, out string? pattern) {
        toolName = condition;
        pattern = null;

        var match = Regex.Match(condition, @"^(\w+)\s*\((.*)\)$");
        if (!match.Success) return false;

        toolName = match.Groups[1].Value;
        pattern = match.Groups[2].Value.Trim();
        return true;
    }

    internal bool EvaluateToolPattern(string toolName, string? pattern, HookInput input) {
        if (!string.Equals(input.ToolName?.Value, toolName, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (string.IsNullOrEmpty(pattern) || pattern == "*") {
            return true;
        }

        if (!input.Payload.TryGetValue("input", out var inputElement) ||
            inputElement.ValueKind != JsonValueKind.Object) {
            return false;
        }

        if (inputElement.TryGetProperty(InputFieldNames.Command, out var cmdElement) &&
            cmdElement.ValueKind == JsonValueKind.String) {
            var command = cmdElement.GetString() ?? "";
            if (MatchesPattern(command, pattern))
                return true;
        }

        foreach (var property in inputElement.EnumerateObject()) {
            var value = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? ""
                : property.Value.GetRawText();
            if (MatchesPattern(value, pattern)) {
                return true;
            }
        }

        return false;
    }

    internal bool EvaluateInputCondition(string condition, HookInput input) {
        var colonIndex = condition.IndexOf(':');
        if (colonIndex < 0) return false;

        var key = condition[..colonIndex].Trim();
        var valuePattern = condition[(colonIndex + 1)..].Trim();

        if (!input.Payload.TryGetValue("input", out var inputElement) ||
            inputElement.ValueKind != JsonValueKind.Object) {
            return false;
        }

        var value = GetNestedValue(inputElement, key);
        return MatchesPattern(value ?? "", valuePattern);
    }

    internal string? GetNestedValue(JsonElement element, string path) {
        var parts = path.Split('.');
        var current = element;

        foreach (var part in parts) {
            if (current.ValueKind == JsonValueKind.Object &&
                current.TryGetProperty(part, out var next)) {
                current = next;
            } else {
                return null;
            }
        }

        return current.ValueKind switch {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            _ => current.GetRawText()
        };
    }

    internal bool MatchesPattern(string value, string pattern) {
        if (pattern == value) return true;
        if (pattern == "*") return true;

        if (pattern.EndsWith('*') && !pattern.StartsWith('*')) {
            var prefix = pattern[..^1];
            return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        if (pattern.StartsWith('*') && !pattern.EndsWith('*')) {
            var suffix = pattern[1..];
            return value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        if (pattern.StartsWith('*') && pattern.EndsWith('*')) {
            var substring = pattern[1..^1];
            return value.Contains(substring, StringComparison.OrdinalIgnoreCase);
        }

        if (pattern.Contains("^") || pattern.Contains("$") || pattern.Contains(".*")) {
            try {
                var regex = GetOrAddRegex(ref ConditionPatternCache, pattern);
                return regex.IsMatch(value);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "评估正则模式 {Pattern} 失败", pattern);
            }
        }

        return value.Equals(pattern, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// 条件求值异常 — 在钩子条件表达式求值过程中发生错误时抛出
/// </summary>
public partial class ConditionEvaluationException : WorkflowException {
    /// <summary>
    /// 构造函数 — 使用指定错误消息初始化
    /// </summary>
    /// <param name="message">错误消息</param>
    public ConditionEvaluationException(string message)
        : base(message, errorCode: global::JoinCode.Abstractions.Exceptions.ErrorCode.WorkflowConditionEvaluation.ToValue(), category: ErrorCategory.Workflow) { }

    /// <summary>
    /// 构造函数 — 使用指定错误消息与内部异常初始化
    /// </summary>
    /// <param name="message">错误消息</param>
    /// <param name="innerException">内部异常</param>
    public ConditionEvaluationException(string message, Exception innerException)
        : base(message, innerException, errorCode: global::JoinCode.Abstractions.Exceptions.ErrorCode.WorkflowConditionEvaluation.ToValue(), category: ErrorCategory.Workflow) { }

    /// <summary>
    /// 触发异常的条件表达式
    /// </summary>
    public string? Condition { get; init; }

    /// <summary>
    /// 触发异常时的输入事件名称
    /// </summary>
    public string? InputEvent { get; init; }
}