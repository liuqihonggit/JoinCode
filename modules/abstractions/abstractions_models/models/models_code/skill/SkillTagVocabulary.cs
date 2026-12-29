namespace JoinCode.Abstractions.Models.Skill;

/// <summary>技能标签词表条目 — 归一化标签、使用次数与携带该标签的技能名。</summary>
public sealed record SkillTagCount {
    /// <summary>归一化后的标签（小写、去空白）。</summary>
    public required string Tag { get; init; }

    /// <summary>使用该标签的技能数量（同一技能内重复书写的标签只计一次）。</summary>
    public required int Count { get; init; }

    /// <summary>携带该标签的技能名（去重并按字母序排列）。</summary>
    public required IReadOnlyList<string> SkillNames { get; init; }
}

/// <summary>疑似重复标签的合并建议 — 建议保留项、冗余项与判定原因。</summary>
public sealed record SkillTagMergeSuggestion {
    /// <summary>建议保留的标签（使用次数多者优先）。</summary>
    public required string PreferredTag { get; init; }

    /// <summary>建议合并掉的标签。</summary>
    public required string RedundantTag { get; init; }

    /// <summary>冗余标签的使用次数。</summary>
    public required int RedundantCount { get; init; }

    /// <summary>判定原因（写法差异或拼写相近）。</summary>
    public required string Reason { get; init; }
}

/// <summary>
/// 技能标签词表 — 从已加载技能聚合归一化标签（读侧零模型），供 /skills --tags、搜索键与 --tag 过滤共用。
/// </summary>
public static class SkillTagVocabulary {
    /// <summary>写入技能标签时给模型的固定约束文案（系统提醒与 skill_list 共用）。</summary>
    public const string TagWritingGuidance =
        "新建或修改技能文件 SKILL.md 的 tags 时，必须优先复用上述词表标签，不要为已有标签另造同义词；词表无贴切标签时才新增，并在回复中说明原因。完整词表可用 /skills --tags 查看。";

    /// <summary>归一化单个标签（trim + 转小写）；空白返回 null。</summary>
    /// <param name="tag">原始标签。</param>
    /// <returns>归一化标签；无有效内容时为 null。</returns>
    public static string? Normalize(string? tag)
        => string.IsNullOrWhiteSpace(tag) ? null : tag.Trim().ToLowerInvariant();

    /// <summary>归一化标签序列：trim、转小写、去空、去重，保持首次出现顺序。</summary>
    /// <param name="tags">原始标签集合。</param>
    /// <returns>归一化后的标签列表。</returns>
    public static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags) {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in tags) {
            var normalized = Normalize(raw);
            if (normalized is null || !seen.Add(normalized)) continue;
            result.Add(normalized);
        }
        return result;
    }

    /// <summary>聚合词表：按使用次数降序、标签字母序排列。</summary>
    /// <param name="skills">已加载的技能定义。</param>
    /// <returns>词表条目列表。</returns>
    public static IReadOnlyList<SkillTagCount> Build(IEnumerable<SkillDefinition> skills) {
        return [.. skills
            .SelectMany(skill => NormalizeTags(skill.Tags).Select(tag => (Tag: tag, Skill: skill.Name)))
            .GroupBy(x => x.Tag, StringComparer.Ordinal)
            .Select(group => new SkillTagCount {
                Tag = group.Key,
                Count = group.Count(),
                SkillNames = [.. group.Select(x => x.Skill)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)],
            })
            .OrderByDescending(entry => entry.Count)
            .ThenBy(entry => entry.Tag, StringComparer.Ordinal)];
    }

    /// <summary>筛选同时带有全部指定标签的技能（AND，忽略大小写）；空标签集返回原集合。</summary>
    /// <param name="skills">候选技能。</param>
    /// <param name="tags">要求同时具备的标签。</param>
    /// <returns>命中的技能列表。</returns>
    public static IReadOnlyList<SkillDefinition> Filter(IEnumerable<SkillDefinition> skills, IReadOnlyList<string> tags) {
        var wanted = NormalizeTags(tags);
        var materialized = skills as IReadOnlyList<SkillDefinition> ?? [.. skills];
        if (wanted.Count == 0) return materialized;
        return [.. materialized.Where(skill => ContainsAll(skill, wanted))];
    }

    /// <summary>未知标签的相近建议（复用 <see cref="SkillNameSuggester"/> 评分）。</summary>
    /// <param name="query">用户输入的标签。</param>
    /// <param name="tags">可用标签集合。</param>
    /// <param name="max">最多返回数量。</param>
    /// <returns>相近标签列表。</returns>
    public static IReadOnlyList<string> Suggest(string query, IEnumerable<string> tags, int max = 3)
        => SkillNameSuggester.Suggest(query, tags, max);

    /// <summary>生成条目搜索文本 — 徽章、描述与归一化标签以空格拼接，空白段忽略。</summary>
    /// <param name="badge">来源徽章（内置 / 用户 / 自定义命令）。</param>
    /// <param name="description">条目描述。</param>
    /// <param name="tags">条目标签；可为空。</param>
    /// <returns>供选择器关键字过滤的搜索文本。</returns>
    public static string BuildSearchText(string badge, string? description, IEnumerable<string>? tags) {
        var parts = new List<string> { badge };
        if (!string.IsNullOrWhiteSpace(description)) parts.Add(description);
        if (tags is not null) parts.AddRange(NormalizeTags(tags));
        return string.Join(' ', parts);
    }

    /// <summary>生成技能搜索文本 — 名称、描述与归一化标签。</summary>
    /// <param name="skill">技能定义。</param>
    /// <returns>供关键字匹配的搜索文本。</returns>
    public static string BuildSkillSearchText(SkillDefinition skill) {
        var parts = new List<string> { skill.Name };
        if (!string.IsNullOrWhiteSpace(skill.Description)) parts.Add(skill.Description);
        parts.AddRange(NormalizeTags(skill.Tags));
        return string.Join(' ', parts);
    }

    /// <summary>统一搜索匹配 — 关键字按空白切词，逐词不区分大小写子串匹配（AND）。</summary>
    /// <param name="searchText">搜索文本。</param>
    /// <param name="keyword">用户输入的关键字；为空视为匹配。</param>
    /// <returns>全部词命中返回 true。</returns>
    public static bool MatchesSearch(string searchText, string? keyword) {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var tokens = keyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return true;
        return tokens.All(token => searchText.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>截断显示技能名列表 — 超过上限时追加 `… 等 N 个`。</summary>
    /// <param name="names">技能名列表。</param>
    /// <param name="maxNames">最多原样显示的个数。</param>
    /// <returns>用于单行展示的文本。</returns>
    public static string FormatSkillNames(IReadOnlyList<string> names, int maxNames = 5) {
        if (maxNames <= 0) return $"… 等 {names.Count} 个";
        if (names.Count <= maxNames) return string.Join("、", names);
        return string.Join("、", names.Take(maxNames)) + $"… 等 {names.Count} 个";
    }

    /// <summary>生成紧凑词表摘要 — `office(6)、docx(1)…`，超过上限标注总标签数。</summary>
    /// <param name="vocabulary">标签词表。</param>
    /// <param name="maxTags">最多列出的标签数。</param>
    /// <returns>单行词表摘要。</returns>
    public static string BuildCompactVocabulary(IReadOnlyList<SkillTagCount> vocabulary, int maxTags = 20) {
        if (vocabulary.Count == 0) return string.Empty;
        var text = string.Join("、", vocabulary.Take(maxTags).Select(v => $"{v.Tag}({v.Count})"));
        return vocabulary.Count <= maxTags ? text : $"{text}… 共 {vocabulary.Count} 个标签";
    }

    /// <summary>生成给模型的受控词表引导行（词表摘要 + 写入指令）；没有标签时返回空。</summary>
    /// <param name="skills">已加载技能集合。</param>
    /// <param name="maxTags">最多列出的标签数。</param>
    /// <returns>引导文本行。</returns>
    public static IReadOnlyList<string> BuildGuidanceLines(IReadOnlyList<SkillDefinition> skills, int maxTags = 20)
        => BuildGuidanceLines(Build(skills), maxTags);

    /// <summary>生成给模型的受控词表引导行（词表摘要 + 写入指令）；没有标签时返回空。</summary>
    /// <param name="vocabulary">已聚合的标签词表。</param>
    /// <param name="maxTags">最多列出的标签数。</param>
    /// <returns>引导文本行。</returns>
    public static IReadOnlyList<string> BuildGuidanceLines(IReadOnlyList<SkillTagCount> vocabulary, int maxTags = 20) {
        if (vocabulary.Count == 0) return Array.Empty<string>();
        return [
            "标签词表（写技能 tags 时优先复用）：" + BuildCompactVocabulary(vocabulary, maxTags),
            TagWritingGuidance,
        ];
    }

    /// <summary>确定性查找疑似重复标签（分隔符/单复数写法差异与编辑距离 1 的拼写差异）；零模型调用。</summary>
    /// <param name="vocabulary">标签词表。</param>
    /// <param name="max">最多返回的建议数。</param>
    /// <returns>按保留项使用次数降序排列的合并建议。</returns>
    public static IReadOnlyList<SkillTagMergeSuggestion> FindMergeSuggestions(IReadOnlyList<SkillTagCount> vocabulary, int max = 10) {
        if (vocabulary.Count < 2 || max <= 0) return Array.Empty<SkillTagMergeSuggestion>();

        var suggestions = new List<SkillTagMergeSuggestion>();
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        CollectCanonicalSuggestions(vocabulary, suggestions, seenPairs);
        CollectTypoSuggestions(vocabulary, suggestions, seenPairs);
        return [.. suggestions
            .OrderByDescending(s => CountOf(vocabulary, s.PreferredTag))
            .ThenByDescending(s => s.RedundantCount)
            .ThenBy(s => s.PreferredTag, StringComparer.Ordinal)
            .ThenBy(s => s.RedundantTag, StringComparer.Ordinal)
            .Take(max)];
    }

    private static int CountOf(IReadOnlyList<SkillTagCount> vocabulary, string tag) {
        for (var i = 0; i < vocabulary.Count; i++) {
            if (string.Equals(vocabulary[i].Tag, tag, StringComparison.Ordinal)) return vocabulary[i].Count;
        }
        return 0;
    }

    private static void CollectCanonicalSuggestions(IReadOnlyList<SkillTagCount> vocabulary, List<SkillTagMergeSuggestion> suggestions, HashSet<string> seenPairs) {
        var buckets = new Dictionary<string, List<SkillTagCount>>(StringComparer.Ordinal);
        foreach (var item in vocabulary) {
            AddBucket(buckets, CanonicalTagKey(item.Tag), item);
        }
        foreach (var bucket in buckets.Values) {
            if (bucket.Count < 2) continue;
            var ordered = bucket.OrderByDescending(x => x.Count).ThenBy(x => x.Tag, StringComparer.Ordinal).ToList();
            for (var i = 1; i < ordered.Count; i++) {
                AddSuggestion(suggestions, seenPairs, ordered[0], ordered[i], "写法差异（分隔符/单复数）");
            }
        }
    }

    private static void CollectTypoSuggestions(IReadOnlyList<SkillTagCount> vocabulary, List<SkillTagMergeSuggestion> suggestions, HashSet<string> seenPairs) {
        var buckets = new Dictionary<string, List<SkillTagCount>>(StringComparer.Ordinal);
        foreach (var item in vocabulary) {
            RegisterEdits(buckets, item);
        }
        foreach (var bucket in buckets.Values) {
            CollectBucketPairs(bucket, suggestions, seenPairs);
        }
    }

    private static void RegisterEdits(Dictionary<string, List<SkillTagCount>> buckets, SkillTagCount item) {
        var tag = item.Tag;
        if (tag.Length < 3) return;
        AddBucket(buckets, tag, item);
        if (tag.Length < 4) return;
        for (var i = 0; i < tag.Length; i++) {
            AddBucket(buckets, tag.Remove(i, 1), item);
        }
    }

    private static void CollectBucketPairs(List<SkillTagCount> bucket, List<SkillTagMergeSuggestion> suggestions, HashSet<string> seenPairs) {
        for (var i = 0; i < bucket.Count; i++) {
            for (var j = i + 1; j < bucket.Count; j++) {
                AddTypoPairIfSimilar(bucket[i], bucket[j], suggestions, seenPairs);
            }
        }
    }

    private static void AddTypoPairIfSimilar(SkillTagCount a, SkillTagCount b, List<SkillTagMergeSuggestion> suggestions, HashSet<string> seenPairs) {
        if (string.Equals(a.Tag, b.Tag, StringComparison.Ordinal)) return;
        if (string.Equals(CanonicalTagKey(a.Tag), CanonicalTagKey(b.Tag), StringComparison.Ordinal)) return;
        // 单字符增删只对较长标签生效（≥5）：避免把 xls 与 xlsx 这类既有独立格式词误判为拼写错误
        if (Math.Abs(a.Tag.Length - b.Tag.Length) == 1 && Math.Min(a.Tag.Length, b.Tag.Length) < 5) return;
        if (!IsWithinOneEdit(a.Tag, b.Tag)) return;
        AddSuggestion(suggestions, seenPairs, a, b, "拼写相近（编辑距离 1）");
    }

    private static void AddBucket(Dictionary<string, List<SkillTagCount>> buckets, string key, SkillTagCount item) {
        if (!buckets.TryGetValue(key, out var list)) {
            list = [];
            buckets[key] = list;
        }
        if (!list.Any(existing => ReferenceEquals(existing, item))) list.Add(item);
    }

    private static void AddSuggestion(List<SkillTagMergeSuggestion> suggestions, HashSet<string> seenPairs, SkillTagCount a, SkillTagCount b, string reason) {
        var pairKey = string.CompareOrdinal(a.Tag, b.Tag) < 0 ? $"{a.Tag}\u0001{b.Tag}" : $"{b.Tag}\u0001{a.Tag}";
        if (!seenPairs.Add(pairKey)) return;

        var preferA = a.Count > b.Count || (a.Count == b.Count && string.CompareOrdinal(a.Tag, b.Tag) <= 0);
        var preferred = preferA ? a : b;
        var redundant = preferA ? b : a;
        suggestions.Add(new SkillTagMergeSuggestion {
            PreferredTag = preferred.Tag,
            RedundantTag = redundant.Tag,
            RedundantCount = redundant.Count,
            Reason = reason,
        });
    }

    private static string CanonicalTagKey(string tag) {
        var chars = tag.Where(c => c is not ('-' or '_' or ' ')).ToArray();
        if (chars.Length > 3 && chars[^1] == 's') return new string(chars, 0, chars.Length - 1);
        return new string(chars);
    }

    private static bool IsWithinOneEdit(string a, string b) {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        if (a.Length == b.Length) return CountDifferences(a, b) <= 1;
        var shorter = a.Length < b.Length ? a : b;
        var longer = a.Length < b.Length ? b : a;
        return IsSingleInsertion(shorter, longer);
    }

    private static int CountDifferences(string a, string b) {
        var differences = 0;
        for (var i = 0; i < a.Length; i++) {
            if (a[i] != b[i]) differences++;
        }
        return differences;
    }

    private static bool IsSingleInsertion(string shorter, string longer) {
        var i = 0;
        var j = 0;
        var skipped = false;
        while (i < shorter.Length && j < longer.Length) {
            if (shorter[i] == longer[j]) {
                i++;
                j++;
                continue;
            }
            if (skipped) return false;
            skipped = true;
            j++;
        }
        return true;
    }

    private static bool ContainsAll(SkillDefinition skill, IReadOnlyList<string> wanted) {
        var owned = NormalizeTags(skill.Tags);
        return wanted.All(tag => owned.Contains(tag, StringComparer.Ordinal));
    }
}
