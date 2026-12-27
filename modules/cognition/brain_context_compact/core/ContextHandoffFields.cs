namespace Core.Context.Compact;

/// <summary>
/// 交接文档固定字段表与落地校验 — 8 项字段必须按编号出现且内容非空（DSG082 §2.2）。
/// </summary>
public static class ContextHandoffFields {
    /// <summary>8 个固定字段标题（按编号 1-8 顺序）。</summary>
    public static IReadOnlyList<string> Names { get; } = [
        "当前目标",
        "已完成项",
        "关键决策与理由",
        "失败/否决方案",
        "工作集",
        "风险与注意事项",
        "待验证项",
        "下一步",
    ];

    /// <summary>
    /// 解析文档并统计完整字段数。
    /// </summary>
    /// <param name="document">模型返回的交接文档原文。</param>
    /// <returns>完整字段数、缺失字段名与空字段数。</returns>
    public static ContextHandoffFieldReport Parse(string? document) {
        if (string.IsNullOrWhiteSpace(document)) {
            return new ContextHandoffFieldReport(0, Names.ToArray());
        }

        var lines = document.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var bodies = new string?[Names.Count];
        var active = -1;
        var buffer = new List<string>();

        void Flush() {
            if (active < 0) return;
            var text = string.Join("\n", buffer).Trim();
            if (bodies[active] is null || text.Length == 0) bodies[active] = text;
            buffer.Clear();
        }

        foreach (var raw in lines) {
            var line = raw.TrimEnd();
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("#", StringComparison.Ordinal)) {
                Flush();
                active = MatchHeading(trimmed);
                continue;
            }
            if (active >= 0) buffer.Add(line);
        }
        Flush();

        var missing = new List<string>();
        var complete = 0;
        for (var i = 0; i < Names.Count; i++) {
            if (!string.IsNullOrWhiteSpace(bodies[i])) {
                complete++;
            } else {
                missing.Add(Names[i]);
            }
        }
        return new ContextHandoffFieldReport(complete, missing);
    }

    private static int MatchHeading(string headingLine) {
        if (!headingLine.StartsWith("##", StringComparison.Ordinal)
            || headingLine.StartsWith("###", StringComparison.Ordinal)) {
            return -1;
        }
        var text = headingLine.TrimStart('#').TrimStart();
        if (text.Length == 0 || !char.IsDigit(text[0])) return -1;
        var indexEnd = 0;
        while (indexEnd < text.Length && char.IsDigit(text[indexEnd])) indexEnd++;
        if (!int.TryParse(text.AsSpan(0, indexEnd), out var number) || number < 1 || number > Names.Count) {
            return -1;
        }
        var rest = text[indexEnd..].TrimStart(' ', '.', '、', '．', ':', '：');
        var expected = Names[number - 1];
        return rest.StartsWith(expected, StringComparison.Ordinal) ? number - 1 : -1;
    }
}

/// <summary>
/// 交接文档字段完整率报告。
/// </summary>
/// <param name="FieldsComplete">完整字段数。</param>
/// <param name="MissingFields">缺失或内容为空的字段名。</param>
public sealed record ContextHandoffFieldReport(int FieldsComplete, IReadOnlyList<string> MissingFields);
