namespace JoinCode.Abstractions.Models.Skill;

/// <summary>
/// 技能名相近建议 — 技能工具报错与 /skills 未知名称共用同一评分规则（包含关系优先，其次编辑距离 ≤2）。
/// </summary>
public static class SkillNameSuggester {
    /// <summary>按相近度返回候选技能名（最多 <paramref name="max"/> 个）。</summary>
    /// <param name="query">用户输入的名称（可带前导 /）。</param>
    /// <param name="candidates">可用技能名集合。</param>
    /// <param name="max">最多返回数量。</param>
    public static IReadOnlyList<string> Suggest(string query, IEnumerable<string> candidates, int max = 3) {
        var normalized = query.Trim().TrimStart('/').ToLowerInvariant();
        if (normalized.Length == 0) return Array.Empty<string>();

        return candidates
            .Select(name => (Name: name, Score: Score(normalized, name.ToLowerInvariant())))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(x => x.Name)
            .ToList();
    }

    private static int Score(string query, string candidate) {
        if (candidate.Equals(query, StringComparison.Ordinal)) return 120;
        if (candidate.StartsWith(query, StringComparison.Ordinal)) return 100;
        if (candidate.Contains(query, StringComparison.Ordinal)) return 80;
        if (query.Contains(candidate, StringComparison.Ordinal)) return 60;
        var distance = EditDistance(query, candidate);
        return distance <= 2 ? 50 - distance : 0;
    }

    private static int EditDistance(string a, string b) {
        var dp = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) dp[j] = j;
        for (var i = 1; i <= a.Length; i++) {
            var prev = dp[0];
            dp[0] = i;
            for (var j = 1; j <= b.Length; j++) {
                var temp = dp[j];
                dp[j] = Math.Min(Math.Min(dp[j] + 1, dp[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = temp;
            }
        }
        return dp[b.Length];
    }
}
