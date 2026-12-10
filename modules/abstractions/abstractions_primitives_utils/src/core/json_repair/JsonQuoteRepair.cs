namespace JoinCode.Abstractions.Utils;

/// <summary>按职责从 JsonRepairPipeline.cs 提取。</summary>
internal static class JsonQuoteRepair {
    /// <summary>
    /// 修复裸换行符和制表符 — Shell 转义常见问题
    /// <para>PowerShell 双引号字符串中 \n 被解释为实际换行符 → 替换回 \n 转义序列</para>
    /// <para>实际换行符在 JSON 字符串值中是非法的，必须替换为 \n 转义序列</para>
    /// <para>幂等：已转义的 \\n 不受影响（它是两个字符 \ 和 n，不是裸换行符）</para>
    /// </summary>
    internal static string FixRawNewlines(string json, List<string> hints) {
        var span = json.AsSpan();
        var crlfCount = 0;
        var crCount = 0;
        var lfCount = 0;
        var tabCount = 0;
        for (var i = 0; i < span.Length; i++) {
            var c = span[i];
            if (c == '\r') {
                if (i + 1 < span.Length && span[i + 1] == '\n') { crlfCount++; i++; }
                else crCount++;
            } else if (c == '\n') {
                lfCount++;
            } else if (c == '\t') {
                tabCount++;
            }
        }
        if (crlfCount == 0 && crCount == 0 && lfCount == 0 && tabCount == 0)
            return json;

        var len = span.Length + crCount + lfCount + tabCount;
        string result;
        if (len <= 512) {
            Span<char> buf = stackalloc char[len];
            WriteFixedNewlines(buf, span);
            result = new string(buf);
        } else {
            var heapBuf = new char[len];
            WriteFixedNewlines(heapBuf, span);
            result = new string(heapBuf);
        }
        hints.Add("replaced raw newline/tab with escape sequences");
        return result;

        static void WriteFixedNewlines(Span<char> buf, ReadOnlySpan<char> src) {
            var j = 0;
            var i = 0;
            while (i < src.Length) {
                var c = src[i];
                if (c == '\r') {
                    if (i + 1 < src.Length && src[i + 1] == '\n') i += 2;
                    else i++;
                    buf[j++] = '\\'; buf[j++] = 'n';
                } else if (c == '\n') {
                    i++;
                    buf[j++] = '\\'; buf[j++] = 'n';
                } else if (c == '\t') {
                    i++;
                    buf[j++] = '\\'; buf[j++] = 't';
                } else {
                    buf[j++] = c;
                    i++;
                }
            }
        }
    }
    internal static string FixSingleQuotedStrings(string json, List<string> hints) {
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

            if (json[i] == '\'') {
                var contentStart = i + 1;
                var contentEnd = contentStart;
                while (contentEnd < json.Length && json[contentEnd] != '\'') contentEnd++;

                if (contentEnd < json.Length) {
                    result.Append('"');
                    result.Append(json.AsSpan(contentStart, contentEnd - contentStart));
                    result.Append('"');
                    changed = true;
                    i = contentEnd + 1;
                    continue;
                }
            }

            result.Append(json[i]);
            i++;
        }

        if (changed)
            hints.Add("converted single-quoted string(s) to double quotes");

        return result.ToString();
    }
    /// <summary>
    /// 修复十六进制数字（0xFF → 255）与前导零数字（0123 → 123）。
    /// 字符串内容不受影响；对已是合法 JSON 的输入不产生任何改动。
    /// </summary>
    /// <summary>
    /// 修复 JSON 字符串中的非法转义序列和裸控制字符。
    /// 1. \' → ' （标准 JSON 字符串内不需要转义单引号，System.Text.Json 会拒绝）
    /// 2. 裸控制字符（0x00-0x1F）→ 对应 \n \t \r 等转义序列
    /// 3. 无效反斜杠转义（如 \p \w \R）→ 双写反斜杠（\\p \\w \\R），处理 Windows 路径
    /// </summary>
    internal static string FixEscapeSequences(string json, List<string> hints) {
        var changed = false;
        var result = new StringBuilder(json.Length);
        var i = 0;

        while (i < json.Length) {
            if (json[i] != '"') {
                result.Append(json[i]);
                i++;
                continue;
            }

            var start = i;
            i++;
            while (i < json.Length) {
                if (json[i] == '\\' && i + 1 < json.Length) {
                    var next = json[i + 1];
                    if (next == '\'') {
                        result.Append(json.AsSpan(start, i - start));
                        result.Append('\'');
                        changed = true;
                        i += 2;
                        start = i;
                        continue;
                    }

                    if (next is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't' or 'u')) {
                        result.Append(json.AsSpan(start, i - start));
                        result.Append("\\\\");
                        changed = true;
                        i++;
                        start = i;
                        continue;
                    }

                    i += 2;
                    continue;
                }

                if (json[i] == '"') { i++; break; }

                if (json[i] < 0x20) {
                    result.Append(json.AsSpan(start, i - start));
                    result.Append(json[i] switch {
                        '\n' => "\\n",
                        '\r' => "\\r",
                        '\t' => "\\t",
                        '\b' => "\\b",
                        '\f' => "\\f",
                        _ => $"\\u{((int)json[i]):x4}"
                    });
                    changed = true;
                    i++;
                    start = i;
                    continue;
                }

                i++;
            }

            result.Append(json.AsSpan(start, i - start));
            continue;
        }

        if (changed)
            hints.Add("fixed escape sequence(s)/control character(s)");

        return result.ToString();
    }
}
