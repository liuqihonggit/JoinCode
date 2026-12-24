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

        if (File.Exists(fullTarget) && IsSolutionTarget(fullTarget)) {
            AddOmittedTestProjects(projects, fullTarget);
        }

        if (!string.IsNullOrWhiteSpace(scope)) {
            var fullScope = Path.GetFullPath(scope);
            projects = projects.Where(p => p.StartsWith(fullScope, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return projects.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsSolutionTarget(string path) {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".slnx" || ext == ".sln";
    }

    /// <summary>
    /// 主 slnx 未纳入全部测试项目，但测试调用决定 test-only 分类；补充同仓单元测试项目避免误报 dead。
    /// </summary>
    private static void AddOmittedTestProjects(List<string> projects, string solutionPath) {
        var solutionDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? string.Empty;
        var repoRoot = FindRepoRoot(solutionDir);
        if (repoRoot is null) return;
        var known = new HashSet<string>(projects, StringComparer.OrdinalIgnoreCase);
        var topDirs = projects
            .Select(p => Path.GetRelativePath(repoRoot, p).Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var topDir in topDirs) {
            var root = Path.Combine(repoRoot, topDir);
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)) {
                var full = Path.GetFullPath(file);
                if (known.Contains(full) || HasExcludedSegment(root, file) || !IsTestProjectFile(full)) continue;
                projects.Add(full);
                known.Add(full);
            }
        }
    }

    private static string? FindRepoRoot(string startDir) {
        var dir = startDir;
        while (!string.IsNullOrEmpty(dir)) {
            if (File.Exists(Path.Combine(dir, "Directory.Build.props"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        return null;
    }

    private static bool HasExcludedSegment(string root, string file) {
        var relative = Path.GetRelativePath(root, file);
        var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        return segments.Take(segments.Length - 1).Any(s => ExcludedDirectoryNames.Contains(s));
    }

    private static bool IsTestProjectFile(string projectPath) {
        try {
            var text = File.ReadAllText(projectPath);
            return Regex.IsMatch(text, @"<ProjectType>\s*test\s*</ProjectType>", RegexOptions.IgnoreCase);
        } catch {
            return false;
        }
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