namespace JccProtocol.Generator;

/// <summary>YAML 子集解析错误 — Code 为 JCCP001（语法）或 JCCP007（anchor/alias）。</summary>
internal sealed class YamlParseException : Exception {
    public YamlParseException(string code, int line, string message) : base(message) {
        Code = code;
        Line = line;
    }

    public string Code { get; }
    public int Line { get; }
}

/// <summary>YAML 节点基类 — 保留源行号用于编译诊断定位。</summary>
internal abstract class YamlNode {
    protected YamlNode(int line) { Line = line; }

    public int Line { get; }
}

/// <summary>标量节点 — Quoted 区分带引号字符串与裸标量（JSON 发射时推断 bool/int）。</summary>
internal sealed class YamlScalar : YamlNode {
    public YamlScalar(int line, string text, bool quoted) : base(line) {
        Text = text;
        Quoted = quoted;
    }

    public string Text { get; }
    public bool Quoted { get; }

    public bool IsEmpty => !Quoted && Text.Length == 0;
}

/// <summary>序列节点。</summary>
internal sealed class YamlSequence : YamlNode {
    public YamlSequence(int line) : base(line) { }

    public List<YamlNode> Items { get; } = new List<YamlNode>();
}

/// <summary>映射节点 — 保持源文档字段顺序，读入与输出稳定可 diff。</summary>
internal sealed class YamlMapping : YamlNode {
    public YamlMapping(int line) : base(line) { }

    public List<KeyValuePair<string, YamlNode>> Entries { get; } = new List<KeyValuePair<string, YamlNode>>();
}

/// <summary>
/// 仅供 JCC 协议 YAML 使用的极简缩进式解析器（netstandard2.0 生成器内不能引用 YamlDotNet）。
/// <para>支持：块映射、块序列（含 <c>- key: v</c> 内联映射项）、流式 <c>[..]</c> / <c>{..}</c>、
/// 单双引号字符串、注释；显式拒绝 anchor / alias（JCCP007）。</para>
/// </summary>
internal sealed class YamlLiteParser {
    private readonly List<SourceLine> _lines = new List<SourceLine>();
    private int _index;

    public YamlNode Parse(string content) {
        BuildLines(content);
        if (_lines.Count == 0)
            throw new YamlParseException("JCCP001", 1, "jcc.yaml 为空文档");
        _index = 0;
        var first = _lines[0];
        var node = ParseBlock(first.Indent);
        if (_index < _lines.Count) {
            var extra = _lines[_index];
            throw new YamlParseException("JCCP001", extra.Number, "缩进不一致或存在多余内容: '" + extra.Content + "'");
        }
        return node;
    }

    private sealed class SourceLine {
        public int Number;
        public int Indent;
        public string Content = "";
    }

    private void BuildLines(string content) {
        var rawLines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < rawLines.Length; i++) {
            var raw = rawLines[i];
            var indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
                indent++;
            if (indent < raw.Length && raw[indent] == '\t')
                throw new YamlParseException("JCCP001", i + 1, "缩进禁止使用 Tab，只能空格");
            var text = StripComment(raw.Substring(indent)).TrimEnd();
            if (text.Length == 0)
                continue;
            if (text == "---")
                continue;
            _lines.Add(new SourceLine { Number = i + 1, Indent = indent, Content = text });
        }
    }

    private static string StripComment(string text) {
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            if (inDouble) {
                if (c == '\\') { i++; continue; }
                if (c == '"') inDouble = false;
                continue;
            }
            if (inSingle) {
                if (c == '\'') {
                    if (i + 1 < text.Length && text[i + 1] == '\'') { i++; continue; }
                    inSingle = false;
                }
                continue;
            }
            if (c == '"') { inDouble = true; continue; }
            if (c == '\'') { inSingle = true; continue; }
            if (c == '#' && (i == 0 || text[i - 1] == ' ' || text[i - 1] == '\t'))
                return text.Substring(0, i);
        }
        return text;
    }

    private static bool IsSequenceLine(string text) =>
        text == "-" || text.StartsWith("- ", StringComparison.Ordinal);

    private YamlNode ParseBlock(int indent) {
        if (_index >= _lines.Count)
            return new YamlScalar(_lines[_lines.Count - 1].Number, "", false);
        var line = _lines[_index];
        if (line.Indent < indent)
            return new YamlScalar(line.Number, "", false);
        if (IsSequenceLine(line.Content))
            return ParseSequence(line.Indent);
        return ParseMapping(line.Indent);
    }

    private YamlMapping ParseMapping(int indent) {
        var map = new YamlMapping(_lines[_index].Number);
        while (_index < _lines.Count) {
            var line = _lines[_index];
            if (line.Indent < indent)
                break;
            if (line.Indent > indent)
                throw new YamlParseException("JCCP001", line.Number, "映射缩进不一致: '" + line.Content + "'");
            if (IsSequenceLine(line.Content))
                break;
            ParseMappingEntry(map, line, indent);
        }
        return map;
    }

    private void ParseMappingEntry(YamlMapping map, SourceLine line, int indent) {
        string key;
        string rest;
        if (!TrySplitKeyValue(line.Content, out key, out rest))
            throw new YamlParseException("JCCP001", line.Number, "期望 'key: value' 形式: '" + line.Content + "'");
        key = UnquoteKey(key.Trim());
        if (key.Length == 0)
            throw new YamlParseException("JCCP001", line.Number, "映射 key 不能为空");
        _index++;
        YamlNode value;
        if (rest.Length == 0) {
            value = ParseNestedBlock(indent, line.Number);
        } else {
            value = ParseInlineValue(rest, line.Number);
        }
        map.Entries.Add(new KeyValuePair<string, YamlNode>(key, value));
    }

    private YamlNode ParseNestedBlock(int parentIndent, int parentLine) {
        if (_index < _lines.Count) {
            var next = _lines[_index];
            if (next.Indent > parentIndent)
                return ParseBlock(next.Indent);
            if (next.Indent == parentIndent && IsSequenceLine(next.Content))
                return ParseSequence(parentIndent);
        }
        return new YamlScalar(parentLine, "", false);
    }

    private YamlSequence ParseSequence(int indent) {
        var seq = new YamlSequence(_lines[_index].Number);
        while (_index < _lines.Count) {
            var line = _lines[_index];
            if (line.Indent != indent || !IsSequenceLine(line.Content)) {
                if (line.Indent > indent)
                    throw new YamlParseException("JCCP001", line.Number, "序列项缩进不一致: '" + line.Content + "'");
                break;
            }
            var rest = line.Content == "-" ? "" : line.Content.Substring(1).TrimStart();
            if (rest.Length == 0) {
                _index++;
                seq.Items.Add(ParseNestedBlock(indent, line.Number));
                continue;
            }
            if (rest[0] == '{' || rest[0] == '[') {
                _index++;
                seq.Items.Add(ParseFlowValue(rest, line.Number));
                continue;
            }
            if (rest[0] == '&' || rest[0] == '*')
                throw new YamlParseException("JCCP007", line.Number, "禁止使用 YAML anchor / alias: '" + rest + "'");
            if (rest[0] != '"' && rest[0] != '\'' && LooksLikeKeyValue(rest)) {
                var column = indent + line.Content.IndexOf(rest, StringComparison.Ordinal);
                _lines[_index] = new SourceLine { Number = line.Number, Indent = column, Content = rest };
                seq.Items.Add(ParseMapping(column));
                continue;
            }
            _index++;
            seq.Items.Add(ParseScalarToken(rest, line.Number));
        }
        return seq;
    }

    private YamlNode ParseInlineValue(string text, int line) {
        text = text.Trim();
        if (text.Length > 0 && (text[0] == '&' || text[0] == '*'))
            throw new YamlParseException("JCCP007", line, "禁止使用 YAML anchor / alias: '" + text + "'");
        if (text.Length > 0 && (text[0] == '{' || text[0] == '['))
            return ParseFlowValue(text, line);
        return ParseScalarToken(text, line);
    }

    private YamlNode ParseScalarToken(string text, int line) {
        text = text.Trim();
        if (text.Length == 0)
            return new YamlScalar(line, "", false);
        if (text[0] == '"' || text[0] == '\'') {
            int consumed;
            var decoded = DecodeQuoted(text, 0, out consumed);
            if (text.Substring(consumed).Trim().Length != 0)
                throw new YamlParseException("JCCP001", line, "引号字符串后存在多余内容: '" + text + "'");
            return new YamlScalar(line, decoded, true);
        }
        if (text[0] == '&' || text[0] == '*')
            throw new YamlParseException("JCCP007", line, "禁止使用 YAML anchor / alias: '" + text + "'");
        return new YamlScalar(line, text, false);
    }

    private static bool TrySplitKeyValue(string text, out string key, out string rest) {
        key = "";
        rest = "";
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            if (c == '"' || c == '\'') {
                var quote = c;
                i++;
                while (i < text.Length) {
                    if (quote == '"' && text[i] == '\\') { i += 2; continue; }
                    if (text[i] == quote) {
                        if (quote == '\'' && i + 1 < text.Length && text[i + 1] == '\'') { i += 2; continue; }
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == ':' && (i + 1 == text.Length || text[i + 1] == ' ' || text[i + 1] == '\t')) {
                key = text.Substring(0, i);
                rest = i + 1 < text.Length ? text.Substring(i + 1).Trim() : "";
                return true;
            }
        }
        return false;
    }

    private static bool LooksLikeKeyValue(string text) {
        string key;
        string rest;
        return TrySplitKeyValue(text, out key, out rest) && !string.IsNullOrWhiteSpace(key);
    }

    private static string UnquoteKey(string key) {
        if (key.Length >= 2 && ((key[0] == '"' && key[key.Length - 1] == '"') || (key[0] == '\'' && key[key.Length - 1] == '\''))) {
            int consumed;
            return DecodeQuoted(key, 0, out consumed);
        }
        return key;
    }

    private static string DecodeQuoted(string text, int start, out int consumed) {
        var quote = text[start];
        var sb = new StringBuilder();
        var i = start + 1;
        while (i < text.Length) {
            var c = text[i];
            if (quote == '\'') {
                if (c == '\'') {
                    if (i + 1 < text.Length && text[i + 1] == '\'') { sb.Append('\''); i += 2; continue; }
                    consumed = i + 1;
                    return sb.ToString();
                }
                sb.Append(c);
                i++;
                continue;
            }
            if (c == '\\' && i + 1 < text.Length) {
                var next = text[i + 1];
                switch (next) {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'u':
                        if (i + 5 < text.Length) {
                            int code;
                            if (int.TryParse(text.Substring(i + 2, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out code)) {
                                sb.Append((char)code);
                                i += 6;
                                continue;
                            }
                        }
                        sb.Append(next);
                        break;
                    default: sb.Append(next); break;
                }
                i += 2;
                continue;
            }
            if (c == '"') {
                consumed = i + 1;
                return sb.ToString();
            }
            sb.Append(c);
            i++;
        }
        throw new YamlParseException("JCCP001", 1, "字符串引号未闭合: '" + text + "'");
    }

    private YamlNode ParseFlowValue(string text, int line) {
        var pos = 0;
        var node = ParseFlowNode(text, ref pos, line);
        SkipSpaces(text, ref pos);
        if (pos < text.Length)
            throw new YamlParseException("JCCP001", line, "流式写法存在多余内容: '" + text + "'");
        return node;
    }

    private YamlNode ParseFlowNode(string text, ref int pos, int line) {
        SkipSpaces(text, ref pos);
        if (pos >= text.Length)
            throw new YamlParseException("JCCP001", line, "流式写法缺少值");
        var c = text[pos];
        if (c == '[') {
            pos++;
            var seq = new YamlSequence(line);
            while (true) {
                SkipSpaces(text, ref pos);
                if (pos >= text.Length)
                    throw new YamlParseException("JCCP001", line, "流式序列缺少 ']'");
                if (text[pos] == ']') { pos++; return seq; }
                seq.Items.Add(ParseFlowNode(text, ref pos, line));
                SkipSpaces(text, ref pos);
                if (pos < text.Length && text[pos] == ',') { pos++; continue; }
                if (pos < text.Length && text[pos] == ']') { pos++; return seq; }
                throw new YamlParseException("JCCP001", line, "流式序列缺少 ',' 或 ']'");
            }
        }
        if (c == '{') {
            pos++;
            var map = new YamlMapping(line);
            while (true) {
                SkipSpaces(text, ref pos);
                if (pos >= text.Length)
                    throw new YamlParseException("JCCP001", line, "流式映射缺少 '}'");
                if (text[pos] == '}') { pos++; return map; }
                string key;
                if (text[pos] == '"' || text[pos] == '\'') {
                    int consumed;
                    key = DecodeQuoted(text, pos, out consumed);
                    pos = consumed;
                } else {
                    var keyStart = pos;
                    while (pos < text.Length && text[pos] != ':' && text[pos] != '}' && text[pos] != ',')
                        pos++;
                    key = text.Substring(keyStart, pos - keyStart).Trim();
                }
                SkipSpaces(text, ref pos);
                if (pos >= text.Length || text[pos] != ':')
                    throw new YamlParseException("JCCP001", line, "流式映射缺少 ':'");
                pos++;
                var value = ParseFlowNode(text, ref pos, line);
                map.Entries.Add(new KeyValuePair<string, YamlNode>(key, value));
                SkipSpaces(text, ref pos);
                if (pos < text.Length && text[pos] == ',') { pos++; continue; }
                if (pos < text.Length && text[pos] == '}') { pos++; return map; }
                throw new YamlParseException("JCCP001", line, "流式映射缺少 ',' 或 '}'");
            }
        }
        if (c == '"' || c == '\'') {
            int consumed;
            var decoded = DecodeQuoted(text, pos, out consumed);
            pos = consumed;
            return new YamlScalar(line, decoded, true);
        }
        if (c == '&' || c == '*')
            throw new YamlParseException("JCCP007", line, "禁止使用 YAML anchor / alias");
        var start = pos;
        while (pos < text.Length && text[pos] != ',' && text[pos] != ']' && text[pos] != '}')
            pos++;
        return new YamlScalar(line, text.Substring(start, pos - start).Trim(), false);
    }

    private static void SkipSpaces(string text, ref int pos) {
        while (pos < text.Length && (text[pos] == ' ' || text[pos] == '\t'))
            pos++;
    }
}
