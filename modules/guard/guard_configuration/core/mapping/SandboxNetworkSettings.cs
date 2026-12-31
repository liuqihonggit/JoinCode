namespace Core.Configuration;

/// <summary>
/// 沙箱网络配置 — 对齐 TS 版 SandboxNetworkConfigSchema（sandboxTypes.ts:14-42）
/// </summary>
public sealed class SandboxNetworkSettings {
    /// <summary>允许访问的域名列表</summary>
    [JsonPropertyName("allowedDomains")]
    public List<string> AllowedDomains { get; init; } = [];

    /// <summary>仅尊重受管设置里的域名</summary>
    [JsonPropertyName("allowManagedDomainsOnly")]
    public bool? AllowManagedDomainsOnly { get; init; }

    /// <summary>允许的 Unix socket 路径（仅 macOS）</summary>
    [JsonPropertyName("allowUnixSockets")]
    public List<string> AllowUnixSockets { get; init; } = [];

    /// <summary>允许全部 Unix socket</summary>
    [JsonPropertyName("allowAllUnixSockets")]
    public bool? AllowAllUnixSockets { get; init; }

    /// <summary>允许本地端口绑定</summary>
    [JsonPropertyName("allowLocalBinding")]
    public bool? AllowLocalBinding { get; init; }

    /// <summary>允许沙箱内命令连接的 localhost 端口清单（CC 2.1.352 sandbox.network.allowLocalPorts）</summary>
    [JsonPropertyName("allowLocalPorts")]
    public List<int> AllowLocalPorts { get; init; } = [];

    /// <summary>HTTP 代理端口</summary>
    [JsonPropertyName("httpProxyPort")]
    public int? HttpProxyPort { get; init; }

    /// <summary>SOCKS 代理端口</summary>
    [JsonPropertyName("socksProxyPort")]
    public int? SocksProxyPort { get; init; }
}
