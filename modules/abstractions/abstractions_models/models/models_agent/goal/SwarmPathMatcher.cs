namespace JoinCode.Abstractions.Models.Goal;

/// <summary>蜂群路径边界匹配器 — 支持 glob（<c>**</c>/<c>*</c>/<c>?</c>）与目录前缀语义。</summary>
public static class SwarmPathMatcher {
    private static readonly TimeSpan RegexTimeout = FeatureFlagCatalog.GetTimeSpan("SwarmFormation.RegexTimeoutMs");

    /// <summary>归一化路径：统一斜杠、去 <c>./</c> 前缀与尾斜杠。</summary>
    public static string Normalize(string path) {
        var p = path.Trim().Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        return p.TrimEnd('/');
    }

    /// <summary>判断目标路径是否在允许集合内且不在禁止集合内（允许集合为空时返回 false）。</summary>
    public static bool IsPathAllowed(string path, IEnumerable<string> allowedPaths, IEnumerable<string> forbiddenPaths) {
        var p = Normalize(path);
        var allowed = allowedPaths.Select(Normalize).Where(x => x.Length > 0).ToList();
        var forbidden = forbiddenPaths.Select(Normalize).Where(x => x.Length > 0).ToList();
        if (forbidden.Any(f => MatchesPattern(f, p)))
            return false;
        return allowed.Any(a => MatchesPattern(a, p));
    }

    /// <summary>判断路径是否匹配模式（目录前缀或 glob）。</summary>
    public static bool MatchesPattern(string pattern, string path) {
        var p = Normalize(pattern);
        var target = Normalize(path);
        if (p.Length == 0 || target.Length == 0) return false;
        if (!HasWildcard(p))
            return string.Equals(target, p, StringComparison.Ordinal)
                || target.StartsWith(p + "/", StringComparison.Ordinal);

        var regex = "^" + ToRegex(p) + "(/.*)?$";
        return System.Text.RegularExpressions.Regex.IsMatch(target, regex,
            System.Text.RegularExpressions.RegexOptions.CultureInvariant, RegexTimeout);
    }

    /// <summary>判断两个模式是否存在重叠（保守判定：可能命中同一路径即视为重叠）。</summary>
    public static bool PatternsOverlap(string patternA, string patternB) {
        var a = Normalize(patternA);
        var b = Normalize(patternB);
        if (a.Length == 0 || b.Length == 0) return false;
        if (string.Equals(a, b, StringComparison.Ordinal)) return true;

        var aExact = !HasWildcard(a);
        var bExact = !HasWildcard(b);
        if (aExact && bExact)
            return a.StartsWith(b + "/", StringComparison.Ordinal) || b.StartsWith(a + "/", StringComparison.Ordinal);
        if (aExact) return MatchesPattern(b, a);
        if (bExact) return MatchesPattern(a, b);

        var (aBase, _) = SplitWildcard(a);
        var (bBase, _) = SplitWildcard(b);
        if (aBase.Length == 0 || bBase.Length == 0) return true;
        return string.Equals(aBase, bBase, StringComparison.Ordinal)
            || aBase.StartsWith(bBase + "/", StringComparison.Ordinal)
            || bBase.StartsWith(aBase + "/", StringComparison.Ordinal);
    }

    /// <summary>判断子模式 <paramref name="child"/> 是否被父模式 <paramref name="parent"/> 覆盖。</summary>
    public static bool IsPatternCovered(string child, string parent) {
        var c = Normalize(child);
        var p = Normalize(parent);
        if (c.Length == 0 || p.Length == 0) return false;
        if (string.Equals(c, p, StringComparison.Ordinal)) return true;
        if (!HasWildcard(p))
            return c.StartsWith(p + "/", StringComparison.Ordinal);
        if (!HasWildcard(c))
            return MatchesPattern(p, c);

        var (pBase, pWild) = SplitWildcard(p);
        var (cBase, _) = SplitWildcard(c);
        if (pWild && pBase.Length > 0)
            return string.Equals(cBase, pBase, StringComparison.Ordinal)
                || cBase.StartsWith(pBase + "/", StringComparison.Ordinal);
        return false;
    }

    private static bool HasWildcard(string p) => p.Contains('*', StringComparison.Ordinal) || p.Contains('?', StringComparison.Ordinal);

    private static (string BasePrefix, bool HasWildcard) SplitWildcard(string p) {
        var idx = p.IndexOfAny(['*', '?']);
        if (idx < 0) return (p, false);
        return (p[..idx].TrimEnd('/'), true);
    }

    private static string ToRegex(string pattern) {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < pattern.Length; i++) {
            var ch = pattern[i];
            if (ch == '*') {
                i = AppendStar(pattern, i, sb);
                continue;
            }
            if (ch == '?') {
                sb.Append("[^/]");
                continue;
            }
            sb.Append(System.Text.RegularExpressions.Regex.Escape(ch.ToString()));
        }
        return sb.ToString();
    }

    private static int AppendStar(string pattern, int index, System.Text.StringBuilder sb) {
        if (index + 1 >= pattern.Length || pattern[index + 1] != '*') {
            sb.Append("[^/]*");
            return index;
        }
        var next = index + 1;
        if (next + 1 < pattern.Length && pattern[next + 1] == '/') {
            sb.Append("(?:.*/)?");
            return next + 1;
        }
        sb.Append(".*");
        return next;
    }
}