namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除目标的存在状态 — fail-closed 判定依据（ADR 0211 §2.1）。
/// </summary>
public enum DeletionPathStatus {
    /// <summary>目标存在且可核验。</summary>
    Found,

    /// <summary>目标不存在（无可删之物，容量按 0 处理）。</summary>
    NotFound,

    /// <summary>访问被拒绝 — 容量不可核验，按超阈值处理（fail-closed）。</summary>
    AccessDenied,

    /// <summary>未知错误 — 按超阈值处理（fail-closed）。</summary>
    Unknown,
}

/// <summary>
/// 路径截断判定 — 只读规则信号，触发二阶段确认（ADR 0211 §2.3，用户 2026-12-14 修正）。
/// </summary>
public enum DeletionTruncationVerdict {
    /// <summary>未发现截断嫌疑。</summary>
    NotSuspected,

    /// <summary>发现截断嫌疑：path-like token 后紧跟裸词，或引号失配。</summary>
    Suspected,

    /// <summary>无法判定 — fail-closed，视同有嫌疑。</summary>
    CannotDetermine,
}

/// <summary>
/// 删除容量事实 — 单一真相源，AOT 友好（无反射/无 dynamic）。
/// <para>
/// 由 <see cref="IDeletionFactsProvider"/> 计算，所有判定（二阶段确认触发/容量硬闸/消息回显）
/// 都消费本对象，禁止在各消费点重新计算（ADR 0139 唯一数据源）。
/// </para>
/// </summary>
public sealed record DeletionFacts {
    /// <summary>归一化的删除目标路径。</summary>
    public required string TargetPath { get; init; }

    /// <summary>递归累加字节数；文件为自身长度；<see cref="IsLowerBound"/> 时仅为下界。</summary>
    public long TotalBytes { get; init; }

    /// <summary>文件数量。</summary>
    public int FileCount { get; init; }

    /// <summary>子目录数量。</summary>
    public int DirectoryCount { get; init; }

    /// <summary>子树中命中的 ReparsePoint 数量（符号链接/junction/挂载点；跳过不跟随）。</summary>
    public int ReparsePointCount { get; init; }

    /// <summary>删除目标本身是否就是 ReparsePoint（链接）。命中即阻断（ADR 0213 / PowerShell #26913）。</summary>
    public bool IsTargetReparsePoint { get; init; }

    /// <summary>扫描过程是否不完整（权限拒绝、IO 异常、路径过长等）；不完整不得删除。</summary>
    public bool IsIncomplete { get; init; }

    /// <summary>最大单文件字节数。</summary>
    public long MaxFileBytes { get; init; }

    /// <summary>排序后完整路径列表的 SHA256 指纹（枚举结果固化，确认绑定该指纹）。</summary>
    public string? Fingerprint { get; init; }

    /// <summary>扫描预算（文件数/时限）耗尽，<see cref="TotalBytes"/> 仅为下界。</summary>
    public bool IsLowerBound { get; init; }

    /// <summary>目标存在状态。</summary>
    public DeletionPathStatus Status { get; init; }

    /// <summary>目标是否存在。</summary>
    public bool TargetExists => Status == DeletionPathStatus.Found;

    /// <summary>目标是否位于编译产物目录（bin/obj/build/artifacts/TestResults/coverage/dist）。</summary>
    public bool IsBuildArtifact { get; init; }

    /// <summary>目标非空（文件长度&gt;0 或目录含条目）。</summary>
    public bool IsNonEmpty => FileCount > 0 || DirectoryCount > 0 || TotalBytes > 0;

    /// <summary>判断路径是否属于可再生编译产物目录（用户明确：编译产物可删）。</summary>
    /// <param name="path">路径。</param>
    /// <param name="projectRoot">项目根；非空时要求目标在项目根内，避免把用户数据目录当构建产物。</param>
    /// <returns>命中返回 true。</returns>
    public static bool IsBuildArtifactPath(string path, string? projectRoot = null) {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string fullPath;
        try {
            fullPath = Path.GetFullPath(path);
        } catch {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(projectRoot) && !IsUnder(fullPath, projectRoot)) return false;
        var segments = fullPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(static segment => BuildArtifactSegments.Contains(segment));
    }

    private static bool IsUnder(string fullPath, string root) {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly FrozenSet<string> BuildArtifactSegments = new[] {
        "bin", "obj", "build", "artifacts", "testresults", "coverage", "dist",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>容量不可核验（fail-closed：按超阈值处理）。</summary>
    public bool IsUnverifiable => Status is DeletionPathStatus.AccessDenied or DeletionPathStatus.Unknown;

    /// <summary>是否命中 ReparsePoint（目标本身或子树）。命中即按 L3 阻断。</summary>
    public bool IsReparsePointHit => IsTargetReparsePoint || ReparsePointCount > 0;

    /// <summary>截断判定。</summary>
    public DeletionTruncationVerdict Truncation { get; init; } = DeletionTruncationVerdict.NotSuspected;

    /// <summary>目标是否为本次会话已写入路径的祖先（预留信号，当前实现恒 false）。</summary>
    public bool IsAncestorOfSessionCreatedPath { get; init; }

    /// <summary>人/AI 均可读的事实摘要（回显到拦截消息）。</summary>
    public string Summary => BuildSummary();

    private string BuildSummary() {
        var sizePrefix = IsLowerBound ? "≥ " : string.Empty;
        var size = FormatBytes(TotalBytes);
        return Status switch {
            DeletionPathStatus.NotFound => $"{TargetPath}：目标不存在",
            DeletionPathStatus.AccessDenied => $"{TargetPath}：容量不可核验（访问被拒绝，按超大删除处理）",
            DeletionPathStatus.Unknown => $"{TargetPath}：容量不可核验（按超大删除处理）",
            _ => $"{TargetPath}：{sizePrefix}{size} / {FileCount} 文件 / {DirectoryCount} 子目录 / 非空={IsNonEmpty}",
        };
    }

    /// <summary>字节数转人类可读（二进制口径 GiB/MiB/KiB）。</summary>
    public static string FormatBytes(long bytes) {
        if (bytes < 0) return "未知";
        if (bytes >= 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GiB";
        if (bytes >= 1024L * 1024)
            return $"{bytes / (1024.0 * 1024):F2} MiB";
        if (bytes >= 1024)
            return $"{bytes / 1024.0:F2} KiB";
        return $"{bytes} B";
    }
}

/// <summary>
/// 删除事实提供者接口 — 只读计算，不改任何判定。
/// </summary>
public interface IDeletionFactsProvider {
    /// <summary>计算单个删除目标的容量事实。</summary>
    /// <param name="targetPath">删除目标路径。</param>
    /// <param name="maxFiles">扫描文件数上限（触顶置 IsLowerBound）。</param>
    /// <param name="budgetMs">扫描时限毫秒（触顶置 IsLowerBound）。</param>
    DeletionFacts Compute(string targetPath, int maxFiles, int budgetMs);
}
