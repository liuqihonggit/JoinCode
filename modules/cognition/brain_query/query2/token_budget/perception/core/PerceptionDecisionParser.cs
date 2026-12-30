namespace Core.Query.Perception;

/// <summary>一条从模型输出解析出的原始推荐决策行（DSG078）。</summary>
/// <param name="RecommendationId">推荐 ID。</param>
/// <param name="Choice">原始选择文本（选项 ID / ignore / decline）。</param>
/// <param name="Note">可选备注。</param>
/// <param name="RawLine">原始协议行（截断，供非法决策取证）。</param>
/// <param name="WellFormed">字段是否齐全且格式合法。</param>
/// <param name="Error">格式错误原因码。</param>
internal sealed record ParsedPerceptionDecision(
    RecommendationId RecommendationId,
    string Choice,
    string Note,
    string RawLine,
    bool WellFormed,
    string Error);

/// <summary>
/// <c>PERCEPTION_DECISION: rec=&lt;id&gt;; choice=&lt;optionId|ignore|decline&gt;; note=&lt;可选&gt;</c>
/// 协议行解析器（DSG078）— 仅解析独立成行协议，不对正文做启发式猜测。
/// </summary>
internal static class PerceptionDecisionParser {
    /// <summary>协议标记（与流式过滤器共用）。</summary>
    internal const string Marker = "PERCEPTION_DECISION";

    /// <summary>解析模型输出中的全部决策协议行。</summary>
    public static IReadOnlyList<ParsedPerceptionDecision> Parse(string? content) {
        if (string.IsNullOrWhiteSpace(content)) return [];
        var result = new List<ParsedPerceptionDecision>();
        foreach (var rawLine in content.Split('\n')) {
            var line = rawLine.Trim();
            if (!line.StartsWith(Marker, StringComparison.OrdinalIgnoreCase)) continue;
            var cursor = Marker.Length;
            while (cursor < line.Length && char.IsWhiteSpace(line[cursor])) cursor++;
            if (cursor >= line.Length || line[cursor] is not (':' or '：')) continue;
            var payload = line[(cursor + 1)..].Trim().Trim('`', '*', ' ');
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in payload.Split([';', '；'], StringSplitOptions.RemoveEmptyEntries)) {
                var pair = part.Split(['=', '：', ':'], 2);
                if (pair.Length != 2) continue;
                fields[pair[0].Trim().Trim('`', '*', ' ')] = pair[1].Trim().Trim('`', '*', ' ');
            }
            var rawLineClip = line.Length <= 160 ? line : line[..159] + "…";
            var rec = fields.TryGetValue("rec", out var recRaw) ? recRaw.Trim() : string.Empty;
            var choice = fields.TryGetValue("choice", out var choiceRaw) ? choiceRaw.Trim() : string.Empty;
            var hasRec = rec.Length > 0;
            var hasChoice = choice.Length > 0;
            fields.TryGetValue("note", out var note);
            var wellFormed = hasRec && hasChoice;
            var error = wellFormed ? string.Empty : !hasRec ? "missing-rec" : "missing-choice";
            result.Add(new ParsedPerceptionDecision(
                RecommendationId.From(rec),
                choice,
                note?.Trim() ?? string.Empty,
                rawLineClip,
                wellFormed,
                error));
        }
        return result;
    }
}