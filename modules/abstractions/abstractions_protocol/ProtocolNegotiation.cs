namespace JoinCode.Abstractions.Protocol;

/// <summary>协议版本协商结果 — Agreed 为最终采用的版本，Degraded 表示高版本请求已降级。</summary>
public sealed class ProtocolNegotiationResult {
    /// <summary>最终采用的协议版本。</summary>
    public ProtocolVersion Agreed { get; init; }

    /// <summary>是否发生降级（请求版本高于当前支持版本）。</summary>
    public bool Degraded { get; init; }

    /// <summary>降级提示文本（写 stderr，不污染 stdout JSON）。</summary>
    public string? Warning { get; init; }

    /// <summary>版本格式错误（非空时应当拒绝请求）。</summary>
    public string? Error { get; init; }
}

/// <summary>
/// 协议版本协商（P7）— 请求版本高于当前支持版本时降级到当前支持版本并给出警告；
/// 请求版本低于或等于当前版本时直接使用当前版本；非法版本号拒绝。
/// </summary>
public static class ProtocolNegotiation {
    /// <summary>对请求版本与支持版本做协商；requested 为空表示不指定版本。</summary>
    public static ProtocolNegotiationResult Negotiate(ProtocolVersion supported, string? requested) {
        if (string.IsNullOrWhiteSpace(requested))
            return new ProtocolNegotiationResult { Agreed = supported };
        if (!TryParseParts(requested.Trim(), out var askedParts))
            return new ProtocolNegotiationResult { Agreed = supported, Error = "--jcc-protocol-version 版本格式非法: " + requested };
        if (!TryParseParts(supported.Value, out var supportedParts))
            return new ProtocolNegotiationResult { Agreed = supported, Error = "协议版本配置非法: " + supported.Value };
        if (Compare(askedParts, supportedParts) > 0) {
            return new ProtocolNegotiationResult {
                Agreed = supported,
                Degraded = true,
                Warning = $"请求的协议版本 {requested} 高于当前支持 {supported}，已降级为 {supported}",
            };
        }
        return new ProtocolNegotiationResult { Agreed = supported };
    }

    private static bool TryParseParts(string text, out int[] parts) {
        parts = [];
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var raw = text.Split('.');
        if (raw.Length == 0 || raw.Length > 4)
            return false;
        var parsed = new int[raw.Length];
        for (var i = 0; i < raw.Length; i++) {
            if (raw[i].Length == 0 || !int.TryParse(raw[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
                return false;
            parsed[i] = number;
        }
        parts = parsed;
        return true;
    }

    private static int Compare(int[] left, int[] right) {
        var length = Math.Max(left.Length, right.Length);
        for (var i = 0; i < length; i++) {
            var a = i < left.Length ? left[i] : 0;
            var b = i < right.Length ? right[i] : 0;
            if (a != b)
                return a < b ? -1 : 1;
        }
        return 0;
    }
}
