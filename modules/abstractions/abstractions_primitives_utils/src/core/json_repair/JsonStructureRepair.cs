namespace JoinCode.Abstractions.Utils;

/// <summary>按职责从 JsonRepairPipeline.cs 提取。</summary>
internal static class JsonStructureRepair {
    /// <summary>
    /// 激进修复 PowerShell 剥引号后的单键对象 — 值中含 {} 时 FixUnquotedValues 会截断
    /// <para>检测: {key:value} 无双引号、单键(key 不含逗号)</para>
    /// <para>策略: 第一个 : 前为 key,最后一个 } 前为 value,整体加引号</para>
    /// <para>返回 null 表示不适用(多键对象或已有引号)</para>
    /// </summary>
    internal static string? RepairShellStrippedSingleKey(string json, List<string> hints) {
        if (json.Length < 4 || json[0] != '{' || json[^1] != '}')
            return null;
        if (!json.Contains(':') || json.Contains('"'))
            return null;

        var colonIdx = json.IndexOf(':');
        if (colonIdx <= 1)
            return null;

        var keySpan = json.AsSpan(1, colonIdx - 1).Trim();
        if (keySpan.Length == 0 || keySpan.Contains(','))
            return null;

        var valueSpan = json.AsSpan(colonIdx + 1, json.Length - colonIdx - 2).Trim();
        if (valueSpan.Length == 0)
            return null;

        var sb = new StringBuilder(json.Length + 8);
        sb.Append('"');
        sb.Append(keySpan);
        sb.Append("\":\"");
        for (var i = 0; i < valueSpan.Length; i++) {
            if (valueSpan[i] == '\\')
                sb.Append("\\\\");
            else if (valueSpan[i] == '"')
                sb.Append("\\\"");
            else
                sb.Append(valueSpan[i]);
        }
        sb.Append('"');

        hints.Add($"shell-stripped single-key repair (key={keySpan.ToString()})");
        return string.Concat("{", sb.ToString(), "}");
    }
    internal static string RemoveTrailingCommas(string json, List<string> hints) {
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

            if (json[i] == ',') {
                var j = i + 1;
                while (j < json.Length && char.IsWhiteSpace(json[j])) j++;

                if (j < json.Length && (json[j] == '}' || json[j] == ']')) {
                    changed = true;
                    i++;
                    continue;
                }
            }

            result.Append(json[i]);
            i++;
        }

        if (changed)
            hints.Add("removed trailing comma(s)");

        return result.ToString();
    }
    internal static string StripTrailingSemicolon(string json) {
        var trimmed = json.AsSpan().Trim();
        if (trimmed.Length > 0 && trimmed[trimmed.Length - 1] == ';') {
            var end = json.Length;
            while (end > 0 && char.IsWhiteSpace(json[end - 1])) end--;
            if (end > 0 && json[end - 1] == ';')
                return json[..(end - 1)];
        }

        return json;
    }
    /// <summary>
    /// 去除 JSON 外层多余引号（单引号或双引号）— Shell 转义常见问题
    /// <para>如 '"{"key":"value"}"' → '{"key":"value"}'</para>
    /// <para>幂等：如果去除后不是合法 JSON 开头，保留原始引号</para>
    /// </summary>
    internal static string StripOuterQuotes(string json) {
        if (json.Length < 2)
            return json;

        var first = json[0];
        var last = json[^1];
        if ((first == '"' && last == '"') || (first == '\'' && last == '\'')) {
            var inner = json[1..^1];
            if (inner.Length > 0 && (inner[0] == '{' || inner[0] == '['))
                return inner;
        }

        return json;
    }
    internal static string RepairTruncatedJson(string json, List<string> hints) {
        var sb = new StringBuilder(json.Length + 16);
        var stack = new Stack<char>();
        var inString = ScanTruncatedBody(json, sb, stack);

        var modified = inString || stack.Count > 0 || sb.Length != json.Length;

        if (inString) {
            sb.Append('"');
            hints.Add("closed truncated string");
        }

        while (stack.Count > 0) {
            var opener = stack.Pop();
            var closer = opener == '{' ? '}' : ']';

            var len = sb.Length;
            while (len > 0 && char.IsWhiteSpace(sb[len - 1])) len--;
            if (len > 0 && sb[len - 1] == ',')
                sb.Length = len - 1;

            sb.Append(closer);
            modified = true;
        }

        if (!modified)
            return json;

        if (sb.Length > json.Length)
            hints.Add("closed truncated JSON structure");

        return sb.ToString();
    }

    private static bool ScanTruncatedBody(string json, StringBuilder sb, Stack<char> stack) {
        var inString = false;
        var escape = false;

        for (var i = 0; i < json.Length; i++) {
            var c = json[i];

            if (escape) {
                sb.Append(c);
                escape = false;
                continue;
            }

            if (c == '\\' && inString) {
                sb.Append(c);
                escape = true;
                continue;
            }

            if (c == '"') {
                inString = !inString;
                sb.Append(c);
                continue;
            }

            if (inString) {
                sb.Append(c);
                continue;
            }

            if (c is '{' or '[') {
                stack.Push(c);
                sb.Append(c);
                continue;
            }

            if (c is '}' or ']') {
                if (stack.Count > 0)
                    stack.Pop();
                sb.Append(c);
                continue;
            }

            sb.Append(c);
        }

        return inString;
    }
}
