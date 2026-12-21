namespace JoinCode.Abstractions.Configuration.Llm;

/// <summary>
/// 模型唯一标记 — 格式为 <c>provider/modelId</c>（首個 <c>/</c> 前为供应商标识，其后完整 model id，允许 model id 自身含 <c>/</c>）。
/// 模型身份只由该标记表达，裸字符串不得作为跨供应商身份使用（ADR 0237）。
/// </summary>
public readonly record struct ModelMarker {
    /// <summary>获取供应商标识。</summary>
    public string Provider { get; }

    /// <summary>获取该供应商下的模型标识。</summary>
    public string ModelId { get; }

    /// <summary>获取规范标记文本（<c>provider/modelId</c>）。</summary>
    public string Value => $"{Provider}/{ModelId}";

    private ModelMarker(string provider, string modelId) {
        Provider = provider;
        ModelId = modelId;
    }

    /// <summary>
    /// 创建并校验模型唯一标记；供应商或模型标识为空、包含空白/控制字符、供应商含 <c>/</c> 时抛出异常。
    /// </summary>
    /// <param name="provider">供应商标识。</param>
    /// <param name="modelId">模型标识。</param>
    /// <returns>规范模型标记。</returns>
    public static ModelMarker Create(string provider, string modelId) {
        if (!TryCreate(provider, modelId, out var marker))
            throw new ArgumentException($"非法模型标记: provider='{provider}', modelId='{modelId}'。供应商不能为空或含 '/'，二者均不能包含空白或控制字符。");
        return marker;
    }

    /// <summary>尝试创建并校验模型唯一标记。</summary>
    /// <param name="provider">供应商标识。</param>
    /// <param name="modelId">模型标识。</param>
    /// <param name="marker">成功时的规范标记。</param>
    /// <returns>标记合法时返回 <see langword="true"/>。</returns>
    public static bool TryCreate(string? provider, string? modelId, out ModelMarker marker) {
        marker = default;
        var normalizedProvider = Normalize(provider);
        var normalizedModel = Normalize(modelId);
        if (normalizedProvider.Length == 0 || normalizedProvider.Contains('/', StringComparison.Ordinal))
            return false;
        if (normalizedModel.Length == 0)
            return false;

        marker = new ModelMarker(normalizedProvider, normalizedModel);
        return true;
    }

    /// <summary>解析规范标记文本 <c>provider/modelId</c>。</summary>
    /// <param name="value">完整标记文本。</param>
    /// <param name="marker">成功时的规范标记。</param>
    /// <returns>解析并校验通过时返回 <see langword="true"/>。</returns>
    public static bool TryParse(string? value, out ModelMarker marker) {
        marker = default;
        var normalized = Normalize(value);
        var slash = normalized.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == normalized.Length - 1)
            return false;
        return TryCreate(normalized[..slash], normalized[(slash + 1)..], out marker);
    }

    /// <summary>返回规范标记文本。</summary>
    /// <returns><c>provider/modelId</c>。</returns>
    public override string ToString() => Value;

    private static string Normalize(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var trimmed = value.Trim();
        foreach (var ch in trimmed) {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
                return string.Empty;
        }
        return trimmed;
    }
}