
namespace Core.Permission;

/// <summary>
/// 权限检查上下文 — 在中间件管道中传递权限检查所需的所有数据
/// </summary>
public sealed class PermissionCheckContext {
    /// <summary>
    /// 要检查权限的工具名称
    /// </summary>
    public required string ToolName { get; init; }

    /// <summary>
    /// 工具调用参数
    /// </summary>
    public Dictionary<string, JsonElement> Arguments { get; init; } = [];

    /// <summary>
    /// 当前权限模式
    /// </summary>
    public required PermissionMode CurrentMode { get; init; }

    /// <summary>
    /// 权限配置 — 中间件从中读取规则和模式定义
    /// </summary>
    public required PermissionConfig Config { get; init; }

    /// <summary>
    /// 自动批准的工具名集合 — 由 PermissionChecker 维护的可变状态
    /// </summary>
    public required HashSet<string> AutoApprovedTools { get; init; }

    /// <summary>
    /// 自动拒绝的工具名集合 — 由 PermissionChecker 维护的可变状态
    /// </summary>
    public required HashSet<string> AutoRejectedTools { get; init; }

    /// <summary>
    /// 当前子代理允许的工具白名单 — 来自 SubAgentContext；空集合表示无白名单限制
    /// </summary>
    public IReadOnlySet<string> AllowedTools { get; init; } = FrozenSet<string>.Empty;

    /// <summary>
    /// 当前子代理拒绝的工具集合 — 来自 SubAgentContext；空集合表示无代理级拒绝
    /// </summary>
    public IReadOnlySet<string> DeniedTools { get; init; } = FrozenSet<string>.Empty;

    /// <summary>
    /// 权限检查结果 — 由中间件设置，非 null 时表示已做出决策
    /// </summary>
    public ToolPermissionCheckResult? Result { get; set; }

    /// <summary>
    /// 权限决策轨迹 — 记录命中的预检 id、矩阵单元与删除分支动作（DSG062 P1-3 / TASK317），供测试与诊断断言。
    /// </summary>
    public List<string> PermissionDecisionTrace { get; } = [];

    /// <summary>
    /// 从工具参数中提取路径
    /// </summary>
    public static string? ExtractPathFromArguments(Dictionary<string, JsonElement> arguments) {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.TryGetValue("file_path", out var filePathEl) && filePathEl.ValueKind == JsonValueKind.String)
            return filePathEl.GetString();

        if (arguments.TryGetValue("path", out var pathEl) && pathEl.ValueKind == JsonValueKind.String)
            return pathEl.GetString();

        return null;
    }

    /// <summary>
    /// 检查是否为文件读取工具（含搜索工具，对齐 TS GrepTool/GlobTool 也走 checkReadPermissionForTool）
    /// </summary>
    public static bool IsFileReadTool(string toolName) {
        return string.Equals(toolName, FileToolNameEnumConstants.FileRead, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(toolName, SearchToolNameEnumConstants.Grep, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(toolName, SearchToolNameEnumConstants.Glob, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 检查是否为文件写入/编辑工具
    /// </summary>
    public static bool IsFileWriteTool(string toolName) {
        return string.Equals(toolName, FileToolNameEnumConstants.FileWrite, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(toolName, FileToolNameEnumConstants.FileEdit, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(toolName, FileToolNameEnumConstants.FileEditRegex, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 检查是否为 WebFetch 工具
    /// </summary>
    public static bool IsWebFetchTool(string toolName)
        => string.Equals(toolName, WebToolNameEnumConstants.WebFetch, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 检查是否为 Config GET 操作 — 对齐 TS 版 ConfigTool.checkPermissions
    /// </summary>
    public static bool IsConfigGetOperation(string toolName, Dictionary<string, JsonElement>? arguments) {
        if (string.Equals(toolName, ConfigToolNameEnumConstants.ConfigGet, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(toolName, ConfigToolNameEnumConstants.ConfigList, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(toolName, ConfigToolNameEnumConstants.Config, StringComparison.OrdinalIgnoreCase)) {
            if (arguments == null || !arguments.TryGetValue("value", out var valueEl))
                return true;
            if (valueEl.ValueKind == JsonValueKind.Null || valueEl.ValueKind == JsonValueKind.Undefined)
                return true;
            return false;
        }

        return false;
    }

    /// <summary>
    /// 使用配置中的模式定义检查工具是否匹配某个操作类型
    /// </summary>
    public bool MatchesOperationType(string toolName, List<OperationPattern> patterns) {
        for (var i = 0; i < patterns.Count; i++) {
            if (MatchesPattern(toolName, patterns[i].Pattern, patterns[i].PatternType))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 检查是否为写入操作
    /// </summary>
    public bool IsWriteOperation(string toolName)
        => MatchesOperationType(toolName, Config.WriteOperationPatterns);

    /// <summary>
    /// 检查是否为读取操作
    /// </summary>
    public bool IsReadOperation(string toolName)
        => MatchesOperationType(toolName, Config.ReadOperationPatterns);

    /// <summary>
    /// 检查是否为 Shell 操作
    /// </summary>
    public bool IsShellOperation(string toolName)
        => MatchesOperationType(toolName, Config.ShellOperationPatterns);

    /// <summary>
    /// 是否为 delete_path 的只读预览（<c>dry_run=true</c>）—— 只枚举与计量，不删除任何目标。
    /// <para>预览被当成危险删除问一遍、或在非交互环境被自动拒绝，用户就永远看不到「会删什么」；
    /// 判定放在这里，权限链与删除防护链共用同一份口径。</para>
    /// </summary>
    public static bool IsDeletePathPreview(string toolName, IReadOnlyDictionary<string, JsonElement>? arguments) =>
        string.Equals(toolName, FileToolNameEnumConstants.DeletePath, StringComparison.OrdinalIgnoreCase)
        && arguments is not null
        && arguments.TryGetValue("dry_run", out var dryRun)
        && dryRun.ValueKind == JsonValueKind.True;

    /// <summary>
    /// 检查路径是否为敏感路径
    /// </summary>
    public static bool IsSensitivePath(string path, List<SensitivePathPattern> patterns) {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var fullPath = Path.GetFullPath(path);

        for (var i = 0; i < patterns.Count; i++) {
            var pattern = patterns[i];
            var resolvedPath = pattern.PathType == PathType.SpecialFolder
                ? ResolveSpecialFolder(pattern.Path)
                : pattern.Path;

            if (string.IsNullOrEmpty(resolvedPath))
                continue;

            switch (pattern.PathType) {
                case PathType.Contains:
                if (fullPath.Contains(resolvedPath, StringComparison.OrdinalIgnoreCase))
                    return true;
                break;
                case PathType.StartsWith:
                if (fullPath.StartsWith(resolvedPath, StringComparison.OrdinalIgnoreCase))
                    return true;
                break;
                case PathType.SpecialFolder:
                if (fullPath.StartsWith(resolvedPath, StringComparison.OrdinalIgnoreCase))
                    return true;
                break;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查命令是否为危险命令
    /// </summary>
    public static bool IsDangerousCommand(string command, List<DangerousCommandPattern> patterns) {
        ArgumentNullException.ThrowIfNull(command);
        var commandSpan = command.AsSpan();

        for (var i = 0; i < patterns.Count; i++) {
            if (ContainsOrdinalIgnoreCase(commandSpan, patterns[i].Pattern.AsSpan()))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 模式匹配
    /// </summary>
    public static bool MatchesPattern(string input, string pattern, PatternType patternType) {
        ArgumentNullException.ThrowIfNull(pattern);
        if (string.IsNullOrEmpty(input))
            return false;

        return patternType switch {
            PatternType.Contains => input.Contains(pattern, StringComparison.OrdinalIgnoreCase),
            PatternType.StartsWith => input.StartsWith(pattern, StringComparison.OrdinalIgnoreCase),
            PatternType.EndsWith => input.EndsWith(pattern, StringComparison.OrdinalIgnoreCase),
            PatternType.Exact => input.Equals(pattern, StringComparison.OrdinalIgnoreCase),
            PatternType.Regex => Regex.IsMatch(input, pattern),
            _ => false
        };
    }

    /// <summary>
    /// 将路径权限检查结果映射为工具权限检查结果
    /// </summary>
    public static ToolPermissionCheckResult MapPathResult(PathPermissionCheckResult pathResult) {
        return pathResult.Decision switch {
            PermissionBehavior.Allow => ToolPermissionCheckResult.Approved(),
            PermissionBehavior.Deny => ToolPermissionCheckResult.Rejected(pathResult.Reason ?? "路径权限被拒绝"),
            PermissionBehavior.Invalid => ToolPermissionCheckResult.Rejected(pathResult.Reason ?? "路径无效"),
            PermissionBehavior.Ask => ToolPermissionCheckResult.PendingConfirmation(pathResult.Reason ?? "路径需要用户确认"),
            _ => ToolPermissionCheckResult.PendingConfirmation(pathResult.Reason ?? "未知路径权限状态")
        };
    }

    /// <summary>
    /// 解析特殊文件夹占位符 — Linux 上 Windows 特有文件夹返回空字符串,跳过 GetFullPath 避免异常
    /// </summary>
    internal static string ResolveSpecialFolder(string placeholder) {
        return placeholder switch {
            "{Windows}" => ResolveFolderPath(Environment.SpecialFolder.Windows),
            "{System}" => ResolveFolderPath(Environment.SpecialFolder.System),
            "{SystemX86}" => ResolveFolderPath(Environment.SpecialFolder.SystemX86),
            _ => placeholder
        };
    }

    private static string ResolveFolderPath(Environment.SpecialFolder folder) {
        var path = Environment.GetFolderPath(folder);
        return string.IsNullOrEmpty(path) ? string.Empty : Path.GetFullPath(path);
    }

    /// <summary>
    /// 使用 OrdinalIgnoreCase 在 Span 中查找子串，避免创建新字符串
    /// </summary>
    internal static bool ContainsOrdinalIgnoreCase(ReadOnlySpan<char> source, ReadOnlySpan<char> value) {
        if (value.IsEmpty)
            return true;
        if (source.IsEmpty)
            return false;
        if (value.Length > source.Length)
            return false;

        for (var i = 0; i <= source.Length - value.Length; i++) {
            if (MatchesOrdinalIgnoreCase(source.Slice(i, value.Length), value))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 比较两个 Span 是否相等（OrdinalIgnoreCase）
    /// </summary>
    internal static bool MatchesOrdinalIgnoreCase(ReadOnlySpan<char> a, ReadOnlySpan<char> b) {
        if (a.Length != b.Length)
            return false;

        for (var i = 0; i < a.Length; i++) {
            if (char.ToUpperInvariant(a[i]) != char.ToUpperInvariant(b[i]))
                return false;
        }

        return true;
    }
}