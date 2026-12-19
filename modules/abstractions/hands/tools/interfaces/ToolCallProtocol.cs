namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 单次工具调用的重试覆盖（DSG066 工具调用协议 v1）— 来自 AI 参数里的控制键，只影响本次调用。
/// </summary>
/// <param name="Disabled"><c>_retry="none"</c>：本次禁止托管自动重试（瞬态失败直接终态）。</param>
/// <param name="MaxAttempts"><c>_retry_max_attempts=N</c>：本次尝试次数上限（含首次，已 clamp 到合法区间）。</param>
public sealed record ToolRetryOverride(bool Disabled = false, int? MaxAttempts = null) {
    /// <summary>未携带任何覆盖（默认）。</summary>
    public static readonly ToolRetryOverride Default = new();

    /// <summary>是否未携带覆盖。</summary>
    public bool IsDefault => !Disabled && MaxAttempts is null;

    /// <summary>折算成「最大尝试次数」的覆盖值：禁用重试等价于上限 1；未指定上限返回 null（沿用工具参数）。</summary>
    public int? EffectiveMaxAttempts => Disabled ? 1 : MaxAttempts;
}

/// <summary>工具调用协议解析状态。</summary>
public enum ToolCallProtocolStatus {
    /// <summary>合法（或没有控制键）。</summary>
    Ok,

    /// <summary>出现未知的 <c>_</c> 前缀控制键。</summary>
    UnknownControlKey,

    /// <summary>控制键取值非法（格式错误或越界）。</summary>
    InvalidControlValue
}

/// <summary>协议解析结果 — 干净参数、重试覆盖或协议错误。</summary>
/// <param name="Status">解析状态。</param>
/// <param name="Arguments">剥离全部控制键后的参数；协议失败时为空字典。</param>
/// <param name="Retry">本次调用的重试覆盖。</param>
/// <param name="ErrorCode">协议失败时的结构化错误码（SV002/SV003/SV004）。</param>
/// <param name="ErrorMessage">协议失败时给 AI 的纠错文案。</param>
public sealed record ToolCallProtocolResult(
    ToolCallProtocolStatus Status,
    Dictionary<string, JsonElement> Arguments,
    ToolRetryOverride Retry,
    ToolErrorCode? ErrorCode = null,
    string? ErrorMessage = null) {
    /// <summary>解析是否成功。</summary>
    public bool IsOk => Status == ToolCallProtocolStatus.Ok;
}

/// <summary>
/// 工具调用协议 v1（DSG066 §13）— AI 与所有工具之间唯一的「入参控制面」契约。
/// <para>
/// 任何以 <c>_</c> 开头的参数都是协议控制键：由装饰层（QueryEngine 入口）校验并剥离，**绝不传给工具本体**。
/// 当前控制键：<c>_retry</c>（<c>auto|none</c>）、<c>_retry_max_attempts</c>（<c>1..MaxOverrideAttempts</c>）。
/// </para>
/// <para>
/// 存在理由：工具各自「自说自话」时，AI 无法知道能否关闭重试 / 提高本次重试上限；把控制面收敛到一份协议 +
/// 一个装饰层执行点，新增工具不需要重复实现，门禁与测试只需断言这一处。
/// </para>
/// </summary>
public static class ToolCallProtocol {
    /// <summary>控制键：本次托管重试开关。<c>auto</c>（默认，遵循工具声明）或 <c>none</c>。</summary>
    public const string RetryKey = "_retry";

    /// <summary>控制键：本次尝试次数上限（含首次）。</summary>
    public const string RetryMaxAttemptsKey = "_retry_max_attempts";

    /// <summary><c>_retry</c> 取值：关闭本次自动重试。</summary>
    public const string RetryNone = "none";

    /// <summary><c>_retry</c> 取值：按工具声明自动重试（默认）。</summary>
    public const string RetryAuto = "auto";

    private const string ControlPrefix = "_";

    /// <summary>本次调用允许设置的最大尝试上限 — 防滥用把单任务拖进无限重试。</summary>
    public static int MaxOverrideAttempts => Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxOverrideAttempts"));

    /// <summary>给 AI 的控制键速查（错误消息 / 帮助 / 描述共用同一份措辞）。</summary>
    public static string ControlKeysHint =>
        $"{RetryKey}（\"{RetryNone}\" 关闭本次自动重试 | \"{RetryAuto}\" 默认跟随工具声明）；"
        + $"{RetryMaxAttemptsKey}（1~{MaxOverrideAttempts} 的整数，默认取工具参数 {FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxAttempts")}，1 等价不重试）";

    /// <summary>
    /// 解析并剥离控制键。
    /// </summary>
    /// <param name="arguments">AI 传入的原始参数（可空）。</param>
    /// <returns>解析结果：合法时 <see cref="ToolCallProtocolResult.Arguments"/> 可直接交给工具本体。</returns>
    public static ToolCallProtocolResult Parse(IReadOnlyDictionary<string, JsonElement>? arguments) {
        var source = arguments ?? EmptyArguments;
        var hasControl = false;
        foreach (var key in source.Keys) {
            if (!key.StartsWith(ControlPrefix, StringComparison.Ordinal)) continue;
            hasControl = true;
            break;
        }
        if (!hasControl)
            return new ToolCallProtocolResult(ToolCallProtocolStatus.Ok, CopyOf(source), ToolRetryOverride.Default);

        return ParseWithControlKeys(source);
    }

    private static ToolCallProtocolResult ParseWithControlKeys(IReadOnlyDictionary<string, JsonElement> source) {
        // 1) 未知控制键优先报错（先教 AI 协议有哪些键）
        foreach (var key in source.Keys) {
            if (!key.StartsWith(ControlPrefix, StringComparison.Ordinal)) continue;
            if (key is RetryKey or RetryMaxAttemptsKey) continue;
            return UnknownControl(key);
        }

        var disabled = false;
        if (source.TryGetValue(RetryKey, out var retryValue)) {
            var mode = ParseRetryMode(retryValue);
            if (mode is null) return InvalidRetry(retryValue);
            disabled = mode == RetryNone;
        }

        int? maxAttempts = null;
        if (source.TryGetValue(RetryMaxAttemptsKey, out var maxValue)) {
            var parsed = ParseMaxAttempts(maxValue);
            if (parsed is null) return InvalidMaxAttempts(maxValue);
            maxAttempts = parsed;
        }

        var clean = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var pair in source) {
            if (!pair.Key.StartsWith(ControlPrefix, StringComparison.Ordinal))
                clean[pair.Key] = pair.Value;
        }
        // _retry=none 与较大上限同时出现时以「关闭」为准，快照里 max=1。
        if (disabled && maxAttempts is > 1)
            maxAttempts = 1;
        return new ToolCallProtocolResult(
            ToolCallProtocolStatus.Ok, clean, new ToolRetryOverride(disabled, maxAttempts));
    }

    private static ToolCallProtocolResult UnknownControl(string key) => new(
        ToolCallProtocolStatus.UnknownControlKey, new Dictionary<string, JsonElement>(StringComparer.Ordinal),
        ToolRetryOverride.Default, ToolErrorCode.SchemaValidationUnknownField,
        $"未知控制参数 {key}（所有以 _ 开头的参数都是协议控制键，不会传给工具）。可用控制键：{ControlKeysHint}。");

    private static ToolCallProtocolResult InvalidRetry(JsonElement value) => new(
        ToolCallProtocolStatus.InvalidControlValue, new Dictionary<string, JsonElement>(StringComparer.Ordinal),
        ToolRetryOverride.Default, ToolErrorCode.SchemaValidationFormatError,
        $"控制参数 {RetryKey} 取值非法：应为 \"{RetryAuto}\" 或 \"{RetryNone}\"（收到 {Describe(value)}）。可用控制键：{ControlKeysHint}。");

    private static ToolCallProtocolResult InvalidMaxAttempts(JsonElement value) => new(
        ToolCallProtocolStatus.InvalidControlValue, new Dictionary<string, JsonElement>(StringComparer.Ordinal),
        ToolRetryOverride.Default, ToolErrorCode.SchemaValidationOutOfRange,
        $"控制参数 {RetryMaxAttemptsKey} 取值非法：应为 1~{MaxOverrideAttempts} 的整数（收到 {Describe(value)}）。可用控制键：{ControlKeysHint}。");

    private static string? ParseRetryMode(JsonElement value) {
        if (value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()?.Trim().ToLowerInvariant();
        return text is RetryNone or RetryAuto ? text : null;
    }

    private static int? ParseMaxAttempts(JsonElement value) {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)) return null;
        return number >= 1 && number <= MaxOverrideAttempts ? number : null;
    }

    private static string Describe(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? $"\"{value.GetString()}\"" : value.GetRawText();

    private static Dictionary<string, JsonElement> CopyOf(IReadOnlyDictionary<string, JsonElement> source) =>
        source as Dictionary<string, JsonElement> ?? new Dictionary<string, JsonElement>(source, StringComparer.Ordinal);

    private static readonly Dictionary<string, JsonElement> EmptyArguments = new(StringComparer.Ordinal);
}