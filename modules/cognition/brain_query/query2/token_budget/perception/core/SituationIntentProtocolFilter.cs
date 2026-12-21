namespace Core.Query.Perception;

/// <summary>
/// 用户可见输出协议过滤器（DSG076 / ADR 0240 / DSG078）— 丢弃独立成行的
/// <c>SITUATION_INTENT:</c> 与 <c>PERCEPTION_DECISION:</c> 控制协议行。
/// <para>
/// 流式路径按行判定：首字符不可能构成任一启用协议前缀时立即直通，仅潜在协议行缓冲到行尾后丢弃；
/// 状态迁移由 <see cref="StateMachine{TState}"/> 显式迁移表表达并登记 <c>resources/jcca/state_machines.yaml</c>。
/// </para>
/// </summary>
internal sealed class SituationIntentProtocolFilter {
    private const string Marker = "SITUATION_INTENT";

    /// <summary>协议过滤状态（准入由构造参数控制；关闭时 Append 直接透传、Flush 为空）。</summary>
    internal enum ProtocolFilterState {
        LineStart,
        MatchingMarker,
        AfterMarker,
        ProtocolLine,
        NormalLine,
    }

    private static readonly FrozenDictionary<ProtocolFilterState, FrozenSet<ProtocolFilterState>> TransitionTable =
        new Dictionary<ProtocolFilterState, FrozenSet<ProtocolFilterState>> {
            [ProtocolFilterState.LineStart] = new HashSet<ProtocolFilterState> {
                ProtocolFilterState.MatchingMarker,
                ProtocolFilterState.NormalLine,
            }.ToFrozenSet(),
            [ProtocolFilterState.MatchingMarker] = new HashSet<ProtocolFilterState> {
                ProtocolFilterState.AfterMarker,
                ProtocolFilterState.NormalLine,
                ProtocolFilterState.LineStart,
            }.ToFrozenSet(),
            [ProtocolFilterState.AfterMarker] = new HashSet<ProtocolFilterState> {
                ProtocolFilterState.ProtocolLine,
                ProtocolFilterState.NormalLine,
                ProtocolFilterState.LineStart,
            }.ToFrozenSet(),
            [ProtocolFilterState.ProtocolLine] = new HashSet<ProtocolFilterState> {
                ProtocolFilterState.LineStart,
            }.ToFrozenSet(),
            [ProtocolFilterState.NormalLine] = new HashSet<ProtocolFilterState> {
                ProtocolFilterState.LineStart,
            }.ToFrozenSet(),
        }.ToFrozenDictionary();

    private readonly bool _situationIntentEnabled;
    private readonly bool _decisionProtocolEnabled;
    private readonly StringBuilder _pending = new();
    private readonly StateMachine<ProtocolFilterState> _stateMachine =
        new(TransitionTable, ProtocolFilterState.LineStart);
    private string _marker = Marker;
    private int _matchIndex;

    /// <summary>创建过滤器（两个协议各自独立受开关控制；关闭时纯透传）。</summary>
    public SituationIntentProtocolFilter(bool situationIntentEnabled = true, bool decisionProtocolEnabled = false) {
        _situationIntentEnabled = situationIntentEnabled;
        _decisionProtocolEnabled = decisionProtocolEnabled;
    }

    private bool AnyEnabled => _situationIntentEnabled || _decisionProtocolEnabled;

    /// <summary>当前过滤状态（诊断/测试观测用）。</summary>
    internal ProtocolFilterState State => _stateMachine.CurrentState;

    /// <summary>追加上一段流式文本，返回当前可立即上屏的可见文本。</summary>
    public string Append(string? chunk) {
        if (!AnyEnabled || string.IsNullOrEmpty(chunk)) return chunk ?? string.Empty;
        var output = new StringBuilder(chunk.Length);
        foreach (var c in chunk) Accept(c, output);
        return output.ToString();
    }

    /// <summary>本轮流结束：输出残留普通文本；未换行的协议行直接丢弃。</summary>
    public string Flush() {
        if (!AnyEnabled) return string.Empty;
        var text = State == ProtocolFilterState.ProtocolLine ? string.Empty : _pending.ToString();
        _pending.Clear();
        _matchIndex = 0;
        _stateMachine.Reset(ProtocolFilterState.LineStart);
        return text;
    }

    /// <summary>非流式/Complete chunk 内容剥离协议行；对应协议关闭时原样返回。</summary>
    public static string Strip(string? content, bool situationIntentEnabled = true, bool decisionProtocolEnabled = false) {
        if ((!situationIntentEnabled && !decisionProtocolEnabled) || string.IsNullOrEmpty(content))
            return content ?? string.Empty;
        var filter = new SituationIntentProtocolFilter(situationIntentEnabled, decisionProtocolEnabled);
        var visible = filter.Append(content);
        var tail = filter.Flush();
        return tail.Length == 0 ? visible : visible + tail;
    }

    private void Accept(char c, StringBuilder output) {
        var next = State switch {
            ProtocolFilterState.LineStart => AcceptAtLineStart(c, output),
            ProtocolFilterState.MatchingMarker => AcceptMatchingMarker(c, output),
            ProtocolFilterState.AfterMarker => AcceptAfterMarker(c, output),
            ProtocolFilterState.ProtocolLine => AcceptInProtocolLine(c),
            _ => AcceptNormalLine(c, output),
        };
        MoveTo(next);
    }

    private ProtocolFilterState AcceptAtLineStart(char c, StringBuilder output) {
        if (c is ' ' or '\t') {
            _pending.Append(c);
            return ProtocolFilterState.LineStart;
        }
        if (c is '\r' or '\n') {
            FlushPendingTo(output);
            output.Append(c);
            return ProtocolFilterState.LineStart;
        }
        if (TrySelectMarker(c)) {
            _pending.Append(c);
            _matchIndex = 1;
            return ProtocolFilterState.MatchingMarker;
        }
        output.Append(_pending).Append(c);
        _pending.Clear();
        return ProtocolFilterState.NormalLine;
    }

    private bool TrySelectMarker(char c) {
        if (_situationIntentEnabled && char.ToUpperInvariant(c) == Marker[0]) {
            _marker = Marker;
            return true;
        }
        if (_decisionProtocolEnabled && char.ToUpperInvariant(c) == PerceptionDecisionParser.Marker[0]) {
            _marker = PerceptionDecisionParser.Marker;
            return true;
        }
        return false;
    }

    private ProtocolFilterState AcceptMatchingMarker(char c, StringBuilder output) {
        if (_matchIndex < _marker.Length && char.ToUpperInvariant(c) == _marker[_matchIndex]) {
            _pending.Append(c);
            _matchIndex++;
            return _matchIndex == _marker.Length ? ProtocolFilterState.AfterMarker : ProtocolFilterState.MatchingMarker;
        }
        FlushPendingTo(output);
        output.Append(c);
        return c is '\r' or '\n' ? ProtocolFilterState.LineStart : ProtocolFilterState.NormalLine;
    }

    private ProtocolFilterState AcceptAfterMarker(char c, StringBuilder output) {
        if (c is ' ' or '\t') {
            _pending.Append(c);
            return ProtocolFilterState.AfterMarker;
        }
        if (c is ':' or '：') {
            _pending.Append(c);
            return ProtocolFilterState.ProtocolLine;
        }
        FlushPendingTo(output);
        output.Append(c);
        return c is '\r' or '\n' ? ProtocolFilterState.LineStart : ProtocolFilterState.NormalLine;
    }

    private ProtocolFilterState AcceptInProtocolLine(char c) {
        if (c != '\n') return ProtocolFilterState.ProtocolLine;
        _pending.Clear();
        return ProtocolFilterState.LineStart;
    }

    private static ProtocolFilterState AcceptNormalLine(char c, StringBuilder output) {
        output.Append(c);
        return c == '\n' ? ProtocolFilterState.LineStart : ProtocolFilterState.NormalLine;
    }

    private void MoveTo(ProtocolFilterState next) {
        if (State != next) _stateMachine.TransitionTo(next);
    }

    private void FlushPendingTo(StringBuilder output) {
        output.Append(_pending);
        _pending.Clear();
    }
}