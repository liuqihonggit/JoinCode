namespace Tools.Handlers;

/// <summary>
/// 删除路径黑名单 — ADR 0213：系统盘根、Windows/Program Files、用户主目录敏感子目录、.git、数据库文件默认禁止删除。
/// <para>只作用于结构化删除工具（delete_path / file_delete）；shell 删除仍由危险分级与 DeletionHardGate 兜底。</para>
/// </summary>
internal static class DeletionPathPolicy {
    private static readonly string[] SensitiveUserSubdirectories = [
        "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "AppData",
    ];

    private static readonly FrozenSet<string> DatabaseExtensions = new[] {
        ".mdf", ".ldf", ".sqlite", ".sqlite3", ".db",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>评估路径是否命中删除黑名单；命中返回原因，放行返回 null。</summary>
    /// <param name="path">已解析的绝对路径。</param>
    /// <param name="projectRoot">项目根；非空时编译产物豁免只适用于项目内路径。</param>
    /// <returns>拒绝原因；放行返回 null。</returns>
    internal static string? Evaluate(string path, string? projectRoot = null) {
        if (!FeatureFlagCatalog.GetBool("DeletionProtectSystemPaths")) return null;
        if (string.IsNullOrWhiteSpace(path)) return null;

        string fullPath;
        try {
            fullPath = Path.GetFullPath(path);
        } catch {
            return "路径无法规范化，拒绝删除。";
        }

        var driveRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(driveRoot)
            && fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Equals(driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)) {
            return $"拒绝删除盘根 '{driveRoot}'。";
        }

        if (HasGitSegment(fullPath)) {
            return "拒绝删除 .git 目录（版本库元数据）。";
        }

        var extension = Path.GetExtension(fullPath);
        if (DatabaseExtensions.Contains(extension)) {
            return $"拒绝删除数据库文件（{extension}）。";
        }

        // 系统临时目录是合法清理场景（我们的验收/构建产物也在其下）；只跳过系统目录保护，
        // 盘根/.git/数据库文件的检查仍生效。
        var isUnderTemp = IsUnder(fullPath, Path.GetTempPath());
        if (!isUnderTemp) {
            foreach (var root in GetProtectedRoots()) {
                if (IsUnder(fullPath, root)) {
                    return $"拒绝删除受保护系统目录 '{root}' 下的路径。";
                }
            }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile)
                && fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Equals(userProfile.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase)) {
                return "拒绝删除用户主目录根本身。";
            }
        }

        // 编译产物豁免必须晚于受保护路径检查，且只适用于项目根内的构建输出。
        if (DeletionFacts.IsBuildArtifactPath(fullPath, projectRoot)) {
            return null;
        }

        return null;
    }

    private static IEnumerable<string> GetProtectedRoots() {
        var roots = new List<string>();
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile)) {
            foreach (var subdirectory in SensitiveUserSubdirectories) {
                roots.Add(Path.Combine(userProfile, subdirectory));
            }
        }
        return roots;
    }

    private static void AddIfNotEmpty(List<string> roots, string path) {
        if (!string.IsNullOrWhiteSpace(path)) roots.Add(path);
    }

    private static bool IsUnder(string fullPath, string root) {
        if (string.IsNullOrWhiteSpace(root)) return false;
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)) return true;
        return normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasGitSegment(string fullPath) {
        var segments = fullPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(static segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase));
    }
}