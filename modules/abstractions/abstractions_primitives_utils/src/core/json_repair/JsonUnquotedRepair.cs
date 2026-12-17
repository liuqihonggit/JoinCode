namespace JoinCode.Abstractions.Utils;

/// <summary>按职责从 JsonRepairPipeline.cs 提取。</summary>
internal static class JsonUnquotedRepair {
    internal static string FixUnquotedKeys(string json, List<string> hints) {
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

            if (json[i] != '{' && json[i] != ',') {
                result.Append(json[i]);
                i++;
                continue;
            }

            result.Append(json[i]);
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) { result.Append(json[i]); i++; }

            if (i < json.Length && json[i] == '"')
                continue;

            if (i < json.Length && (char.IsLetter(json[i]) || json[i] == '_')) {
                var keyStart = i;
                while (i < json.Length && (char.IsLetterOrDigit(json[i]) || json[i] == '_')) i++;

                var j = i;
                while (j < json.Length && char.IsWhiteSpace(json[j])) j++;

                if (j >= json.Length || json[j] != ':') {
                    result.Append(json.AsSpan(keyStart, i - keyStart));
                } else {
                    result.Append('"');
                    result.Append(json.AsSpan(keyStart, i - keyStart));
                    result.Append('"');
                    changed = true;
                }
                continue;
            }

            continue;
        }

        if (changed)
            hints.Add("added quotes to unquoted key(s)");

        return result.ToString();
    }
    /// <summary>
    /// 给无引号的 JSON string value 加引号 — :value, → :"value",  :value} → :"value"}
    /// <para>跳过数字、true/false/null、嵌套对象{}和数组[]、已加引号的字符串</para>
    /// <para>字符级遍历，正确跳过字符串内的冒号，不会误处理字符串内的 :value, 模式</para>
    /// </summary>
    /// <summary>
    /// 将 json[start..end] 加双引号后追加到 sb,裸反斜杠转义为 \\ (JSON 合法)
    /// <para>纯计算:给定 (sb, s, start, end) → 加引号 + 转义,无副作用除 sb 追加</para>
    /// </summary>
    internal static void AppendQuotedValue(StringBuilder sb, string s, int start, int end) {
        sb.Append('"');
        var span = s.AsSpan(start, end - start);
        for (var k = 0; k < span.Length; k++) {
            if (span[k] == '\\')
                sb.Append("\\\\");
            else
                sb.Append(span[k]);
        }
        sb.Append('"');
    }
    /// <summary>
    /// 判断冒号后 value 起点字符是否需要加引号。
    /// <para>返回 false: 已是引号字符串/结构体/数字/true|false|null 字面量(无需加引号)</para>
    /// <para>返回 true: 裸词,需要加引号</para>
    /// <para>纯计算:给定 (c, json, i) → bool</para>
    /// </summary>
    internal static bool ShouldQuoteValueStart(char c, string json, int i) {
        if (c == '"' || c == '\'' || c == '{' || c == '[') return false;
        if (char.IsDigit(c) || c == '-' || c == '+') return false;
        if (IsLiteralAt(json, i, "true") || IsLiteralAt(json, i, "false") || IsLiteralAt(json, i, "null"))
            return false;
        return true;
    }
    internal static string FixUnquotedValues(string json, List<string> hints) {
        var changed = false;
        var result = new StringBuilder(json.Length);
        var i = 0;

        while (i < json.Length) {
            if (json[i] == '"') {
                AppendDoubleQuotedSegment(json, ref i, result);
                continue;
            }
            if (json[i] == '\'') {
                AppendSingleQuotedSegment(json, ref i, result);
                continue;
            }
            if (json[i] != ':') {
                result.Append(json[i]);
                i++;
                continue;
            }

            result.Append(json[i]);
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) { result.Append(json[i]); i++; }
            if (i >= json.Length) continue;
            if (!ShouldQuoteValueStart(json[i], json, i)) continue;
            if (TryAppendQuotedValue(json, ref i, result)) changed = true;
        }

        if (changed)
            hints.Add("added quotes to unquoted value(s)");
        return result.ToString();
    }

    private static void AppendDoubleQuotedSegment(string json, ref int i, StringBuilder result) {
        var start = i;
        i++;
        while (i < json.Length) {
            if (json[i] == '\\' && i + 1 < json.Length) { i += 2; continue; }
            if (json[i] == '"') { i++; break; }
            i++;
        }
        result.Append(json.AsSpan(start, i - start));
    }

    private static void AppendSingleQuotedSegment(string json, ref int i, StringBuilder result) {
        var start = i;
        i++;
        while (i < json.Length && json[i] != '\'') i++;
        if (i < json.Length) i++;
        result.Append(json.AsSpan(start, i - start));
    }

    private static bool TryAppendQuotedValue(string json, ref int i, StringBuilder result) {
        var valueStart = i;
        // 保守收集: 到空格/逗号/}/] 停(值不含空格的快速路径)
        while (i < json.Length && json[i] != ',' && json[i] != '}' && json[i] != ']' && !char.IsWhiteSpace(json[i]))
            i++;

        if (i > valueStart) {
            var j = i;
            while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
            if (j < json.Length && (json[j] == ',' || json[j] == '}' || json[j] == ']')) {
                AppendQuotedValue(result, json, valueStart, i);
                return true;
            }
        }

        // 保守收集失败(值含空格,如 PowerShell 套引号后的 {prompt:echo hello})
        // → 激进收集: 允许空格,到 ,/}/]/{/[ 停,整体加引号
        i = valueStart;
        while (i < json.Length && json[i] != ',' && json[i] != '}' && json[i] != ']' && json[i] != '{' && json[i] != '[')
            i++;

        // 去掉尾部空白(避免 "echo hello " 带尾部空格在引号内)
        var valueEnd = i;
        while (valueEnd > valueStart && char.IsWhiteSpace(json[valueEnd - 1])) valueEnd--;

        if (valueEnd > valueStart) {
            AppendQuotedValue(result, json, valueStart, valueEnd);
            // 尾部空白在引号外原样输出
            for (var k = valueEnd; k < i; k++)
                result.Append(json[k]);
            return true;
        }

        // 激进收集也失败(值为空或首字符即分隔符),原样输出
        result.Append(json.AsSpan(valueStart, i - valueStart));
        return false;
    }

    /// <summary>
    /// 检查字符串指定位置是否匹配某个字面量（true/false/null），且后面是单词边界
    /// </summary>
    internal static bool IsLiteralAt(string s, int index, string literal) {
        if (index + literal.Length > s.Length) return false;
        for (var k = 0; k < literal.Length; k++) {
            if (char.ToLowerInvariant(s[index + k]) != literal[k]) return false;
        }
        if (index + literal.Length < s.Length) {
            var next = s[index + literal.Length];
            if (char.IsLetterOrDigit(next) || next == '_') return false;
        }
        return true;
    }
}
