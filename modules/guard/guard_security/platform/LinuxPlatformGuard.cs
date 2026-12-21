namespace Core.Security.Platform;

/// <summary>
/// Linux 平台护栏 — 块设备/裸内存节点（/dev/sd*、/dev/nvme*、/dev/mapper/* 等）、
/// /proc 与 /sys 关键接口、系统目录与根目录删除、fork bomb 等高危命令（ADR 0237）。
/// </summary>
public sealed class LinuxPlatformGuard : UnixPlatformGuardBase {
    /// <summary>构造 Linux 平台护栏。</summary>
    /// <param name="rules">平台护栏规则集；null 时用内嵌 YAML 默认规则。</param>
    public LinuxPlatformGuard(PlatformGuardRules? rules = null) : base(rules ?? PlatformGuardRules.Default) { }

    /// <inheritdoc />
    public override PlatformOs Kind => PlatformOs.Linux;
}
