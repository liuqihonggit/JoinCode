namespace Core.Security.Platform;

/// <summary>
/// macOS 平台护栏 — rdisk/disk 原始块设备、受 SIP 保护的系统目录（/System、/usr、/bin 等）、
/// diskutil 擦除与 csrutil/spctl 关闭保护等高危命令（ADR 0237）。
/// </summary>
public sealed class MacOsPlatformGuard : UnixPlatformGuardBase {
    /// <summary>构造 macOS 平台护栏。</summary>
    /// <param name="rules">平台护栏规则集；null 时用内嵌 YAML 默认规则。</param>
    public MacOsPlatformGuard(PlatformGuardRules? rules = null) : base(rules ?? PlatformGuardRules.Default) { }

    /// <inheritdoc />
    public override PlatformOs Kind => PlatformOs.MacOS;
}
