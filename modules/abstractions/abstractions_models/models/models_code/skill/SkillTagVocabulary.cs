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

/// <summary>
/// 技能标签词表 — 从已加载技能聚合归一化标签（读侧零模型），供 /skills --tags、搜索键与 --tag 过滤共用。
/// </summary>
public static class SkillTagVocabulary {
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

    private static bool ContainsAll(SkillDefinition skill, IReadOnlyList<string> wanted) {
        var owned = NormalizeTags(skill.Tags);
        return wanted.All(tag => owned.Contains(tag, StringComparer.Ordinal));
    }
}
