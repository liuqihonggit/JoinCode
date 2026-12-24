namespace JccAuditCli;

/// <summary>
/// 把目标路径与 scope 解析为待分析的项目文件列表。
/// </summary>
internal static class DeadCodeTargetResolver {
    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase) {
        "bin", "obj", "artifacts", ".git", ".xxx",
    };

    /// <summary>
    /// 解析项目路径列表。
    /// </summary>
    /// <param name="targetPath">目标路径（.csproj / .slnx / .sln / 目录）。</param>
    /// <param name="scope">可选的子目录范围。</param>
    /// <returns>排序后的绝对项目路径列表。</returns>
    public static async Task<List<string>> ResolveProjectPathsAsync(string targetPath, string? scope) {
        var fullTarget = Path.GetFullPath(targetPath);
        List<string> projects;
        if (File.Exists(fullTarget)) {
            projects = await ResolveFileTargetAsync(fullTarget).ConfigureAwait(false);
        } else if (Directory.Exists(fullTarget)) {
            projects = ResolveDirectoryTarget(fullTarget);
        } else {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(scope)) {
            var fullScope = Path.GetFullPath(scope);
            projects = projects.Where(p => p.StartsWith(fullScope, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return projects.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static async Task<List<string>> ResolveFileTargetAsync(string path) {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".csproj") return [path];
        if (ext == ".slnx") return await SlnxParser.ParseProjectPaths(path).ConfigureAwait(false);
        if (ext == ".sln") return ParseSlnProjectPaths(path);
        return [];
    }

    private static List<string> ResolveDirectoryTarget(string directory) {
        var root = Path.GetFullPath(directory);
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
        var results = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.csproj", options)) {
            var relative = Path.GetRelativePath(root, file);
            var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            if (segments.Take(segments.Length - 1).Any(s => ExcludedDirectoryNames.Contains(s))) continue;
            results.Add(Path.GetFullPath(file));
        }
        return results;
    }

    private static List<string> ParseSlnProjectPaths(string slnPath) {
        var slnDir = Path.GetDirectoryName(Path.GetFullPath(slnPath)) ?? string.Empty;
        var content = File.ReadAllText(slnPath);
        var matches = Regex.Matches(content, @"Project\(""[^""]+""\)\s*=\s*""[^""]*"",\s*""([^""]+\.csproj)""");
        var results = new List<string>();
        foreach (Match match in matches) {
            var fullPath = Path.GetFullPath(Path.Combine(slnDir, match.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar)));
            if (File.Exists(fullPath)) results.Add(fullPath);
        }
        return results;
    }
}