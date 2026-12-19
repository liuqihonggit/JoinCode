namespace JoinCode.Abstractions.Security.Scanning;

/// <summary>Windows 可疑路径规则类型。</summary>
public enum WindowsPathRuleKind {
    /// <summary>驱动器号后出现冒号（NTFS 备用数据流）。</summary>
    [EnumValue("colon-after-drive")]
    ColonAfterDrive,
    /// <summary>正则匹配。</summary>
    [EnumValue("regex")]
    Regex,
    /// <summary>前缀列表匹配。</summary>
    [EnumValue("prefixes")]
    Prefixes,
    /// <summary>DOS 保留设备名匹配（委托 RetainedDeviceNames）。</summary>
    [EnumValue("dos-device-name")]
    DosDeviceName,
}

/// <summary>Windows 可疑路径规则 — 来自 <c>security_patterns.yml</c> 的 <c>windows_path_rules</c>，顺序即优先级。</summary>
public sealed class WindowsPathRule {
    internal WindowsPathRule(string id, WindowsPathRuleKind kind, int minPrefix, string? pattern, string[] prefixes) {
        Id = id;
        Kind = kind;
        MinPrefix = minPrefix;
        Pattern = pattern;
        Prefixes = prefixes;
    }

    /// <summary>规则 ID（稳定标识，用于诊断与 out 参数）。</summary>
    public string Id { get; }
    /// <summary>规则类型。</summary>
    public WindowsPathRuleKind Kind { get; }
    /// <summary>ColonAfterDrive 规则的最小冒号搜索起点。</summary>
    public int MinPrefix { get; }
    /// <summary>Regex 规则的正则模式。</summary>
    public string? Pattern { get; }
    /// <summary>Prefixes 规则的前缀集合。</summary>
    public string[] Prefixes { get; }
}