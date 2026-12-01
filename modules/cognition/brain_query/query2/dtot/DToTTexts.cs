namespace Core.Query.DToT;

/// <summary>
/// D-ToT 用户可见文案目录 — 从 <c>resources/dtot/texts.yml</c> 读取，运行时只做 <c>{{参数}}</c> 替换。
/// <para>
/// 清单、回显、S3 追问的全部文字都在这里组装；C# 只决定「哪些行适用」，不再拼接文案字面量。
/// </para>
/// </summary>
internal sealed partial class DToTTextCatalog {
    private static readonly Lazy<DToTTextCatalog> SharedLazy = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly FrozenDictionary<string, string> _blocks;

    private DToTTextCatalog(FrozenDictionary<string, string> blocks) => _blocks = blocks;

    /// <summary>内嵌默认文案（跳过外部覆盖）。</summary>
    public static DToTTextCatalog Default => SharedLazy.Value;

    /// <summary>按 <c>JCC_DTOT_DIR</c> 加载文案（外部同名文件整体覆盖内嵌）。</summary>
    public static DToTTextCatalog Load(IFileSystem fileSystem, string? externalDirectory) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var source = DToTResources.Resolve(fileSystem, externalDirectory, "texts", out var text);
        return Parse(text, source);
    }

    private static DToTTextCatalog LoadEmbedded() =>
        Parse(DToTResources.ReadEmbedded(typeof(SimpleYaml).Assembly, "texts"), $"embedded:{DToTResources.Prefix}texts.yml");

    /// <summary>解析文案 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    public static DToTTextCatalog Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var blocksMap = SimpleYaml.TryGetMapping(root, "blocks", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'blocks'");
        var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in SimpleYaml.GetScalarEntries(blocksMap, "blocks", source)) {
            blocks[pair.Key] = pair.Value;
        }

        if (blocks.Count == 0) {
            throw SimpleYaml.Fail(source, root, "字段 'blocks' 不能为空");
        }

        return new DToTTextCatalog(blocks.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>取文案块原文（不含占位符替换）。</summary>
    public string Get(string name) {
        if (_blocks.TryGetValue(name, out var text)) {
            return text;
        }

        throw new InvalidOperationException($"[DTOT-TEXT-MISSING] 文案块 '{name}' 不存在");
    }

    /// <summary>渲染文案块 — 替换全部 <c>{{参数}}</c> 占位符。</summary>
    public string Render(string name, params (string Name, string Value)[] arguments) {
        var text = Get(name);
        foreach (var (key, value) in arguments) {
            text = PlaceholderRegex().Replace(text, match =>
                string.Equals(match.Groups[1].Value, key, StringComparison.Ordinal) ? value : match.Value);
        }
        return text;
    }

    /// <summary>渲染历史检索证据摘要（逐来源一行）。</summary>
    public string HistoryEvidence(DToTHistoryProbeResult history) {
        if (history.Hits.Count == 0) {
            return Get("history_evidence_empty");
        }

        var lines = new List<string>(history.Hits.Count);
        foreach (var hit in history.Hits) {
            var line = new StringBuilder(Render("history_evidence_line",
                ("source", hit.Source),
                ("hits", hit.HitCount.ToString(CultureInfo.InvariantCulture))));
            if (hit.TopRefs.Length > 0) {
                line.Append(Render("history_evidence_refs", ("refs", string.Join("; ", hit.TopRefs))));
            }
            lines.Add(line.ToString());
        }
        return string.Join('\n', lines);
    }

    /// <summary>渲染逐条打勾清单 — 每条一行，适用才出现。</summary>
    public string Checklist(IReadOnlyDictionary<string, FactValue> facts, IReadOnlyCollection<EvidenceRecord> evidence) {
        var lines = new List<string>(5) {
            Render("checklist_history", ("verdict",
                DToTFactValues.GetBool(facts, DToTFacts.IsNewTask)
                    ? Get("checklist_history_miss")
                    : Get("checklist_history_hit"))),
        };

        var refs = evidence.SelectMany(item => item.TopRefs).Take(3).ToArray();
        if (refs.Length > 0) {
            lines.Add(Render("checklist_evidence", ("refs", string.Join("; ", refs))));
        }

        lines.Add(Render("checklist_completion",
            ("verdict", DToTFactValues.GetString(facts, DToTFacts.CompletionVerdict, "未检查"))));
        lines.Add(Render("checklist_intent",
            ("intent", DToTFactValues.GetString(facts, DToTFacts.IntentKind, "未判定"))));

        var defectEvidence = DToTFactValues.GetString(facts, DToTFacts.DefectEvidence);
        if (!string.IsNullOrWhiteSpace(defectEvidence)) {
            lines.Add(Render("checklist_defect", ("evidence", defectEvidence)));
        }

        return string.Join('\n', lines);
    }

    /// <summary>渲染确定性短路回显（清单 + 可选依据 + 引导语）。</summary>
    public string Echo(string checklist, string reason) {
        var builder = new StringBuilder(Get("echo_header"));
        builder.Append("\n\n").Append(checklist);
        if (!string.IsNullOrWhiteSpace(reason)) {
            builder.Append(Render("echo_reason", ("reason", reason)));
        }
        builder.Append("\n\n").Append(Get("echo_footer"));
        return builder.ToString();
    }

    /// <summary>渲染 S3 追问文本（可选重试前缀 + 追问问题 + 当前证据）。</summary>
    public string Clarify(IReadOnlyDictionary<string, FactValue> facts, string questions, bool retry) {
        var prefix = retry ? Get("clarify_retry_prefix") + "\n" : string.Empty;
        var evidence = DToTFactValues.GetString(facts, DToTFacts.HistoryEvidence);
        return prefix + questions + Render("clarify_evidence_footer", ("evidence", evidence));
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();
}
