namespace Core.Query.Perception;

/// <summary>
/// 用户可见输出协议过滤器（DSG076 / ADR 0240）— 丢弃独立成行的 <c>SITUATION_INTENT:</c> 控制协议行。
/// <para>
/// 流式路径按行判定：首字符不可能构成协议前缀时立即直通，仅潜在协议行缓冲到行尾后丢弃，普通文本不增加整行延迟。
/// </para>
/// </summary>
internal sealed class SituationIntentProtocolFilter {
    private const string Marker = "SITUATION_INTENT";

    private enum FilterMode {
        LineStart,
        MatchingMarker,
        AfterMarker,
        ProtocolLine,
        NormalLine,
    }

    private readonly StringBuilder _pending = new();
    private FilterMode _mode = FilterMode.LineStart;
    private int _matchIndex;

    /// <summary>追加上一段流式文本，返回当前可立即上屏的可见文本。</summary>
    public string Append(string? chunk) {
        if (string.IsNullOrEmpty(chunk)) return string.Empty;
        var output = new StringBuilder(chunk.Length);
        foreach (var c in chunk) Accept(c, output);
        return output.ToString();
    }

    /// <summary>本轮流结束：输出残留普通文本；未换行的协议行直接丢弃。</summary>
    public string Flush() {
        var text = _mode == FilterMode.ProtocolLine ? string.Empty : _pending.ToString();
        _pending.Clear();
        _mode = FilterMode.LineStart;
        _matchIndex = 0;
        return text;
    }

    /// <summary>非流式/Complete chunk 内容剥离协议行。</summary>
    public static string Strip(string? content) {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        var filter = new SituationIntentProtocolFilter();
        var visible = filter.Append(content);
        var tail = filter.Flush();
        return tail.Length == 0 ? visible : visible + tail;
    }

    private void Accept(char c, StringBuilder output) {
        switch (_mode) {
            case FilterMode.LineStart: AcceptAtLineStart(c, output); break;
            case FilterMode.MatchingMarker: AcceptMatchingMarker(c, output); break;
            case FilterMode.AfterMarker: AcceptAfterMarker(c, output); break;
            case FilterMode.ProtocolLine: AcceptInProtocolLine(c); break;
            default: AcceptNormalLine(c, output); break;
        }
    }

    private void AcceptAtLineStart(char c, StringBuilder output) {
        if (c is ' ' or '\t') {
            _pending.Append(c);
        } else if (c is '\r' or '\n') {
            FlushPendingTo(output);
            output.Append(c);
            _mode = FilterMode.LineStart;
        } else if (char.ToUpperInvariant(c) == Marker[0]) {
            _pending.Append(c);
            _matchIndex = 1;
            _mode = FilterMode.MatchingMarker;
        } else {
            output.Append(_pending).Append(c);
            _pending.Clear();
            _mode = FilterMode.NormalLine;
        }
    }

    private void AcceptMatchingMarker(char c, StringBuilder output) {
        if (_matchIndex < Marker.Length && char.ToUpperInvariant(c) == Marker[_matchIndex]) {
            _pending.Append(c);
            _matchIndex++;
            if (_matchIndex == Marker.Length) _mode = FilterMode.AfterMarker;
            return;
        }
        FlushPendingTo(output);
        output.Append(c);
        _mode = c is '\r' or '\n' ? FilterMode.LineStart : FilterMode.NormalLine;
    }

    private void AcceptAfterMarker(char c, StringBuilder output) {
        if (c is ' ' or '\t') {
            _pending.Append(c);
        } else if (c is ':' or '：') {
            _pending.Append(c);
            _mode = FilterMode.ProtocolLine;
        } else {
            FlushPendingTo(output);
            output.Append(c);
            _mode = c is '\r' or '\n' ? FilterMode.LineStart : FilterMode.NormalLine;
        }
    }

    private void AcceptInProtocolLine(char c) {
        if (c != '\n') return;
        _pending.Clear();
        _mode = FilterMode.LineStart;
    }

    private void AcceptNormalLine(char c, StringBuilder output) {
        output.Append(c);
        if (c == '\n') _mode = FilterMode.LineStart;
    }

    private void FlushPendingTo(StringBuilder output) {
        output.Append(_pending);
        _pending.Clear();
    }
}