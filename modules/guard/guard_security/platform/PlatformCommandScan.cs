namespace Core.Security.Platform;

/// <summary>
/// 重定向目标 — 操作符与目标词（引号已剥离）。</summary>
/// <param name="Operator">重定向操作符（&gt; / &gt;&gt; / &gt;| / &lt; / &amp;&gt; 等）。</param>
/// <param name="Target">目标词（文件路径或设备名）。</param>
public sealed record PlatformRedirectTarget(string Operator, string Target);

/// <summary>
/// 平台护栏命令扫描结果 — 把原始命令拆成词、重定向目标、子命令与嵌套解释器内层命令。
/// <para>
/// 只服务平台护栏的符号/路径匹配：保留反斜杠（不按 bash 转义吞掉 Windows 路径分隔符），
/// 单双引号内内容同样保留为词，重定向（含 <c>2&gt;nul</c>、<c>&gt;nul</c>、<c>&gt; "nul"</c> 变体）统一抽取。
/// </para>
/// </summary>
internal sealed partial class PlatformCommandScan {
    private static readonly int MaxNestedDepth = Math.Max(0, FeatureFlagCatalog.GetInt("PlatformGuardRules.MaxNestedDepth"));

    private readonly List<string> _words = [];
    private readonly List<PlatformRedirectTarget> _redirects = [];
    private readonly List<string> _subcommands = [];

    private PlatformCommandScan(string rawCommand) => RawCommand = rawCommand;

    /// <summary>原始命令文本。</summary>
    public string RawCommand { get; }

    /// <summary>命令中出现的全部词（引号剥离，不含纯重定向目标与 fd 编号）。</summary>
    public IReadOnlyList<string> Words => _words;

    /// <summary>命令中出现的全部重定向目标。</summary>
    public IReadOnlyList<PlatformRedirectTarget> RedirectTargets => _redirects;

    /// <summary>按 ; &amp;&amp; || | &amp; 换行 拆分的原始子命令文本（含嵌套解释器内层命令）。</summary>
    public IReadOnlyList<string> Subcommands => _subcommands;

    /// <summary>扫描命令文本并返回结构化结果。</summary>
    /// <param name="command">原始命令文本。</param>
    /// <returns>扫描结果。</returns>
    public static PlatformCommandScan Create(string command) {
        var scan = new PlatformCommandScan(command);
        scan.Scan(command, depth: 0);
        return scan;
    }

    private void Scan(string command, int depth) {
        if (depth > MaxNestedDepth || command.Length == 0) return;
        var state = new ScanState(this);
        for (var i = 0; i < command.Length;) {
            i = state.Step(command, i);
        }
        state.Complete();
        ScanNested(command, depth);
    }

    private void ScanNested(string command, int depth) {
        if (depth >= MaxNestedDepth) return;
        foreach (var inner in ExtractNestedCommands(command)) {
            if (!string.IsNullOrWhiteSpace(inner)) {
                Scan(inner.Trim(), depth + 1);
            }
        }
    }

    private static IEnumerable<string> ExtractNestedCommands(string command) {
        if (command.IndexOf("cmd", StringComparison.OrdinalIgnoreCase) < 0 &&
            command.IndexOf("powershell", StringComparison.OrdinalIgnoreCase) < 0 &&
            command.IndexOf("pwsh", StringComparison.OrdinalIgnoreCase) < 0 &&
            command.IndexOf("bash", StringComparison.OrdinalIgnoreCase) < 0 &&
            command.IndexOf("sh ", StringComparison.OrdinalIgnoreCase) < 0) {
            yield break;
        }

        foreach (Match match in CmdInnerRegex().Matches(command)) {
            var inner = FirstGroup(match, 1, 2);
            if (inner is not null) yield return inner;
        }
        foreach (Match match in PowerShellInnerRegex().Matches(command)) {
            var inner = FirstGroup(match, 1, 2);
            if (inner is not null) yield return inner;
        }
        foreach (Match match in PosixShellInnerRegex().Matches(command)) {
            var inner = FirstGroup(match, 1, 2, 3);
            if (inner is not null) yield return inner;
        }
    }

    private static string? FirstGroup(Match match, params int[] groups) {
        foreach (var group in groups) {
            if (match.Groups[group].Success && match.Groups[group].Value.Length > 0) {
                return match.Groups[group].Value;
            }
        }
        return null;
    }

    private void AddWord(string word) => _words.Add(word);

    private void AddRedirect(string op, string target) => _redirects.Add(new PlatformRedirectTarget(op, target));

    private void AddSubcommand(string text) {
        if (text.Length == 0) return;
        _subcommands.Add(text);
    }

    /// <summary>一次扫描的可变状态 — 把逐字符状态机与扫描结果收集拆开，避免单个方法过长。</summary>
    private sealed class ScanState {
        private readonly PlatformCommandScan _owner;
        private readonly StringBuilder _word = new();
        private readonly StringBuilder _segment = new();
        private string? _pendingRedirectOp;
        private bool _skipNextWord;
        private char _quote;

        /// <summary>绑定所属扫描器。</summary>
        /// <param name="owner">扫描器。</param>
        internal ScanState(PlatformCommandScan owner) => _owner = owner;

        /// <summary>处理一个字符并返回下一个扫描位置。</summary>
        /// <param name="command">命令文本。</param>
        /// <param name="index">当前位置。</param>
        /// <returns>下一个位置。</returns>
        internal int Step(string command, int index) {
            var c = command[index];
            if (_quote != '\0') return ConsumeQuoted(command, index, c);
            if (c is '\'' or '"') {
                _quote = c;
                _segment.Append(c);
                return index + 1;
            }
            if (TryConsumeRedirect(command, index, c, out var next)) return next;
            if (TryConsumeSeparator(command, index, c, out next)) return next;
            if (char.IsWhiteSpace(c)) {
                FlushWord();
                _segment.Append(c);
                return index + 1;
            }
            _word.Append(c);
            _segment.Append(c);
            return index + 1;
        }

        /// <summary>结束扫描 — 冲刷最后一个词与子命令。</summary>
        internal void Complete() {
            FlushWord();
            EndSegment();
        }

        private int ConsumeQuoted(string command, int index, char c) {
            if (c == _quote) {
                _quote = '\0';
                _segment.Append(c);
                return index + 1;
            }
            if (c == '\\' && _quote == '"' && index + 1 < command.Length && command[index + 1] == '"') {
                _word.Append('"');
                _segment.Append('\\').Append('"');
                return index + 2;
            }
            _word.Append(c);
            _segment.Append(c);
            return index + 1;
        }

        private bool TryConsumeRedirect(string command, int index, char c, out int next) {
            next = index;
            if (c == '<') return ConsumeInputRedirect(command, index, out next);
            if (c == '>') return ConsumeOutputRedirect(command, index, out next);
            if (c == '&' && index + 1 < command.Length && command[index + 1] == '>') {
                return ConsumeCombinedRedirect(command, index, out next);
            }
            return false;
        }

        private bool ConsumeInputRedirect(string command, int index, out int next) {
            next = index;
            if (index + 1 < command.Length && command[index + 1] == '<') {
                DiscardFdOrFlushWord();
                _skipNextWord = true;
                _segment.Append("<<");
                if (index + 2 < command.Length && command[index + 2] == '-') _segment.Append('-');
                next = index + (index + 2 < command.Length && command[index + 2] == '-' ? 3 : 2);
                return true;
            }
            if (index + 1 < command.Length && command[index + 1] == '&') {
                DiscardFdOrFlushWord();
                next = ConsumeFdTarget(command, index + 1);
                _segment.Append(command.AsSpan(index, next - index));
                return true;
            }
            DiscardFdOrFlushWord();
            _pendingRedirectOp = "<";
            _segment.Append('<');
            next = index + 1;
            return true;
        }

        private bool ConsumeOutputRedirect(string command, int index, out int next) {
            DiscardFdOrFlushWord();
            var end = index + 1;
            var op = new StringBuilder(">");
            if (end < command.Length && command[end] == '>') { op.Append('>'); end++; }
            else if (end < command.Length && command[end] == '|') { op.Append('|'); end++; }
            if (end < command.Length && command[end] == '&') {
                next = ConsumeFdTarget(command, end);
                _segment.Append(command.AsSpan(index, next - index));
                return true;
            }
            _pendingRedirectOp = op.ToString();
            _segment.Append(command.AsSpan(index, end - index));
            next = end;
            return true;
        }

        private bool ConsumeCombinedRedirect(string command, int index, out int next) {
            DiscardFdOrFlushWord();
            var end = index + 2;
            if (end < command.Length && command[end] == '>') end++;
            _pendingRedirectOp = command[index..end];
            _segment.Append(command.AsSpan(index, end - index));
            next = end;
            return true;
        }

        private bool TryConsumeSeparator(string command, int index, char c, out int next) {
            next = index;
            if (c is ';' or '\n' or '\r') {
                FlushWord();
                EndSegment();
                next = index + 1;
                return true;
            }
            if (c == '&') {
                FlushWord();
                EndSegment();
                next = index + (index + 1 < command.Length && command[index + 1] == '&' ? 2 : 1);
                return true;
            }
            if (c == '|') {
                FlushWord();
                EndSegment();
                next = index + (index + 1 < command.Length && command[index + 1] == '|' ? 2 : 1);
                return true;
            }
            return false;
        }

        private static int ConsumeFdTarget(string command, int index) {
            var cursor = index + 1;
            if (cursor < command.Length && command[cursor] == '-') return cursor + 1;
            while (cursor < command.Length && char.IsDigit(command[cursor])) cursor++;
            return cursor;
        }

        private void DiscardFdOrFlushWord() {
            if (_word.Length > 0 && IsAllDigits(_word)) {
                _word.Clear();
                return;
            }
            FlushWord();
        }

        private void FlushWord() {
            if (_word.Length == 0) return;
            var word = _word.ToString();
            _word.Clear();
            if (_skipNextWord) {
                _skipNextWord = false;
                return;
            }
            if (_pendingRedirectOp is not null) {
                if (!IsFdDupTarget(word)) _owner.AddRedirect(_pendingRedirectOp, word);
                _pendingRedirectOp = null;
                return;
            }
            _owner.AddWord(word);
        }

        private void EndSegment() {
            FlushWord();
            _pendingRedirectOp = null;
            var text = _segment.ToString().Trim();
            _segment.Clear();
            if (text.Length == 0) return;
            // 去掉前导分隔符遗留的空白/运算符文本只保留实际子命令内容
            _owner.AddSubcommand(text.TrimStart(';', '|', '&', ' ', '\t', '\r', '\n'));
        }

        private static bool IsAllDigits(StringBuilder builder) {
            for (var i = 0; i < builder.Length; i++) {
                if (!char.IsDigit(builder[i])) return false;
            }
            return builder.Length > 0;
        }

        private static bool IsFdDupTarget(string word) =>
            word.Length >= 2 && word[0] == '&' && (word[1] == '-' || char.IsDigit(word[1]));
    }

    [GeneratedRegex("""(?i)\b(?:cmd(?:\.exe)?)\s+/[ck]\s+(?:"([^"]+)"|([^\r\n]+))""")]
    private static partial Regex CmdInnerRegex();

    [GeneratedRegex("""(?i)\b(?:powershell|pwsh)(?:\.exe)?\s+-(?:command|commandwithargs|encodedcommand|c)\s+(?:"([^"]+)"|([^\r\n]+))""")]
    private static partial Regex PowerShellInnerRegex();

    [GeneratedRegex("""(?i)\b(?:bash|sh|zsh)\s+-[a-z]*c\s+(?:"([^"]+)"|'([^']+)'|([^\r\n]+))""")]
    private static partial Regex PosixShellInnerRegex();
}
