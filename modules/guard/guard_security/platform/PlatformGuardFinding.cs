namespace Core.Security.Platform;

/// <summary>
/// 平台护栏命中类别 — 决定诊断码与调用方的处置口径（全部为硬拒绝）。
/// </summary>
public enum PlatformGuardCategory {
    /// <summary>Windows 保留设备名（重定向或写入目标命中 NUL/CON/COM1 等）。</summary>
    ReservedDevice,

    /// <summary>设备命名空间/原始设备路径（\\.\PhysicalDrive0、/dev/sda、/dev/disk2 等）。</summary>
    RawDevice,

    /// <summary>关键系统文件（SAM/SYSTEM、/proc/sysrq-trigger、/proc/kcore 等），任何访问都拒绝。</summary>
    CriticalPath,

    /// <summary>受保护系统目录/盘符根的变更类操作或重定向写入。</summary>
    ProtectedPath,

    /// <summary>平台高危命令模式（fork bomb、format、diskutil eraseDisk、csrutil disable 等）。</summary>
    DangerousCommand,

    /// <summary>平台特殊路径符号（NTFS ADS、尾部点/空格、盘符相对路径等）。</summary>
    PlatformSymbol,
}

/// <summary>
/// 平台护栏判定结果 — 命中即硬拒绝，携带直接面向 AI/用户的原因与可操作引导（ADR 0233 拦截即引导）。
/// </summary>
/// <param name="Platform">命中的平台护栏。</param>
/// <param name="RuleId">规则标识（稳定短名，用于诊断Detail与测试断言）。</param>
/// <param name="Category">命中类别。</param>
/// <param name="Matched">命中的原始片段（路径/命令/设备名）。</param>
/// <param name="Message">完整拒绝说明（含原因与正确做法）。</param>
/// <param name="Suggestions">可操作建议列表。</param>
public sealed record PlatformGuardFinding(
    PlatformOs Platform,
    string RuleId,
    PlatformGuardCategory Category,
    string Matched,
    string Message,
    IReadOnlyList<string> Suggestions) {
    /// <summary>诊断码 — 保留设备名沿用 JCC9005，其余平台护栏统一 JCC9013。</summary>
    public string DiagnosticCode => Category == PlatformGuardCategory.ReservedDevice ? "JCC9005" : "JCC9013";
}
