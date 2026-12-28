namespace JoinCode.Abstractions.Utils;

/// <summary>审核发现来源 — 本轮改动引入的问题，或首轮之前就存在的存量问题。</summary>
public enum FindingOrigin {
    /// <summary>本轮改动引入（参与收敛与熔断计数）。</summary>
    Introduced,

    /// <summary>存量问题（首轮之前就存在，单列留档，不阻塞本轮通过）。</summary>
    PreExisting,
}

/// <summary>审核发现严重度 — 数值越高越严重（便于合并取最高）。</summary>
public enum FindingSeverity {
    /// <summary>提示项（不阻塞 clean round）。</summary>
    Nit = 0,

    /// <summary>主要问题（默认严重度，阻塞 clean round）。</summary>
    Major = 1,

    /// <summary>阻断问题（阻塞 clean round）。</summary>
    Blocker = 2,
}

/// <summary>审核发现状态 — 同一类问题跨越多轮审核的生命周期。</summary>
public enum FindingStatus {
    /// <summary>未关闭。</summary>
    Open,

    /// <summary>修复（下一轮 pass 后视为关闭）。</summary>
    Fixed,

    /// <summary>已关闭（用户验收/降级交付后关闭，不再重开）。</summary>
    Settled,
}

/// <summary>解析后的一条审核缺陷类 — <c>类:severity</c> 的规范形态。</summary>
/// <param name="ClassName">缺陷类名（同轮按类一次修完的最小归并单位）。</param>
/// <param name="Severity">该类严重度。</param>
public sealed record ReviewDefectEntry(string ClassName, FindingSeverity Severity);

/// <summary>一次「3 自验 fail」入账后的判定结果 — 供会话统计轮数与 churn 判定使用。</summary>
public sealed class ReviewFailResult {
    /// <summary>本轮新出现的阻塞类名。</summary>
    public List<string> NewBlockingClasses { get; } = [];

    /// <summary>本轮重新打开的已修类名（重复报）。</summary>
    public List<string> ReopenedClasses { get; } = [];

    /// <summary>本轮实际入账（匹配到 Open/Fixed 或新建）的类名。</summary>
    public List<string> MatchedClasses { get; } = [];

    /// <summary>本轮是否存在由本轮改动引入的非 nit 问题（决定是否计一次失败审核轮）。</summary>
    public bool HasIntroducedBlocking { get; set; }
}

/// <summary>
/// 审核发现账本 — 跨轮按「类」记录发现、来源、严重度与返工次数。
/// <para>
/// 语义与 Anthropic 收敛纪律对齐：已报类不重复膨胀（同轮合并，跨轮重复记 <see cref="FindingRepeats"/>），
/// 已关闭（<see cref="FindingStatus.Settled"/>）不重开；存量问题（<see cref="FindingOrigin.PreExisting"/>）单列留档不阻塞通过；
/// nit 只记不阻塞 clean round。
/// </para>
/// </summary>
public sealed class ReviewFindingLedger {
    private readonly Dictionary<string, ReviewFinding> _findings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>跨轮重复报的类数量（解决后又被报回来）。</summary>
    public int FindingRepeats { get; private set; }

    /// <summary>存量问题数量（首轮之前就存在）。</summary>
    public int PreExistingCount { get; private set; }

    /// <summary>nit 级别问题数量。</summary>
    public int NitCount { get; private set; }

    /// <summary>账本中记录的类总数。</summary>
    public int Count => _findings.Count;

    /// <summary>账本中全部发现（只读视图）。</summary>
    public IReadOnlyCollection<ReviewFinding> Findings => _findings.Values;

    /// <summary>是否存在未关闭的 blocker/major（存在时不得通过自验）。</summary>
    public bool HasOpenBlocking {
        get {
            foreach (var finding in _findings.Values) {
                if (finding.IsBlocking)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 解析 <c>defect_class</c> 参数 — 支持逗号分隔的多个 <c>类[:severity]</c>，缺省级别取 <paramref name="defaultSeverity"/>。
    /// </summary>
    /// <param name="raw">原始字符串（如 <c>boundary:blocker, doc-typo:nit</c>）。</param>
    /// <param name="defaultSeverity">未标注 severity 时使用的默认严重度。</param>
    /// <returns>去重后的缺陷类列表（同类取最高严重度）；空输入返回空列表。</returns>
    public static IReadOnlyList<ReviewDefectEntry> ParseDefectEntries(string? raw, FindingSeverity defaultSeverity) {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        var byClass = new Dictionary<string, ReviewDefectEntry>(StringComparer.OrdinalIgnoreCase);
        var tokens = raw.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens) {
            var (className, severity) = ParseDefectToken(token, defaultSeverity);
            if (className.Length == 0)
                continue;
            AddOrUpgrade(byClass, className, severity);
        }
        return byClass.Values.ToList();
    }

    /// <summary>
    /// 解析发现来源参数。
    /// </summary>
    /// <param name="raw">原始值（null/空 = Introduced）。</param>
    /// <param name="origin">解析结果。</param>
    /// <returns>合法返回 true。</returns>
    public static bool TryParseOrigin(string? raw, out FindingOrigin origin) {
        if (string.IsNullOrWhiteSpace(raw)) {
            origin = FindingOrigin.Introduced;
            return true;
        }

        var value = raw.Trim().ToLowerInvariant();
        switch (value) {
            case "introduced":
            case "new":
            case "新增":
            case "本轮引入":
                origin = FindingOrigin.Introduced;
                return true;
            case "pre_existing":
            case "pre-existing":
            case "preexisting":
            case "existing":
            case "存量":
            case "存量问题":
            case "旧问题":
                origin = FindingOrigin.PreExisting;
                return true;
            default:
                origin = FindingOrigin.Introduced;
                return false;
        }
    }

    /// <summary>
    /// 解析严重度参数。
    /// </summary>
    /// <param name="raw">原始值（null/空 = Major）。</param>
    /// <param name="severity">解析结果。</param>
    /// <returns>合法返回 true。</returns>
    public static bool TryParseSeverity(string? raw, out FindingSeverity severity) {
        if (string.IsNullOrWhiteSpace(raw)) {
            severity = FindingSeverity.Major;
            return true;
        }

        switch (raw.Trim().ToLowerInvariant()) {
            case "blocker":
            case "阻断":
            case "严重":
                severity = FindingSeverity.Blocker;
                return true;
            case "major":
            case "主要":
            case "一般":
                severity = FindingSeverity.Major;
                return true;
            case "nit":
            case "minor":
            case "minor_nit":
            case "提示":
            case "轻微":
                severity = FindingSeverity.Nit;
                return true;
            default:
                severity = FindingSeverity.Major;
                return false;
        }
    }

    /// <summary>严重度的规范输出文本。</summary>
    /// <param name="severity">严重度。</param>
    /// <returns><c>blocker</c> / <c>major</c> / <c>nit</c>。</returns>
    public static string FormatSeverity(FindingSeverity severity) => severity switch {
        FindingSeverity.Blocker => "blocker",
        FindingSeverity.Nit => "nit",
        _ => "major",
    };

    /// <summary>
    /// 记录一次审核 fail：
    /// 存量问题单列不阻塞；已 Settled 的类不重开；已 Fixed 的类重新打开并记一次重复；本轮引入的 blocker/major 计为阻塞。
    /// </summary>
    /// <param name="entries">解析后的缺陷类列表。</param>
    /// <param name="origin">发现来源（统一来源）。</param>
    /// <param name="evidence">证据摘要（可为空）。</param>
    /// <param name="round">当前审核序号（≥1）。</param>
    /// <param name="sources">来源金鱼节点 id 列表（可为空）。</param>
    /// <returns>本轮入账判定结果。</returns>
    public ReviewFailResult RecordFail(
        IReadOnlyList<ReviewDefectEntry> entries,
        FindingOrigin origin,
        string? evidence,
        int round,
        IReadOnlyList<string>? sources = null) {
        var result = new ReviewFailResult();
        foreach (var entry in entries) {
            var className = entry.ClassName.Trim();
            if (className.Length == 0)
                continue;
            if (origin == FindingOrigin.PreExisting) {
                RecordPreExisting(entry, className, evidence, round, sources, result);
                continue;
            }
            RecordIntroduced(entry, className, evidence, round, sources, result);
        }
        return result;
    }

    private void RecordPreExisting(
        ReviewDefectEntry entry, string className, string? evidence, int round,
        IReadOnlyList<string>? sources, ReviewFailResult result) {
        if (_findings.ContainsKey(className)) {
            result.MatchedClasses.Add(className);
            return;
        }

        _findings[className] = new ReviewFinding {
            ClassName = className,
            Origin = FindingOrigin.PreExisting,
            Severity = entry.Severity,
            Status = FindingStatus.Settled,
            FirstRound = round,
            LastRound = round,
            Evidence = evidence,
            Sources = sources is null ? [] : [.. sources],
        };
        PreExistingCount++;
        result.MatchedClasses.Add(className);
    }

    private void RecordIntroduced(
        ReviewDefectEntry entry, string className, string? evidence, int round,
        IReadOnlyList<string>? sources, ReviewFailResult result) {
        if (_findings.TryGetValue(className, out var existing)) {
            if (existing.Status == FindingStatus.Settled)
                return;
            MergeIntroduced(existing, entry, className, evidence, round, sources, result);
            return;
        }

        _findings[className] = new ReviewFinding {
            ClassName = className,
            Origin = FindingOrigin.Introduced,
            Severity = entry.Severity,
            Status = FindingStatus.Open,
            FirstRound = round,
            LastRound = round,
            Evidence = evidence,
            Sources = sources is null ? [] : [.. sources],
        };
        result.MatchedClasses.Add(className);
        if (entry.Severity == FindingSeverity.Nit) {
            NitCount++;
            return;
        }
        result.NewBlockingClasses.Add(className);
        result.HasIntroducedBlocking = true;
    }

    private void MergeIntroduced(
        ReviewFinding existing, ReviewDefectEntry entry, string className, string? evidence,
        int round, IReadOnlyList<string>? sources, ReviewFailResult result) {
        result.MatchedClasses.Add(className);
        existing.LastRound = round;
        if (!string.IsNullOrWhiteSpace(evidence))
            existing.Evidence = evidence;
        MergeSources(existing, sources);
        if (entry.Severity > existing.Severity)
            existing.Severity = entry.Severity;
        if (existing.Status == FindingStatus.Fixed) {
            existing.Status = FindingStatus.Open;
            FindingRepeats++;
            result.ReopenedClasses.Add(className);
        }
        if (existing.Origin == FindingOrigin.PreExisting)
            existing.Origin = FindingOrigin.Introduced;
        if (existing.Severity != FindingSeverity.Nit)
            result.HasIntroducedBlocking = true;
    }

    private static void MergeSources(ReviewFinding finding, IReadOnlyList<string>? sources) {
        if (sources is null)
            return;
        foreach (var source in sources) {
            if (!finding.Sources.Contains(source, StringComparer.OrdinalIgnoreCase))
                finding.Sources.Add(source);
        }
    }

    private static (string ClassName, FindingSeverity Severity) ParseDefectToken(string rawToken, FindingSeverity defaultSeverity) {
        var className = rawToken;
        var severity = defaultSeverity;
        var colon = rawToken.LastIndexOfAny([':', '：']);
        if (colon > 0 && colon < rawToken.Length - 1) {
            var suffix = rawToken[(colon + 1)..].Trim();
            if (TryParseSeverity(suffix, out var parsed)) {
                severity = parsed;
                className = rawToken[..colon].Trim();
            }
        }
        return (className, severity);
    }

    private static void AddOrUpgrade(
        Dictionary<string, ReviewDefectEntry> byClass, string className, FindingSeverity severity) {
        if (!byClass.TryGetValue(className, out var existing)) {
            byClass[className] = new ReviewDefectEntry(className, severity);
            return;
        }
        if (severity > existing.Severity)
            byClass[className] = new ReviewDefectEntry(existing.ClassName, severity);
    }

    /// <summary>
    /// 记录一次按类返工 — 递增对应类的返工次数；类不存在时补建为 Open（默认 major）。
    /// </summary>
    /// <param name="classNames">本次返工的缺陷类名列表。</param>
    /// <param name="round">当前审核序号。</param>
    public void RecordRework(IReadOnlyList<string> classNames, int round) {
        foreach (var raw in classNames) {
            var className = raw.Trim();
            if (className.Length == 0)
                continue;
            if (_findings.TryGetValue(className, out var existing)) {
                if (existing.Status == FindingStatus.Settled)
                    continue;
                existing.ReworkCount++;
                existing.LastRound = round;
                continue;
            }
            _findings[className] = new ReviewFinding {
                ClassName = className,
                Origin = FindingOrigin.Introduced,
                Severity = FindingSeverity.Major,
                Status = FindingStatus.Open,
                FirstRound = round,
                LastRound = round,
                ReworkCount = 1,
            };
        }
    }

    /// <summary>自验通过时调用 — 所有 Open 类置为 Fixed（nit 亦随之关闭）。</summary>
    /// <param name="round">当前审核序号。</param>
    /// <returns>被置为 Fixed 的类数量。</returns>
    public int MarkPassed(int round) => TransitionOpen(FindingStatus.Fixed, round);

    /// <summary>用户验收/降级交付时调用 — 所有 Open 类置为 Settled（后续不再重开）。</summary>
    /// <param name="round">当前审核序号。</param>
    /// <returns>被置为 Settled 的类数量。</returns>
    public int SettleOpen(int round) => TransitionOpen(FindingStatus.Settled, round);

    private int TransitionOpen(FindingStatus target, int round) {
        var count = 0;
        foreach (var finding in _findings.Values) {
            if (finding.Status != FindingStatus.Open)
                continue;
            finding.Status = target;
            finding.LastRound = round;
            count++;
        }
        return count;
    }

    /// <summary>返回当前未关闭的 blocker/major 类（格式 <c>类:severity</c>）。</summary>
    /// <returns>未关闭阻塞类列表。</returns>
    public IReadOnlyList<string> GetOpenBlockingClasses() {
        var list = new List<string>();
        foreach (var finding in _findings.Values) {
            if (finding.IsBlocking)
                list.Add($"{finding.ClassName}:{FormatSeverity(finding.Severity)}");
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// 生成账本摘要（供闸门状态提示与最终报告使用）。
    /// </summary>
    /// <returns>单行摘要文本。</returns>
    public string BuildSummary() {
        if (_findings.Count == 0)
            return "账本为空（尚无审核发现）";

        var open = new List<string>();
        var fixedList = new List<string>();
        var settled = new List<string>();
        var preExisting = new List<string>();
        foreach (var finding in _findings.Values.OrderBy(f => f.ClassName, StringComparer.OrdinalIgnoreCase)) {
            if (finding.Origin == FindingOrigin.PreExisting)
                preExisting.Add($"{finding.ClassName}:{FormatSeverity(finding.Severity)}");
            else if (finding.Status == FindingStatus.Open)
                open.Add($"{finding.ClassName}:{FormatSeverity(finding.Severity)}");
            else if (finding.Status == FindingStatus.Fixed)
                fixedList.Add($"{finding.ClassName}(返工{finding.ReworkCount})");
            else
                settled.Add($"{finding.ClassName}:{FormatSeverity(finding.Severity)}");
        }

        return $"记录 {_findings.Count} 类｜未关闭：{(open.Count == 0 ? "无" : string.Join("、", open))}" +
            $"｜已修：{(fixedList.Count == 0 ? "无" : string.Join("、", fixedList))}" +
            $"｜已 settle：{(settled.Count == 0 ? "无" : string.Join("、", settled))}" +
            $"｜存量：{(preExisting.Count == 0 ? "无" : string.Join("、", preExisting))}" +
            $"｜重复 {FindingRepeats}｜nit {NitCount}";
    }
}

/// <summary>账本中的单条审核发现。</summary>
public sealed class ReviewFinding {
    /// <summary>缺陷类名（归并单位）。</summary>
    public required string ClassName { get; init; }

    /// <summary>发现来源。</summary>
    public FindingOrigin Origin { get; set; } = FindingOrigin.Introduced;

    /// <summary>严重度。</summary>
    public FindingSeverity Severity { get; set; } = FindingSeverity.Major;

    /// <summary>状态。</summary>
    public FindingStatus Status { get; set; } = FindingStatus.Open;

    /// <summary>累计返工次数。</summary>
    public int ReworkCount { get; set; }

    /// <summary>首次出现轮次。</summary>
    public int FirstRound { get; init; }

    /// <summary>最近出现/更新轮次。</summary>
    public int LastRound { get; set; }

    /// <summary>来源金鱼节点 id 列表（去重）。</summary>
    public List<string> Sources { get; init; } = [];

    /// <summary>最近一次证据摘要。</summary>
    public string? Evidence { get; set; }

    /// <summary>是否属于未关闭且阻塞通过的问题（非 nit）。</summary>
    public bool IsBlocking => Status == FindingStatus.Open && Origin != FindingOrigin.PreExisting && Severity != FindingSeverity.Nit;
}