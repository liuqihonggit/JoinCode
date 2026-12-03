namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 路径验证器实现
/// </summary>
[Register(typeof(IPathValidator), ServiceLifetime.Singleton)]
public sealed partial class PathValidator : ServiceEntity, IPathValidator {
    // 路径逃逸模式字典（规则数据见 resources/guard/path_validation.yml）
    private static FrozenDictionary<string, string> PathEscapePatterns => PathValidationData.Default.EscapePatterns;

    // 危险系统目录前缀（规则数据见 resources/guard/path_validation.yml）
    // 仅具体系统目录，盘符根 C:\ D:\ E:\ 和 Unix 根 / 不在此列，
    // 否则会拦截工作区内合法绝对路径；工作区外路径由 IsPathWithinWorkspace 把关
    private static FrozenSet<string> DangerousPathPrefixes => PathValidationData.Default.DangerousPrefixes;

    /// <inheritdoc />
    public ValidationResult ValidatePaths(ShellCommand command, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(workingDirectory)) {
            return ValidationResult.Invalid("Working directory is not specified");
        }

        var normalizedWorkingDir = NormalizePath(workingDirectory);

        foreach (var path in command.ReferencedPaths) {
            // 检查路径逃逸模式
            foreach (var pattern in PathEscapePatterns) {
                if (path.Contains(pattern.Key, StringComparison.OrdinalIgnoreCase)) {
                    return ValidationResult.Invalid(
                        $"Path '{path}' contains escape pattern: {pattern.Value}");
                }
            }

            // 检查是否为危险绝对路径
            if (IsDangerousAbsolutePath(path)) {
                return ValidationResult.Invalid(
                    $"Path '{path}' references a dangerous system location");
            }

            // 检查是否在工作区内
            if (!IsPathWithinWorkspace(path, normalizedWorkingDir)) {
                return ValidationResult.Invalid(
                    $"Path '{path}' is outside the working directory '{workingDirectory}'");
            }
        }

        return ValidationResult.Valid();
    }

    /// <inheritdoc />
    public bool IsPathWithinWorkspace(string path, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(workingDirectory)) {
            return false;
        }

        var normalizedWorkingDir = NormalizePath(workingDirectory);

        // 如果是相对路径，先与工作目录组合，再解析
        string normalizedPath;
        if (!IsAbsolutePath(path)) {
            // 使用 Path.Combine 将相对路径与工作目录组合
            var combinedPath = Path.Combine(normalizedWorkingDir, path);
            normalizedPath = NormalizePathWithBase(combinedPath);
        } else {
            normalizedPath = NormalizePath(path);
        }

        // 确保路径以工作目录开头
        return normalizedPath.StartsWith(normalizedWorkingDir, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDangerousAbsolutePath(string path) {
        if (string.IsNullOrWhiteSpace(path)) {
            return false;
        }

        return DangerousPathPrefixes.Any(prefix =>
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAbsolutePath(string path) {
        if (string.IsNullOrWhiteSpace(path)) {
            return false;
        }

        // Windows 绝对路径
        if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') {
            return true;
        }

        // Unix 绝对路径
        if (path.StartsWith('/')) {
            return true;
        }

        return false;
    }

    private static string NormalizePath(string path, ILogger? logger = null) {
        if (string.IsNullOrWhiteSpace(path)) {
            return path;
        }

        // 统一使用系统路径分隔符
        var normalized = path.Replace('/', Path.DirectorySeparatorChar)
                             .Replace('\\', Path.DirectorySeparatorChar);

        // 移除末尾的路径分隔符（除了根路径）
        if (normalized.Length > 1 &&
            (normalized.EndsWith(Path.DirectorySeparatorChar) ||
             normalized.EndsWith('/'))) {
            normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, '/');
        }

        // 解析 . 和 ..
        try {
            normalized = Path.GetFullPath(normalized);
        } catch (Exception ex) {
            // 如果无法解析，返回原路径（如路径格式无效）
            logger?.LogWarning(ex, "Path normalization failed for '{Normalized}'", normalized);
        }

        return normalized;
    }

    /// <summary>
    /// 使用基础路径规范化路径（用于已经组合好的路径）
    /// </summary>
    private static string NormalizePathWithBase(string path, ILogger? logger = null) {
        if (string.IsNullOrWhiteSpace(path)) {
            return path;
        }

        // 统一使用系统路径分隔符
        var normalized = path.Replace('/', Path.DirectorySeparatorChar)
                             .Replace('\\', Path.DirectorySeparatorChar);

        // 移除末尾的路径分隔符（除了根路径）
        if (normalized.Length > 1 &&
            (normalized.EndsWith(Path.DirectorySeparatorChar) ||
             normalized.EndsWith('/'))) {
            normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, '/');
        }

        // 解析 . 和 ..
        try {
            normalized = Path.GetFullPath(normalized);
        } catch (Exception ex) {
            // 如果无法解析，返回原路径（如路径格式无效）
            logger?.LogWarning(ex, "Path normalization failed for '{Normalized}'", normalized);
        }

        return normalized;
    }
}