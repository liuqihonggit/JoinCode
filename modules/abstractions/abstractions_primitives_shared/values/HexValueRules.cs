namespace JoinCode.Abstractions.Values;

/// <summary>
/// 十六进制字符串的共用归一化规则 — 只做纯格式校验与小写归一化，供值对象与确认码共用。
/// </summary>
internal static class HexValueRules {
    /// <summary>校验固定长度十六进制串并归一化为小写。</summary>
    internal static bool TryNormalizeExact(string value, int exactCount, out string normalized) {
        normalized = string.Empty;
        if (value.Length != exactCount) return false;
        return TryNormalizeCore(value, out normalized);
    }

    /// <summary>校验区间长度十六进制串并归一化为小写。</summary>
    internal static bool TryNormalizeRange(string value, int minCount, int maxCount, out string normalized) {
        normalized = string.Empty;
        if (value.Length < minCount || value.Length > maxCount) return false;
        return TryNormalizeCore(value, out normalized);
    }

    private static bool TryNormalizeCore(string value, out string normalized) {
        foreach (var c in value) {
            if (!Uri.IsHexDigit(c)) {
                normalized = string.Empty;
                return false;
            }
        }
        normalized = value.ToLowerInvariant();
        return true;
    }
}
