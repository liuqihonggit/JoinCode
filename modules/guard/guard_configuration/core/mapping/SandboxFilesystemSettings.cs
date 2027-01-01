namespace Core.Configuration;

/// <summary>
/// 沙箱文件系统配置 — 对齐 TS 版 SandboxFilesystemConfigSchema（sandboxTypes.ts:47-86）
/// </summary>
public sealed class SandboxFilesystemSettings {
    /// <summary>额外允许写入的路径</summary>
    [JsonPropertyName("allowWrite")]
    public List<string> AllowWrite { get; init; } = [];

    /// <summary>额外禁止写入的路径</summary>
    [JsonPropertyName("denyWrite")]
    public List<string> DenyWrite { get; init; } = [];

    /// <summary>额外禁止读取的路径</summary>
    [JsonPropertyName("denyRead")]
    public List<string> DenyRead { get; init; } = [];

    /// <summary>在 denyRead 区域内重新允许读取的路径</summary>
    [JsonPropertyName("allowRead")]
    public List<string> AllowRead { get; init; } = [];

    /// <summary>仅使用受管设置里的允许读取路径</summary>
    [JsonPropertyName("allowManagedReadPathsOnly")]
    public bool? AllowManagedReadPathsOnly { get; init; }

    /// <summary>需要逐次确认的路径清单（CC 2.1.354 sandbox.filesystem.ask；被提示允许前沙箱内命令不能访问）</summary>
    [JsonPropertyName("ask")]
    public List<string> Ask { get; init; } = [];
}
