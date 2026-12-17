namespace JoinCode.Cli;

/// <summary>
/// Diff 解析器 — 解析统一 diff 输出
/// </summary>
public sealed class DiffParser {
    /// <summary>
    /// 解析统一 diff 输出为纯文本行列表 — 对齐 TS parseGitDiff 简化版
    /// </summary>
    public static string Parse(string diffOutput) {
        if (string.IsNullOrWhiteSpace(diffOutput)) return string.Empty;

        var sb = new StringBuilder();
        var lines = diffOutput.Split('\n');

        foreach (var rawLine in lines) {
            var line = rawLine.TrimEnd('\r');

            if (line.StartsWith("diff --git") || line.StartsWith("index ") || line.StartsWith("--- a/") || line.StartsWith("+++ b/")) {
                continue;
            }

            if (line.StartsWith("@@")) {
                sb.AppendLine($"{TerminalColors.Primary}{line}{AnsiStyleEnumConstants.Reset}");
                continue;
            }

            if (line.StartsWith('+')) {
                sb.AppendLine($"{TerminalColors.Success}{line}{AnsiStyleEnumConstants.Reset}");
            } else if (line.StartsWith('-')) {
                sb.AppendLine($"{TerminalColors.Error}{line}{AnsiStyleEnumConstants.Reset}");
            } else {
                sb.AppendLine(line);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 解析统一 diff 输出为按文件分组的结构化 hunk — 对齐 TS parseGitDiff
    /// </summary>
    public static Dictionary<string, StructuredHunk[]> ParseStructured(string diffOutput) {
        if (string.IsNullOrWhiteSpace(diffOutput)) return [];
        var state = new DiffParseState();
        foreach (var rawLine in diffOutput.Split('\n')) {
            state.Accept(rawLine.TrimEnd('\r'));
        }
        state.Finish();
        return state.Result.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToArray());
    }

    private sealed class DiffParseState {
        internal Dictionary<string, List<StructuredHunk>> Result { get; } = new();
        private string? _currentFile;
        private List<StructuredHunk> _currentHunks = [];
        private List<DiffLine> _hunkLines = [];
        private bool _inHunk;
        private int _hunkOldStart;
        private int _hunkOldLines;
        private int _hunkNewStart;
        private int _hunkNewLines;
        private string _hunkHeader = string.Empty;
        private int _oldLine;
        private int _newLine;

        internal void Accept(string line) {
            if (line.StartsWith("--- a/") || line.StartsWith("--- /dev/null")) return;
            if (line.StartsWith("+++ b/")) { SetFile(line[6..]); return; }
            if (line.StartsWith("+++ /dev/null")) { SetFile(null); return; }
            if (line.StartsWith("@@")) { StartHunk(line); return; }
            if (_inHunk) AppendHunkLine(line);
        }

        private void SetFile(string? file) {
            if (_currentFile is not null) {
                FlushHunk(_currentHunks, _hunkLines, _hunkOldStart, _hunkOldLines, _hunkNewStart, _hunkNewLines, _hunkHeader);
                Result[_currentFile] = _currentHunks;
                _currentHunks = [];
            }
            _currentFile = file;
            _inHunk = false;
            _hunkLines = [];
        }

        private void StartHunk(string line) {
            if (_inHunk) {
                FlushHunk(_currentHunks, _hunkLines, _hunkOldStart, _hunkOldLines, _hunkNewStart, _hunkNewLines, _hunkHeader);
                _hunkLines = [];
            }
            _inHunk = true;
            var header = ParseFullHunkHeader(line);
            _hunkOldStart = header.OldStart;
            _hunkOldLines = header.OldLines;
            _hunkNewStart = header.NewStart;
            _hunkNewLines = header.NewLines;
            _hunkHeader = line;
            _oldLine = _hunkOldStart;
            _newLine = _hunkNewStart;
        }

        private void AppendHunkLine(string line) {
            if (line.StartsWith('+')) {
                _hunkLines.Add(new DiffLine(PatchLineType.Added, line[1..], null, _newLine));
                _newLine++;
                _hunkNewLines = Math.Max(_hunkNewLines, _newLine - _hunkNewStart);
            } else if (line.StartsWith('-')) {
                _hunkLines.Add(new DiffLine(PatchLineType.Removed, line[1..], _oldLine, null));
                _oldLine++;
                _hunkOldLines = Math.Max(_hunkOldLines, _oldLine - _hunkOldStart);
            } else if (line.StartsWith(' ')) {
                _hunkLines.Add(new DiffLine(PatchLineType.Context, line[1..], _oldLine, _newLine));
                _oldLine++;
                _newLine++;
            } else {
                _hunkLines.Add(new DiffLine(PatchLineType.Context, line, null, null));
            }
        }

        internal void Finish() {
            if (!_inHunk || _currentFile is null) return;
            FlushHunk(_currentHunks, _hunkLines, _hunkOldStart, _hunkOldLines, _hunkNewStart, _hunkNewLines, _hunkHeader);
            Result[_currentFile] = _currentHunks;
        }
    }

    private static void FlushHunk(List<StructuredHunk> hunks, List<DiffLine> lines,
        int oldStart, int oldLines, int newStart, int newLines, string header) {
        if (lines.Count == 0) return;
        hunks.Add(new StructuredHunk(oldStart, oldLines, newStart, newLines, header, lines.ToArray()));
        lines.Clear();
    }

    private static (int OldStart, int OldLines, int NewStart, int NewLines) ParseFullHunkHeader(string line) {
        var span = line.AsSpan();
        var i = 0;

        while (i < span.Length && span[i] != '@') i++;
        i += 2;

        while (i < span.Length && span[i] != '-') i++;
        if (i >= span.Length) return (1, 0, 1, 0);
        i++;

        var oldStart = ParseNumber(span, ref i);
        var oldLines = 0;
        if (i < span.Length && span[i] == ',') {
            i++;
            oldLines = ParseNumber(span, ref i);
        }

        while (i < span.Length && span[i] == ' ') i++;

        while (i < span.Length && span[i] != '+') i++;
        if (i >= span.Length) return (oldStart, oldLines, 1, 0);
        i++;

        var newStart = ParseNumber(span, ref i);
        var newLines = 0;
        if (i < span.Length && span[i] == ',') {
            i++;
            newLines = ParseNumber(span, ref i);
        }

        return (oldStart, oldLines, newStart, newLines);
    }

    private static int ParseNumber(ReadOnlySpan<char> span, ref int i) {
        var start = i;
        while (i < span.Length && char.IsDigit(span[i])) i++;
        return i > start && int.TryParse(span[start..i], out var num) ? num : 0;
    }
}