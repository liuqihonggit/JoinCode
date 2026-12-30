namespace JoinCode.ToolCore.File;

/// <summary>
/// unified diff 补丁纯算法核 — 零 DI、零 IO、零会话、零 Console。
/// <para>宿主 <c>ApplyPatchLogic</c>（带写入防御/编码探测/审计）、宿主 <c>FileToolHandlers.Patch</c>（防御前目标路径提取）
/// 与分组 exe <c>FilePatchCommands</c>（BCL 薄壳）共用本类，补丁语义只有这一份真相源。</para>
/// </summary>
public static partial class PatchCore {
    /// <summary>解析 unified diff 为有序 hunk 列表；不识别的头部行跳过。</summary>
    public static List<PatchHunk> ParsePatch(string patch) {
        var hunks = new List<PatchHunk>();
        string? currentFile = null;
        PatchHunk? currentHunk = null;

        foreach (var rawLine in patch.Split('\n')) {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 && currentHunk is null) continue;

            if (line.StartsWith("--- ", StringComparison.Ordinal)) continue;
            if (line.StartsWith("+++ ", StringComparison.Ordinal)) {
                var path = line[4..];
                if (path.StartsWith("b/", StringComparison.Ordinal)) path = path[2..];
                currentFile = path.Trim();
                continue;
            }
            if (line.StartsWith("diff --git", StringComparison.Ordinal)
                || line.StartsWith("index ", StringComparison.Ordinal)) continue;

            var match = HunkHeaderRegex().Match(line);
            if (match.Success && currentFile is not null) {
                currentHunk = new PatchHunk {
                    FilePath = currentFile,
                    StartLine = int.Parse(match.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture),
                };
                hunks.Add(currentHunk);
                continue;
            }
            if (currentHunk is not null
                && (line.StartsWith('+') || line.StartsWith('-') || line.StartsWith(' '))) {
                currentHunk.Lines.Add(line);
            }
        }
        return hunks;
    }

    /// <summary>仅提取补丁目标文件路径（<c>+++ b/path</c> 去 <c>b/</c> 前缀），供写入防御前置校验。</summary>
    public static List<string> ExtractPatchTargetPaths(string patch) {
        var paths = new List<string>();
        foreach (var line in patch.AsSpan().EnumerateLines()) {
            if (!line.StartsWith("+++".AsSpan())) continue;
            if (line.Length < 4) continue;
            var path = line.Slice(4);
            if (path.StartsWith("b/".AsSpan())) path = path.Slice(2);
            paths.Add(path.Trim().ToString());
        }
        return paths;
    }

    /// <summary>校验 hunk 的上下文行（空格与减号行）是否与目标文件逐行一致。</summary>
    public static bool VerifyContext(IReadOnlyList<string> fileLines, int startIndex, PatchHunk hunk) {
        var index = startIndex;
        foreach (var line in hunk.Lines) {
            if (!line.StartsWith(' ') && !line.StartsWith('-')) continue;
            if (index < 0 || index >= fileLines.Count) return false;
            if (fileLines[index] != line[1..]) return false;
            index++;
        }
        return true;
    }

    /// <summary>将单个 hunk 应用到已切行的文件内容，返回新行表与增删行数。</summary>
    public static (List<string> Result, int Removed, int Added) ApplyHunk(
        IReadOnlyList<string> lines, int startIndex, PatchHunk hunk) {
        var result = new List<string>(lines.Take(startIndex));
        var removed = 0;
        var added = 0;
        var source = startIndex;
        foreach (var line in hunk.Lines) {
            if (line.StartsWith(' ')) {
                result.Add(lines[source]);
                source++;
            } else if (line.StartsWith('-')) {
                source++;
                removed++;
            } else if (line.StartsWith('+')) {
                result.Add(line[1..]);
                added++;
            }
        }
        result.AddRange(lines.Skip(source));
        return (result, removed, added);
    }

    /// <summary>
    /// 上下文不匹配时给出「期望行 vs 实际行」逐行对照，最多展示 <paramref name="maxDiffs"/> 处差异。
    /// <para>仅失败路径调用，不影响正常补丁性能。</para>
    /// </summary>
    public static string BuildContextMismatchMessage(
        string filePath, PatchHunk hunk, IReadOnlyList<string> fileLines, int adjustedStart,
        int maxDiffs = 5, int truncateAt = 120) {
        var builder = new System.Text.StringBuilder(256);
        builder.Append("FAIL ").Append(filePath).Append(':').Append(hunk.StartLine).AppendLine(": context mismatch");
        builder.AppendLine("[诊断] 期望的 context 行 vs 文件实际内容:");
        var index = adjustedStart;
        var diffs = 0;
        foreach (var line in hunk.Lines) {
            if (!line.StartsWith(' ') && !line.StartsWith('-')) continue;
            var expected = line[1..];
            var actual = index >= 0 && index < fileLines.Count ? fileLines[index] : "<EOF>";
            builder.Append(expected == actual ? "   " : " ! ").Append("期望: ").AppendLine(Truncate(expected, truncateAt));
            if (expected == actual) {
                index++;
                continue;
            }
            builder.Append("    实际: ").AppendLine(Truncate(actual, truncateAt));
            diffs++;
            if (diffs >= maxDiffs) {
                builder.AppendLine("  ... (后续差异行省略)");
                break;
            }
            index++;
        }
        return builder.ToString().TrimEnd();

        static string Truncate(string line, int maxLength) =>
            line.Length <= maxLength ? line : string.Concat(line.AsSpan(0, maxLength), "...[truncated]");
    }

    /// <summary>
    /// 按 LF 切行并去掉每行尾 <c>\r</c>，保留末尾空元素以与 <c>string.Join</c> 往返相容。
    /// <para>与 <see cref="FileTextCore.SplitLines"/> 的 <c>File.ReadAllLines</c> 口径不同：补丁应用必须保留原文件末尾换行，
    /// 否则每次写回都会静默吞掉尾换行。</para>
    /// </summary>
    public static List<string> SplitLinesForRoundTrip(string content) {
        if (string.IsNullOrEmpty(content)) return [];
        var lines = content.Split('\n');
        for (var i = 0; i < lines.Length; i++) {
            if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
        }
        return [.. lines];
    }

    /// <summary>按各自调用方的工作目录语义解析补丁相对路径。</summary>
    public static string ResolvePath(string path, string? workingDirectory) {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(workingDirectory))
            return path;
        if (Path.IsPathRooted(path))
            return path;
        var separator = workingDirectory.EndsWith('/') || workingDirectory.EndsWith('\\') ? "" : "/";
        return workingDirectory + separator + path;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@")]
    private static partial System.Text.RegularExpressions.Regex HunkHeaderRegex();

    /// <summary>单个补丁 hunk — 目标文件路径、起始行号与带前缀（空格/+/-）的补丁行。</summary>
    public sealed class PatchHunk {
        /// <summary>获取补丁目标文件路径。</summary>
        public required string FilePath { get; init; }
        /// <summary>获取补丁起始行号。</summary>
        public required int StartLine { get; init; }
        /// <summary>获取带前缀的补丁行。</summary>
        public List<string> Lines { get; } = [];
    }
}
