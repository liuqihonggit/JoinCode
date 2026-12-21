namespace Core.Security.Platform;

/// <summary>
/// 平台操作系统枚举 — 平台护栏路由表 <c>map[sys, 护栏]</c> 的键（ADR 0239）。
/// </summary>
public enum PlatformOs {
    /// <summary>Windows（Win32 设备命名空间、保留设备名、盘符与系统目录）。</summary>
    [EnumValue("windows")] Windows = 0,

    /// <summary>macOS（rdisk 原始块设备、SIP 保护目录、diskutil/csrutil 管理命令）。</summary>
    [EnumValue("macos")] MacOS = 1,

    /// <summary>Linux（块设备节点、proc/sys 伪文件系统、fork bomb 与根目录删除）。</summary>
    [EnumValue("linux")] Linux = 2,
}

/// <summary>
/// <see cref="PlatformOs"/> 识别与显示名 — 运行平台由 <see cref="OperatingSystem"/> 事实判定，
/// 非 Windows/macOS 一律归入 Linux（与 <c>SandboxGate.CurrentPlatform</c> 同口径）。
/// </summary>
public static class PlatformOsInfo {
    /// <summary>当前进程运行所在平台。</summary>
    public static PlatformOs Current =>
        OperatingSystem.IsWindows() ? PlatformOs.Windows
        : OperatingSystem.IsMacOS() ? PlatformOs.MacOS
        : PlatformOs.Linux;

    /// <summary>取平台展示名。</summary>
    /// <param name="os">平台。</param>
    /// <returns>Windows / macOS / Linux。</returns>
    public static string ToDisplayName(this PlatformOs os) => os switch {
        PlatformOs.Windows => "Windows",
        PlatformOs.MacOS => "macOS",
        PlatformOs.Linux => "Linux",
        _ => throw new ArgumentOutOfRangeException(nameof(os), os, "未知平台枚举值"),
    };
}
