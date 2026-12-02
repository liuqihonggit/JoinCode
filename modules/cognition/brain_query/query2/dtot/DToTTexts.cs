namespace Core.Query.DToT;

/// <summary>
/// D-ToT 用户可见文案的场景化组装 — 只决定「哪些行适用、按什么顺序」，
/// 文本本身一律来自 <see cref="DToTTextCatalog"/>（resources/dtot/texts.yml）。
/// </summary>
internal static class DToTTextComposer {
    /// <summary>渲染历史检索证据摘要（逐来源一行）。</summary>
    /// <param name="texts">文案目录。</param>
    /// <param name="history">历史检索结果。</param>
    public static string HistoryEvidence(DToTTextCatalog texts, DToTHistoryProbeResult history) {
        ArgumentNullException.ThrowIfNull(texts);
        if (history.Hits.Count == 0) {
            return texts.Get("history_evidence_empty");
        }

        var lines = new List<string>(history.Hits.Count);
        foreach (var hit in history.Hits) {
            var line = new StringBuilder(texts.Render("history_evidence_line",
                ("source", hit.Source),
                ("hits", hit.HitCount.ToString(CultureInfo.InvariantCulture))));
            if (hit.TopRefs.Length > 0) {
                line.Append(texts.Render("history_evidence_refs", ("refs", string.Join("; ", hit.TopRefs))));
            }
            lines.Add(line.ToString());
        }
        return string.Join('\n', lines);
    }

    /// <summary>渲染逐条打勾清单 — 每条一行，适用才出现。</summary>
    /// <param name="texts">文案目录。</param>
    /// <param name="facts">事实表。</param>
    /// <param name="evidence">证据集合。</param>
    public static string Checklist(
        DToTTextCatalog texts,
        IReadOnlyDictionary<string, FactValue> facts,
        IReadOnlyCollection<EvidenceRecord> evidence) {
        ArgumentNullException.ThrowIfNull(texts);
        var lines = new List<string>(5) {
            texts.Render("checklist_history", ("verdict",
                DToTFactValues.GetBool(facts, DToTFacts.IsNewTask)
                    ? texts.Get("checklist_history_miss")
                    : texts.Get("checklist_history_hit"))),
        };

        var refs = evidence.SelectMany(item => item.TopRefs).Take(3).ToArray();
        if (refs.Length > 0) {
            lines.Add(texts.Render("checklist_evidence", ("refs", string.Join("; ", refs))));
        }

        lines.Add(texts.Render("checklist_completion",
            ("verdict", DToTFactValues.GetString(facts, DToTFacts.CompletionVerdict, "未检查"))));
        lines.Add(texts.Render("checklist_intent",
            ("intent", DToTFactValues.GetString(facts, DToTFacts.IntentKind, "未判定"))));

        var defectEvidence = DToTFactValues.GetString(facts, DToTFacts.DefectEvidence);
        if (!string.IsNullOrWhiteSpace(defectEvidence)) {
            lines.Add(texts.Render("checklist_defect", ("evidence", defectEvidence)));
        }

        return string.Join('\n', lines);
    }

    /// <summary>渲染确定性短路回显（清单 + 可选依据 + 引导语）。</summary>
    /// <param name="texts">文案目录。</param>
    /// <param name="checklist">已渲染的清单。</param>
    /// <param name="reason">依据（可为空）。</param>
    public static string Echo(DToTTextCatalog texts, string checklist, string reason) {
        ArgumentNullException.ThrowIfNull(texts);
        var builder = new StringBuilder(texts.Get("echo_header"));
        builder.Append("\n\n").Append(checklist);
        if (!string.IsNullOrWhiteSpace(reason)) {
            builder.Append(texts.Render("echo_reason", ("reason", reason)));
        }
        builder.Append("\n\n").Append(texts.Get("echo_footer"));
        return builder.ToString();
    }

    /// <summary>渲染 S3 追问文本（可选重试前缀 + 追问问题 + 当前证据）。</summary>
    /// <param name="texts">文案目录。</param>
    /// <param name="facts">事实表。</param>
    /// <param name="questions">追问问题文本。</param>
    /// <param name="retry">是否重试轮。</param>
    public static string Clarify(
        DToTTextCatalog texts,
        IReadOnlyDictionary<string, FactValue> facts,
        string questions,
        bool retry) {
        ArgumentNullException.ThrowIfNull(texts);
        var prefix = retry ? texts.Get("clarify_retry_prefix") + "\n" : string.Empty;
        var evidence = DToTFactValues.GetString(facts, DToTFacts.HistoryEvidence);
        return prefix + questions + texts.Render("clarify_evidence_footer", ("evidence", evidence));
    }
}
