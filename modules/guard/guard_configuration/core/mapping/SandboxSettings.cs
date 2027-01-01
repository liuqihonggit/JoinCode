namespace Core.Configuration;

/// <summary>
/// 沙箱配置 — 对齐 TS 版 SandboxSettingsSchema（entrypoints/sandboxTypes.ts:91-144）
/// </summary>
public sealed class SandboxSettings {
    /// <summary>是否启用沙箱（缺省 false）</summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    /// <summary>启用但不可运行时是否拒绝启动（缺省 false）</summary>
    [JsonPropertyName("failIfUnavailable")]
    public bool? FailIfUnavailable { get; init; }

    /// <summary>沙箱内 Bash 是否免确认（缺省 true）</summary>
    [JsonPropertyName("autoAllowBashIfSandboxed")]
    public bool? AutoAllowBashIfSandboxed { get; init; }

    /// <summary>是否允许 dangerouslyDisableSandbox 跳出（缺省 true）</summary>
    [JsonPropertyName("allowUnsandboxedCommands")]
    public bool? AllowUnsandboxedCommands { get; init; }

    /// <summary>不进入沙箱的命令模式清单</summary>
    [JsonPropertyName("excludedCommands")]
    public List<string> ExcludedCommands { get; init; } = [];

    /// <summary>允许沙箱生效的平台（未公开的企业设置）</summary>
    [JsonPropertyName("enabledPlatforms")]
    public List<string> EnabledPlatforms { get; init; } = [];

    /// <summary>网络访问面</summary>
    [JsonPropertyName("network")]
    public SandboxNetworkSettings? Network { get; init; }

    /// <summary>文件系统访问面</summary>
    [JsonPropertyName("filesystem")]
    public SandboxFilesystemSettings? Filesystem { get; init; }

    /// <summary>违规忽略表</summary>
    [JsonPropertyName("ignoreViolations")]
    public Dictionary<string, List<string>> IgnoreViolations { get; init; } = [];

    /// <summary>允许更弱的嵌套沙箱</summary>
    [JsonPropertyName("enableWeakerNestedSandbox")]
    public bool? EnableWeakerNestedSandbox { get; init; }

    /// <summary>允许更弱的网络隔离（仅 macOS 语义）</summary>
    [JsonPropertyName("enableWeakerNetworkIsolation")]
    public bool? EnableWeakerNetworkIsolation { get; init; }

    /// <summary>允许沙箱内命令在项目内克隆或创建 git 仓库（CC 2.1.346 sandbox.allowNewRepositories，macOS 语义）</summary>
    [JsonPropertyName("allowNewRepositories")]
    public bool? AllowNewRepositories { get; init; }

    /// <summary>自定义 ripgrep 配置</summary>
    [JsonPropertyName("ripgrep")]
    public SandboxRipgrepSettings? Ripgrep { get; init; }
}
