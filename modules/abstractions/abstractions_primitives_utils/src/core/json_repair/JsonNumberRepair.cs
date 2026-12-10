namespace JoinCode.Abstractions.Utils;

/// <summary>按职责从 JsonRepairPipeline.cs 提取。</summary>
internal static class JsonNumberRepair {
    /// <summary>
    /// 修复 JSON 中的 Infinity / -Infinity / NaN 字面量。
    /// 标准 JSON 不支持这些值，System.Text.Json 默认拒绝。
    /// 策略：将裸字面量转为字符串（如 Infinity → "Infinity"），
    /// 由 JsonLenientCoercer 在类型转换层进一步处理。
    /// </summary>
    internal static string FixNamedFloatingPointLiterals(string json, List<string> hints) {
        var changed = false;
        var literals = new List<string>();
        var result = new StringBuilder(json.Length);
        var i = 0;

        while (i < json.Length) {
            if (json[i] == '"') {
                var start = i;
                i++;
                while (i < json.Length) {
                    if (json[i] == '\\' && i + 1 < json.Length) { i += 2; continue; }
                    if (json[i] == '"') { i++; break; }
                    i++;
                }
                result.Append(json.AsSpan(start, i - start));
                continue;
            }

            if (i + 7 < json.Length && json.AsSpan(i, 8) is "Infinity") {
                var before = i > 0 ? json[i - 1] : '\0';
                var afterIdx = i + 8;
                var after = afterIdx < json.Length ? json[afterIdx] : '\0';
                if (!IsAlphaNumeric(before) && !IsAlphaNumeric(after)) {
                    result.Append("\"Infinity\"");
                    changed = true;
                    literals.Add("Infinity");
                    i += 8;
                    continue;
                }
            }

            if (i + 8 < json.Length && json.AsSpan(i, 9) is "-Infinity") {
                var before = i > 0 ? json[i - 1] : '\0';
                var afterIdx = i + 9;
                var after = afterIdx < json.Length ? json[afterIdx] : '\0';
                if (!IsAlphaNumeric(before) && !IsAlphaNumeric(after)) {
                    result.Append("\"-Infinity\"");
                    changed = true;
                    literals.Add("-Infinity");
                    i += 9;
                    continue;
                }
            }

            if (i + 2 < json.Length && json.AsSpan(i, 3) is "NaN") {
                var before = i > 0 ? json[i - 1] : '\0';
                var afterIdx = i + 3;
                var after = afterIdx < json.Length ? json[afterIdx] : '\0';
                if (!IsAlphaNumeric(before) && !IsAlphaNumeric(after)) {
                    result.Append("\"NaN\"");
                    changed = true;
                    literals.Add("NaN");
                    i += 3;
                    continue;
                }
            }

            result.Append(json[i]);
            i++;
        }

        if (changed)
            hints.Add($"quoted named floating-point literal(s): {string.Join(", ", literals)}");

        return result.ToString();
    }
    internal static bool IsAlphaNumeric(char c) =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_';
    internal static string FixHexAndLeadingZeroNumbers(string json, List<string> hints) {
        var changed = false;
        var result = new StringBuilder(json.Length);
        var i = 0;

        while (i < json.Length) {
            if (json[i] == '"') {
                var start = i;
                i++;
                while (i < json.Length) {
                    if (json[i] == '\\' && i + 1 < json.Length) { i += 2; continue; }
                    if (json[i] == '"') { i++; break; }
                    i++;
                }
                result.Append(json.AsSpan(start, i - start));
                continue;
            }

            // 十六进制：0x / 0X 后跟十六进制数字（仅在数字 token 起点触发，避免 206 中的 0x 误匹配）
            if (json[i] == '0' && i + 1 < json.Length && (json[i + 1] == 'x' || json[i + 1] == 'X')
                && (i == 0 || !IsAlphaNumeric(json[i - 1]))) {
                var j = i + 2;
                var hexStart = j;
                while (j < json.Length && IsHexDigit(json[j])) j++;

                if (j > hexStart
                    && ulong.TryParse(json.AsSpan(hexStart, j - hexStart), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var hexVal)) {
                    result.Append(hexVal.ToString(CultureInfo.InvariantCulture));
                    changed = true;
                    i = j;
                    continue;
                }
            }

            // 前导零整数：0 紧跟数字（如 0123）→ 去前导零（保留至少一位）
            // 仅在数字 token 起点触发（前一个字符非字母数字），避免 206 中的 06 被误判为前导零
            if (json[i] == '0' && i + 1 < json.Length && json[i + 1] is >= '0' and <= '9'
                && (i == 0 || !IsAlphaNumeric(json[i - 1]))) {
                var j = i + 1;
                while (j < json.Length && json[j] is >= '0' and <= '9') j++;

                var k = i;
                while (k < j - 1 && json[k] == '0') k++;

                result.Append(json.AsSpan(k, j - k));
                changed = true;
                i = j;
                continue;
            }

            result.Append(json[i]);
            i++;
        }

        if (changed)
            hints.Add("converted hex/leading-zero number(s)");

        return result.ToString();
    }
    internal static bool IsHexDigit(char c) {
        return c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
    }
}
