namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>删除闸门判定结果。</summary>
public enum DeletionGateVerdict {
    /// <summary>L0：无嫌疑，放行。</summary>
    Allow,

    /// <summary>L1：需要二阶段确认（AI 原样重发 + 确认码）。</summary>
    RequireConfirm,

    /// <summary>L2/L3：直接阻断，必须由用户手动执行或改用结构化删除工具。</summary>
    Block,
}

/// <summary>删除闸门决策 — 带人类可读原因。</summary>
/// <param name="Verdict">判定结果。</param>
/// <param name="Reason">原因（用于拒绝消息）。</param>
public sealed record DeletionGateDecision(DeletionGateVerdict Verdict, string Reason);

/// <summary>
/// 删除硬闸 — 纯函数策略，供 shell 删除链与 <c>delete_path</c> 工具共用（ADR 0211 §2.5、ADR 0213）。
/// <para>
/// 顺序即优先级：ReparsePoint → 不完整 → 不可核验 → 容量硬阈 → 文件数硬阈 → 容量软阈 → 非空。
/// 0.5GB 与 1000 文件为硬截断线：达到即阻断，不做「看起来还好」的例外判断。
/// </para>
/// </summary>
public static class DeletionHardGate {
    /// <summary>评估删除事实。</summary>
    /// <param name="facts">删除事实。</param>
    /// <param name="warnBytes">容量硬阈（默认 512MiB）。</param>
    /// <param name="maxFiles">文件数硬阈（默认 1000）。</param>
    /// <param name="cautionBytes">容量软阈（默认 1MiB）。</param>
    /// <returns>闸门决策。</returns>
    public static DeletionGateDecision Evaluate(
        DeletionFacts facts,
        long warnBytes = 536870912,
        int maxFiles = 1000,
        long cautionBytes = 1048576) {
        ArgumentNullException.ThrowIfNull(facts);

        if (facts.IsTargetReparsePoint) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                "删除目标本身是符号链接/junction（ReparsePoint），拒绝跟随删除");
        }
        if (facts.ReparsePointCount > 0) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                $"目标子树命中 {facts.ReparsePointCount} 个符号链接/junction，递归删除可能越过目标目录（参考 PowerShell issue #26913）");
        }
        if (IsProtectedPath(facts.TargetPath)) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                "目标命中受保护路径（盘根 / Windows / Program Files / .git / 数据库文件），拒绝删除");
        }
        if (facts.IsIncomplete) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                "枚举不完整（扫描预算耗尽/权限/IO 异常/路径过长），无法确认实际删除范围");
        }
        if (facts.IsUnverifiable) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                $"容量不可核验（{facts.Status}），按超大删除处理");
        }
        if (facts.IsBuildArtifact) {
            return new DeletionGateDecision(DeletionGateVerdict.Allow,
                "编译产物目录，允许删除（优先软删除）");
        }
        if (facts.TotalBytes >= warnBytes) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                $"删除容量 {DeletionFacts.FormatBytes(facts.TotalBytes)} ≥ 硬阈 {DeletionFacts.FormatBytes(warnBytes)}，必须由用户手动执行");
        }
        if (facts.FileCount > maxFiles) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                $"删除文件数 {facts.FileCount} > 硬阈 {maxFiles}，必须由用户手动执行或分拆明确的小范围操作");
        }
        if (facts.TotalBytes > cautionBytes || facts.IsLowerBound) {
            return new DeletionGateDecision(DeletionGateVerdict.RequireConfirm,
                facts.IsLowerBound
                    ? "扫描预算耗尽，容量仅为下界"
                    : $"删除容量 {DeletionFacts.FormatBytes(facts.TotalBytes)} 超过软阈 {DeletionFacts.FormatBytes(cautionBytes)}");
        }
        if (facts.IsNonEmpty) {
            return new DeletionGateDecision(DeletionGateVerdict.RequireConfirm,
                "删除目标非空，需二次确认");
        }
        if (facts.Truncation != DeletionTruncationVerdict.NotSuspected || facts.IsAncestorOfSessionCreatedPath) {
            return new DeletionGateDecision(DeletionGateVerdict.RequireConfirm,
                facts.Truncation != DeletionTruncationVerdict.NotSuspected
                    ? "路径截断嫌疑，需二次确认"
                    : "目标可能是本次会话已写入路径的祖先，需二次确认");
        }
        return new DeletionGateDecision(DeletionGateVerdict.Allow, "空目标，无删除风险");
    }

    /// <summary>shell 删除侧的系统路径黑名单 — 与 delete_path 的 DeletionPathPolicy 同口径（只覆盖最危险项）。</summary>
    private static bool IsProtectedPath(string targetPath) {
        if (!FeatureFlagCatalog.GetBool("DeletionProtectSystemPaths")) return false;
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        foreach (var raw in targetPath.Split(" | ", StringSplitOptions.RemoveEmptyEntries)) {
            if (IsProtectedSinglePath(raw.Trim())) return true;
        }
        return false;
    }

    private static bool IsProtectedSinglePath(string path) {
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch { return false; }

        var driveRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(driveRoot)
            && fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Equals(driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        var segments = fullPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(static segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase))) return true;

        var extension = Path.GetExtension(fullPath);
        if (extension.Equals(".mdf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ldf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".sqlite", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".sqlite3", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".db", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        if (IsUnder(fullPath, Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            || IsUnder(fullPath, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            || IsUnder(fullPath, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86))
            || IsUnder(fullPath, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))) {
            return true;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile)) return false;
        if (fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Equals(userProfile.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase)) {
            return true;
        }
        return IsInSensitiveUserDirectory(fullPath, userProfile);
    }

    private static bool IsInSensitiveUserDirectory(string fullPath, string userProfile) {
        foreach (var subdirectory in SensitiveUserSubdirectories) {
            if (IsUnder(fullPath, Path.Combine(userProfile, subdirectory))) return true;
        }
        return false;
    }

    private static readonly string[] SensitiveUserSubdirectories = [
        "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "AppData",
    ];

    private static bool IsUnder(string fullPath, string root) {
        if (string.IsNullOrWhiteSpace(root)) return false;
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)) return true;
        return normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}