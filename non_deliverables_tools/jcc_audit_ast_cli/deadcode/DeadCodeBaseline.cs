namespace JccAuditCli;

/// <summary>基线比较结果。</summary>
/// <param name="BaselineCount">基线中的存量 dead 符号数。</param>
/// <param name="NewDead">当前新增的 dead 符号（排序后）。</param>
/// <param name="Resolved">基线中已不再 dead 的符号（排序后）。</param>
internal sealed record DeadCodeBaselineEvaluation(
    int BaselineCount, IReadOnlyList<string> NewDead, IReadOnlyList<string> Resolved);

/// <summary>
/// 死代码基线文件：支持纯文本（每行一个符号，# 注释）或历史 DeadCodeReport JSON。
/// </summary>
internal static class DeadCodeBaseline {
    /// <summary>读取基线文件。</summary>
    /// <param name="path">基线文件路径。</param>
    /// <param name="baseline">解析出的符号集合。</param>
    /// <param name="error">失败原因。</param>
    /// <returns>是否读取成功。</returns>
    public static bool TryLoad(string path, out HashSet<string> baseline, out string? error) {
        baseline = new HashSet<string>(StringComparer.Ordinal);
        error = null;
        if (!File.Exists(path)) {
            error = $"基线文件不存在: {path}";
            return false;
        }
        try {
            var content = File.ReadAllText(path);
            baseline = Parse(content, out var parseError);
            if (parseError is null) return true;
            error = parseError;
            return false;
        } catch (IOException ex) {
            error = $"读取基线失败: {ex.Message}";
            return false;
        }
    }

    /// <summary>解析基线文本（JSON 报告或逐行符号清单）。</summary>
    /// <param name="content">文件内容。</param>
    /// <param name="error">失败原因。</param>
    /// <returns>符号集合。</returns>
    internal static HashSet<string> Parse(string content, out string? error) {
        error = null;
        if (content.TrimStart().StartsWith('{')) return ParseReportJson(content, out error);
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            symbols.Add(line);
        }
        return symbols;
    }

    private static HashSet<string> ParseReportJson(string content, out string? error) {
        error = null;
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        try {
            var report = JsonSerializer.Deserialize(content, DeadCodeJsonContext.Default.DeadCodeReport);
            if (report is null) {
                error = "基线 JSON 为空";
                return symbols;
            }
            foreach (var finding in report.Findings) {
                if (finding.Verdict == DeadCodeVerdicts.Dead) symbols.Add(finding.Symbol);
            }
            return symbols;
        } catch (JsonException ex) {
            error = $"基线 JSON 解析失败: {ex.Message}";
            return symbols;
        }
    }

    /// <summary>比较当前报告与基线。</summary>
    /// <param name="report">当前报告。</param>
    /// <param name="baseline">存量符号集合。</param>
    /// <returns>比较结果。</returns>
    internal static DeadCodeBaselineEvaluation Evaluate(DeadCodeReport report, ISet<string> baseline) {
        var current = new HashSet<string>(
            report.Findings.Where(f => f.Verdict == DeadCodeVerdicts.Dead).Select(f => f.Symbol),
            StringComparer.Ordinal);
        var newDead = current.Where(symbol => !baseline.Contains(symbol)).OrderBy(s => s, StringComparer.Ordinal).ToList();
        var resolved = baseline.Where(symbol => !current.Contains(symbol)).OrderBy(s => s, StringComparer.Ordinal).ToList();
        return new DeadCodeBaselineEvaluation(baseline.Count, newDead, resolved);
    }
}