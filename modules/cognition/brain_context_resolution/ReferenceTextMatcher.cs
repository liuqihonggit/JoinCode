namespace Core.Context.Resolution;

/// <summary>按职责从 ReferenceResolver.cs 提取。</summary>
internal static class ReferenceTextMatcher {
    private static readonly IReadOnlyDictionary<string, string[]> ExtensionPatterns = LanguageMapCatalog.ExtensionToGlobs;

    internal static List<string> InferGlobPatterns(string description) {
        var patterns = new List<string>();

        // 检查是否有扩展名
        var extension = Path.GetExtension(description);
        if (!string.IsNullOrEmpty(extension) && ExtensionPatterns.TryGetValue(extension, out var extPatterns)) {
            patterns.AddRange(extPatterns);
        } else {
            // 默认搜索常见代码文件
            patterns.Add($"**/*{description}*.cs");
            patterns.Add($"**/*{description}*.ts");
            patterns.Add($"**/*{description}*.js");
            patterns.Add($"**/*{description}*.py");
        }

        return patterns;
    }
    internal static List<string> ExtractKeywords(string relativePath) {
        var span = relativePath.AsSpan();
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < span.Length; i++) {
            if (span[i] is '/' or '\\' or '.' or '_' or '-') {
                if (i > start) parts.Add(span[start..i].ToString());
                start = i + 1;
            }
        }
        if (start < span.Length) parts.Add(span[start..].ToString());

        return parts
            .SelectMany(part => new[] { part }.Concat(SplitCamelCase(part)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
    internal static IEnumerable<string> SplitCamelCase(string input) {
        var words = new List<string>();
        var currentWord = new System.Text.StringBuilder();

        foreach (var c in input) {
            if (char.IsUpper(c) && currentWord.Length > 0) {
                // 使用 Span 避免 ToLowerInvariant 分配
                words.Add(currentWord.ToString());
                currentWord.Clear();
            }
            currentWord.Append(c);
        }

        if (currentWord.Length > 0) {
            words.Add(currentWord.ToString());
        }

        return words;
    }
    internal static double CalculateRelevanceScore(string filePath, string query) {
        var fileName = Path.GetFileNameWithoutExtension(filePath) ?? string.Empty;

        // 使用 OrdinalIgnoreCase 比较避免 ToLowerInvariant 分配
        if (fileName.Equals(query, StringComparison.OrdinalIgnoreCase)) {
            return 1.0;
        }

        // 文件名包含查询 - 使用 Span 和 OrdinalIgnoreCase
        if (ContainsOrdinalIgnoreCase(fileName.AsSpan(), query.AsSpan())) {
            return 0.9;
        }

        // 查询包含文件名
        if (ContainsOrdinalIgnoreCase(query.AsSpan(), fileName.AsSpan())) {
            return 0.8;
        }

        // 计算相似度 — 用 Span + char.ToLowerInvariant 避免两次 ToLowerInvariant 字符串分配
        return CalculateSimilarity(fileName.AsSpan(), query.AsSpan());
    }
    /// <summary>
    /// 使用 OrdinalIgnoreCase 检查 Span 是否包含子串
    /// </summary>
    internal static bool ContainsOrdinalIgnoreCase(ReadOnlySpan<char> source, ReadOnlySpan<char> value) {
        if (value.IsEmpty) return true;
        if (source.IsEmpty) return false;

        for (var i = 0; i <= source.Length - value.Length; i++) {
            if (source.Slice(i, value.Length).Equals(value, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
    internal static double CalculateSimilarity(ReadOnlySpan<char> s1, ReadOnlySpan<char> s2) {
        if (s1.IsEmpty || s2.IsEmpty) {
            return 0.0;
        }

        var longer = s1.Length > s2.Length ? s1 : s2;
        var shorter = s1.Length > s2.Length ? s2 : s1;

        if (longer.IsEmpty) {
            return 1.0;
        }

        var distance = CalculateLevenshteinDistance(longer, shorter);
        return (longer.Length - distance) / (double)longer.Length;
    }
    internal static int CalculateLevenshteinDistance(ReadOnlySpan<char> s1, ReadOnlySpan<char> s2) {
        var n = s1.Length;
        var m = s2.Length;

        if (n == 0) return m;
        if (m == 0) return n;

        var d = new int[n + 1, m + 1];

        for (var i = 0; i <= n; i++) {
            d[i, 0] = i;
        }

        for (var j = 0; j <= m; j++) {
            d[0, j] = j;
        }

        for (var i = 1; i <= n; i++) {
            for (var j = 1; j <= m; j++) {
                var cost = char.ToLowerInvariant(s2[j - 1]) == char.ToLowerInvariant(s1[i - 1]) ? 0 : 1;

                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);
            }
        }

        return d[n, m];
    }
}
