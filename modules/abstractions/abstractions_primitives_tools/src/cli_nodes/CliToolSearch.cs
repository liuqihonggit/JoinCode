

namespace JoinCode.Abstractions.Tools;

/// <summary>
/// CLI 层搜索下钻 — 取代 MCP 的 tool_groups 三级 map[] 语法。
/// 目录树由 category 表达，搜索命中 id / name / summary / tags / category，查完即弃不进上下文。
/// </summary>
public static class CliToolSearch {
    /// <summary>按关键词查找节点，按相关度排序；空查询返回全部（按 id 稳定排序）。</summary>
    public static IReadOnlyList<CliToolDescriptor> Find(IEnumerable<CliToolDescriptor> nodes, string query) {
        if (string.IsNullOrWhiteSpace(query))
            return nodes.OrderBy(node => node.Id, StringComparer.Ordinal).ToArray();

        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return nodes
            .Select(node => (Node: node, Scores: terms.Select(term => ScoreTerm(node, term)).ToArray()))
            .Where(pair => pair.Scores.Length > 0 && pair.Scores.All(score => score > 0))
            .OrderByDescending(pair => pair.Scores.Sum())
            .ThenBy(pair => pair.Node.Id, StringComparer.Ordinal)
            .Select(pair => pair.Node)
            .ToArray();
    }

    /// <summary>树里每行的摘要上限 — 分组节点的 summary 是前 3 个工具描述的拼接，不截断会占满一行。</summary>
    private static readonly int TreeSummaryLimit = FeatureFlagCatalog.GetInt("CliToolSearch.TreeSummaryLimit"); // yaml默认 110

    /// <summary>搜索结果里的摘要上限 — 比目录树宽松，但仍要留住「一行看清是什么」的定位作用。</summary>
    private static readonly int ResultSummaryLimit = FeatureFlagCatalog.GetInt("CliToolSearch.ResultSummaryLimit"); // yaml默认 180

    /// <summary>渲染目录树 — 分类即目录，节点即叶子；分组节点附带本地实现覆盖率。</summary>
    public static string RenderTree(IEnumerable<CliToolDescriptor> nodes) {
        var sb = new StringBuilder();
        var list = nodes as IReadOnlyList<CliToolDescriptor> ?? nodes.ToList();
        AppendTotals(sb, list);
        var groups = list
            .GroupBy(node => node.Category, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal);
        foreach (var group in groups) {
            var ordered = group.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            // 单节点组（当前全部 13 组都是 1:1）：目录名就是节点 ID，再打一遍 "github/ —" 纯属噪音。
            if (ordered.Length == 1 && string.Equals(ordered[0].Id, group.Key, StringComparison.Ordinal)) {
                sb.AppendLine($"{group.Key}/ — {Brief(ordered[0].Summary, TreeSummaryLimit)}{Coverage(ordered[0])}");
                continue;
            }
            sb.AppendLine($"{group.Key}/");
            foreach (var node in ordered)
                sb.AppendLine($"  {node.Id}/ — {Brief(node.Summary, TreeSummaryLimit)}{Coverage(node)}");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 总览行 —— 「546 个工具里到底隔离了多少」应当一眼可见，否则只能逐组把分母加起来。
    /// </summary>
    private static void AppendTotals(StringBuilder sb, IReadOnlyList<CliToolDescriptor> nodes) {
        var withTools = nodes.Where(node => node.HasToolEntries).ToList();
        if (withTools.Count == 0) return;
        var total = withTools.Sum(node => node.Tools.Length);
        var isolated = withTools.Sum(node => node.LocalToolCount);
        var percent = total == 0 ? 0 : isolated * 100 / total;
        sb.AppendLine(
            $"共 {withTools.Count} 组 / {total} 个工具，独立 exe 实现 {isolated}（{percent}%：local 本 exe 内实现 + delegate 独立 exe），"
            + $"其余 {total - isolated} 个是 Agent 功能，由 jcc 内执行");
    }

    /// <summary>
    /// 摘要截断：目录树只用来定位节点，细节交给 `-h`。
    /// 不截断时 search 组那一行近千字符，等于把 3 个工具的描述塞进了「索引」。
    /// </summary>
    private static string Brief(string summary, int limit) {
        if (string.IsNullOrEmpty(summary) || summary.Length <= limit) return summary;
        return summary[..limit].TrimEnd() + "…";
    }

    /// <summary>渲染搜索结果 — 给出 -h 命令，引导 LLM 按需阅读而非一次性吞下全部描述。</summary>
    public static string RenderResults(IReadOnlyList<CliToolDescriptor> nodes, string? query = null) {
        if (nodes.Count == 0) return "未找到匹配的 CLI 工具节点。";
        var sb = new StringBuilder();
        // 下面每行都会给出真实 exe 名，这里再写 `<exe>` 占位符只会让人去找「exe 是哪个」。
        sb.AppendLine($"命中 {nodes.Count} 个节点（节点 exe 加 -h 看完整参数）:");
        foreach (var node in nodes) {
            sb.AppendLine($"  {node.Id,-14} [{node.Category}] {Brief(node.Summary, ResultSummaryLimit)}{Coverage(node)}");
            // 写出真实 exe 名：LLM 只看「<exe>」占位符时仍要去猜节点对应的可执行文件。
            if (!string.IsNullOrWhiteSpace(node.Exe)) sb.AppendLine($"       {node.Exe} -h");
            AppendMatchedTools(sb, node, query);
        }
        sb.AppendLine("调用方式: jcc tool call <节点ID> <工具名> [--参数 值]；阅读参数: jcc tool help <节点ID> 或 <exe> -h");
        return sb.ToString().TrimEnd();
    }

    /// <summary>进程隔离覆盖率（local + delegate）— 只有分组节点才有意义。</summary>
    private static string Coverage(CliToolDescriptor node) {
        if (!node.HasToolEntries) return string.Empty;
        var total = node.Tools.Length;
        var isolated = node.LocalToolCount;
        // 「独立 exe 实现 0/60」会被读成「这组不能用」；它其实 60 个都能用，只是 Agent 功能留在 jcc 内。
        if (isolated == 0) return $"  (全部 {total} 个由 jcc 内执行)";
        if (isolated == total) return $"  (全部 {total} 个独立 exe 实现)";
        return $"  (独立 exe 实现 {isolated}/{total}，其余由 jcc 内执行)";
    }

    /// <summary>
    /// 查询命中分组内某个子工具时，列出命中的子工具及其执行方式 —
    /// 让 LLM 一次就知道「工具在哪个组、是否真进程隔离」，不必再猜或再搜一轮。
    /// </summary>
    private static void AppendMatchedTools(StringBuilder sb, CliToolDescriptor node, string? query) {
        if (!node.HasToolEntries || string.IsNullOrWhiteSpace(query)) return;
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matched = node.Tools
            .Where(entry => terms.All(term => MatchesEntry(node.Id, entry, term)))
            .OrderBy(entry => entry.Id, StringComparer.Ordinal)
            .ToArray();
        foreach (var entry in matched)
            sb.AppendLine($"      · {entry.Id,-30} {ModeText(entry)}{Aliases(entry)}{EntrySummary(entry)}");
    }

    private static string EntrySummary(CliToolEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Description) ? string.Empty : $"  — {Brief(entry.Description, 100)}";

    private static string ModeText(CliToolEntry entry) => entry.Mode switch {
        CliExecutionMode.Local => "独立 exe 内实现",
        CliExecutionMode.Delegate => "委托独立 exe（不经宿主）",
        _ => "Agent 功能，jcc 内执行"
    };

    private static string Aliases(CliToolEntry entry) =>
        entry.Aliases.Length == 0 ? string.Empty : $"  别名: {string.Join(", ", entry.Aliases)}";

    private static int ScoreTerm(CliToolDescriptor node, string term) =>
        (node.Tools.Any(entry => MatchesEntry(node.Id, entry, term)) ? 120 : 0)
        // 名字本身就是关键词（rm / read / 删）时压过「恰好含这两个字母」的噪音：
        // 两个字母的子串会命中 confirm_action、permission_* 一大堆无关工具
        + (node.Tools.Any(entry => MatchesEntryExactly(node.Id, entry, term)) ? 80 : 0)
        + (Contains(node.Id, term) ? 100 : 0)
        + (Contains(node.Name, term) ? 50 : 0)
        + (Contains(node.Summary, term) ? 20 : 0)
        + (node.Tags.Any(tag => Contains(tag, term)) ? 10 : 0)
        + (Contains(node.Category, term) ? 5 : 0);

    private static bool Contains(string? haystack, string needle) {
        if (haystack is null) return false;
        // 两字母查询走词边界：rm 是 confirm / permission 的单词内子串，跟「删除」无关，
        // 却会以和真命中一样的分数挤进结果（真机 find rm 命中 confirm_action、permission_* 一大片）。
        // 独立词（gh_pr_view 里的 pr、别名 rm 本身）仍命中；≥3 字母保留子串语义，
        // 不动 find request / find pull request 这类既有预期。
        if (needle.Length == 2) return ContainsWord(haystack, needle);
        return haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>needle 是否作为一个独立「词」出现 —— 两侧是边界（非字母数字）或串首尾。</summary>
    private static bool ContainsWord(string haystack, string needle) {
        var start = 0;
        while (start < haystack.Length) {
            var index = haystack.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            var end = index + needle.Length;
            var leftIsBoundary = index == 0 || !IsWordChar(haystack[index - 1]);
            var rightIsBoundary = end == haystack.Length || !IsWordChar(haystack[end]);
            if (leftIsBoundary && rightIsBoundary) return true;
            start = index + 1;
        }
        return false;
    }

    // 下划线是 snake_case 的分词符（gh_pr_view 的 pr、file_delete 的 delete 都是独立词），
    // 不算单词字符 —— 否则两字母查询命中不了 gh_pr_view 这类合法 ID。
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c);

    /// <summary>
    /// 条目的任一写法命中关键词 —— 规范 ID、node.yaml 声明的别名、以及全名/短名/同义词。
    /// <para>少了最后一层，<c>jcc tool find rm</c> 会是 0 命中：<c>rm</c> 既不是哪个 ID 的子串，
    /// 也不在 node.yaml 的 aliases 里，但它确实就是「删文件」。</para>
    /// </summary>
    private static bool MatchesEntry(string groupId, CliToolEntry entry, string term) =>
        Contains(entry.Id, term)
        || entry.Aliases.Any(alias => Contains(alias, term))
        || (!string.IsNullOrWhiteSpace(entry.Description) && Contains(entry.Description, term))
        || ToolAliasTable.AliasesOf(groupId, entry.Id).Any(alias => Contains(alias, term));

    /// <summary>
    /// 关键词**等于**某个写法（而不是恰好是它的子串）—— 用来把真命中排在噪音前面。
    /// </summary>
    private static bool MatchesEntryExactly(string groupId, CliToolEntry entry, string term) =>
        NameEquals(entry.Id, term)
        || entry.Aliases.Any(alias => NameEquals(alias, term))
        || ToolAliasTable.AliasesOf(groupId, entry.Id).Any(alias => NameEquals(alias, term));

    private static bool NameEquals(string candidate, string term) =>
        string.Equals(candidate, term, StringComparison.OrdinalIgnoreCase);
}
