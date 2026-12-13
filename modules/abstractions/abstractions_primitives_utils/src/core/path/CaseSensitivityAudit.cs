namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 仅大小写差异的一组路径 — 索引内可同时存在，Windows/macOS 不敏感工作区无法同时检出
/// </summary>
public sealed class PathCaseConflict {
    /// <summary>不区分大小写的比较键（小写，仅用于稳定排序与展示）</summary>
    public required string CompareKey { get; init; }

    /// <summary>原始路径集合（保留大小写，按 Ordinal 排序）</summary>
    public required IReadOnlyList<string> Paths { get; init; }
}

/// <summary>
/// 仓库大小写体检结果 — 只描述事实，不包含任何修改动作
/// </summary>
public sealed class RepoCaseAuditResult {
    /// <summary>当前文件系统是否大小写不敏感</summary>
    public required bool FileSystemCaseInsensitive { get; init; }

    /// <summary>Git 配置 core.ignorecase（null=未设置）</summary>
    public bool? CoreIgnoreCase { get; init; }

    /// <summary>仅大小写差异的路径组</summary>
    public required IReadOnlyList<PathCaseConflict> Conflicts { get; init; }

    /// <summary>是否存在需要处置的仅大小写冲突</summary>
    public bool HasConflicts => Conflicts.Count > 0;

    /// <summary>core.ignorecase 与文件系统敏感性是否不一致</summary>
    public bool IsIgnoreCaseMismatched => CoreIgnoreCase is { } ignoreCase && ignoreCase != FileSystemCaseInsensitive;
}

/// <summary>
/// 仓库路径大小写体检 — 纯逻辑，不访问文件系统/Git，按“仅大小写差异”对路径分组
/// </summary>
public static class CaseSensitivityAudit {
    /// <summary>
    /// 找出仅大小写不同的路径组 — 例如 src/Foo.cs 与 src/foo.cs 归为同一组
    /// <para>完全相同（Ordinal）的重复路径不视为冲突，避免把 Git 的重复输出误报成问题</para>
    /// </summary>
    /// <param name="trackedPaths">Git 索引中的路径集合</param>
    /// <returns>按比较键排序的冲突组；无冲突返回空集合</returns>
    public static IReadOnlyList<PathCaseConflict> FindCaseOnlyConflicts(IEnumerable<string> trackedPaths) {
        ArgumentNullException.ThrowIfNull(trackedPaths);

        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in trackedPaths) {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var path = raw.Trim();
            if (!groups.TryGetValue(path, out var paths)) {
                paths = [];
                groups[path] = paths;
            }
            if (!paths.Contains(path, StringComparer.Ordinal))
                paths.Add(path);
        }

        return groups
            .Where(static pair => pair.Value.Count > 1)
            .Select(static pair => new PathCaseConflict {
                CompareKey = pair.Key.ToLowerInvariant(),
                Paths = [.. pair.Value.Order(StringComparer.Ordinal)],
            })
            .OrderBy(static conflict => conflict.CompareKey, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 生成面向用户/模型的体检建议 — 有冲突时列出冲突组与处置方向，无冲突时只给长期预防建议
    /// </summary>
    /// <param name="result">体检结果</param>
    /// <returns>多行中文建议文本（无尾随空行）</returns>
    public static string BuildAdvisory(RepoCaseAuditResult result) {
        ArgumentNullException.ThrowIfNull(result);

        var sb = new StringBuilder(512);
        sb.AppendLine("⚠️ 仓库大小写体检（只读，不修改任何配置）：");
        sb.AppendLine($"  文件系统: {(result.FileSystemCaseInsensitive ? "大小写不敏感（Windows/macOS 默认）" : "大小写敏感")}");
        sb.AppendLine($"  core.ignorecase: {FormatIgnoreCase(result.CoreIgnoreCase)}");

        if (result.HasConflicts) {
            sb.AppendLine($"  仅大小写差异路径: {result.Conflicts.Count} 组 — Linux/CI 检出会失败");
            foreach (var conflict in result.Conflicts) {
                sb.AppendLine($"    - {string.Join(" ↔ ", conflict.Paths)}");
            }
            sb.AppendLine("  处置选项（需你确认，Agent 不会自动改）：");
            sb.AppendLine("    [A] 规范化冲突路径 — 告诉我每组保留哪个，我用 git mv 两步法处理");
            sb.AppendLine("    [B] 暂不处理 — 仅在 CI 增加大小写检查");
            sb.AppendLine("    [C] 了解风险 — 保持现状，不修改任何配置");
            sb.AppendLine("    [D] 项目路径全小写 — 独立执行，会破坏 PascalCase 等命名规范，需逐项确认");
            sb.AppendLine("  不要把 core.ignorecase 直接改成 false 当作修复。");
        } else {
            sb.AppendLine("  仅大小写差异路径: 无");
        }

        if (result.IsIgnoreCaseMismatched) {
            var expected = result.FileSystemCaseInsensitive ? "true" : "false";
            sb.AppendLine($"  注意: core.ignorecase 与文件系统敏感性不一致（当前应为 {expected}），仅大小写重命名可能丢失。");
        }

        sb.AppendLine("  建议: 跨平台协作时保持文件名大小写唯一；CI 增加检查: git ls-files | sort -f | uniq -di");
        sb.AppendLine("  如明确要求将项目路径全小写，请单独告知（会破坏 PascalCase 等命名规范，不默认执行）。");
        return sb.ToString().TrimEnd();
    }

    /// <summary>格式化 core.ignorecase 展示值</summary>
    private static string FormatIgnoreCase(bool? value) => value switch {
        true => "true",
        false => "false",
        null => "未设置（按 Git 默认）",
    };
}