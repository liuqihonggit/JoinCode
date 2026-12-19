namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除受保护路径统一判定 — <see cref="DeletionHardGate"/> 与 <c>DeletionPathPolicy</c> 的单一数据源（ADR 0228）。
/// <para>
/// 从 <see cref="DeletionGuardRules"/> 读取黑名单；系统临时目录豁免规则也在此统一，避免 shell 硬闸与
/// 结构化删除工具各维护一套路径判断而口径漂移。命中返回原因，放行返回 <see langword="null"/>。
/// </para>
/// </summary>
public static class DeletionProtectedPathEvaluator {
    /// <summary>评估单个绝对/相对路径是否命中删除黑名单。</summary>
    /// <param name="path">待评估路径。</param>
    /// <param name="rules">规则集；null 时用 <see cref="DeletionGuardRules.Default"/>。</param>
    /// <param name="protectSystemPaths">防护总开关；false 时直接放行。</param>
    /// <param name="exemptSystemTemp">是否允许系统临时目录跳过系统目录保护（盘根/.git/数据库仍生效）。</param>
    /// <returns>拒绝原因；放行返回 null。</returns>
    public static string? Evaluate(
        string path,
        DeletionGuardRules? rules = null,
        bool protectSystemPaths = true,
        bool exemptSystemTemp = true) {
        if (!protectSystemPaths) return null;
        if (string.IsNullOrWhiteSpace(path)) return null;
        rules ??= DeletionGuardRules.Default;

        string fullPath;
        try {
            fullPath = Path.GetFullPath(path);
        } catch {
            return "路径无法规范化，拒绝删除。";
        }

        var driveRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(driveRoot) && IsSamePath(fullPath, driveRoot)) {
            return $"拒绝删除盘根 '{driveRoot}'。";
        }

        var denySegment = FindDenySegment(fullPath, rules);
        if (denySegment is not null) {
            return denySegment.Equals(".git", StringComparison.OrdinalIgnoreCase)
                ? "拒绝删除 .git 目录（版本库元数据）。"
                : $"拒绝删除受保护目录段 '{denySegment}'。";
        }

        var extension = Path.GetExtension(fullPath);
        if (extension.Length > 0 && rules.DatabaseExtensions.Contains(extension)) {
            return $"拒绝删除数据库文件（{extension}）。";
        }

        var isUnderTemp = exemptSystemTemp
            && rules.ExemptSystemRootsUnderTemp
            && IsUnder(fullPath, Path.GetTempPath());
        if (!isUnderTemp) {
            var protectedRoot = FindProtectedRoot(fullPath, rules);
            if (protectedRoot is not null) {
                return $"拒绝删除受保护系统目录 '{protectedRoot}' 下的路径。";
            }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile) && IsSamePath(fullPath, userProfile)) {
                return "拒绝删除用户主目录根本身。";
            }
        }

        return null;
    }

    private static string? FindDenySegment(string fullPath, DeletionGuardRules rules) {
        var segments = fullPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments) {
            if (rules.DenySegments.Contains(segment)) return segment;
        }
        return null;
    }

    private static string? FindProtectedRoot(string fullPath, DeletionGuardRules rules) {
        var roots = new List<string>();
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddIfNotEmpty(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile)) {
            foreach (var subdirectory in rules.SensitiveUserSubdirectories) {
                roots.Add(Path.Combine(userProfile, subdirectory));
            }
        }
        return roots.FirstOrDefault(root => IsUnder(fullPath, root));
    }

    private static void AddIfNotEmpty(List<string> roots, string path) {
        if (!string.IsNullOrWhiteSpace(path)) roots.Add(path);
    }

    private static bool IsSamePath(string fullPath, string root) =>
        fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Equals(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string fullPath, string root) {
        if (string.IsNullOrWhiteSpace(root)) return false;
        string normalizedRoot;
        try {
            normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        } catch {
            return false;
        }
        var normalizedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)) return true;
        return normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}