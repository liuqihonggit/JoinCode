namespace JoinCode.Pipe;

/// <summary>Bridge 连接协商结果 — 描述协议版本与能力集协商的最终结论</summary>
public sealed class BridgeNegotiationResult {
    /// <summary>是否协商成功（被接受）</summary>
    public bool IsAccepted { get; init; }
    /// <summary>协商一致的协议版本；协商失败时为空字符串</summary>
    public string AgreedVersion { get; init; } = string.Empty;
    /// <summary>协商失败时的拒绝原因；成功时为 null</summary>
    public string? RejectionReason { get; init; }
    /// <summary>客户端与服务端共同支持的能力列表</summary>
    public IReadOnlyList<string> CommonCapabilities { get; init; } = Array.Empty<string>();
}

/// <summary>Bridge 连接协商器 — 校验协议版本并计算双方共同支持的能力集，单例服务</summary>
public sealed partial class BridgeConnectionNegotiator : ServiceEntity {
    private static readonly FrozenSet<SemanticVersion> SupportedVersions = new HashSet<SemanticVersion>
    {
        SemanticVersion.Parse("1.0"),
        SemanticVersion.Parse("1.1"),
        SemanticVersion.Parse("2.0")
    }.ToFrozenSet();

    private static readonly FrozenSet<string> SupportedCapabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "basic",
        "reconnect",
        "compress",
        "encryption",
        "advanced"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>协商 Bridge 连接参数 — 校验协议版本并计算共同能力集</summary>
    /// <param name="protocolVersion">客户端请求的协议版本</param>
    /// <param name="capabilities">客户端声明的能力列表；null 视为空集</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>协商结果，包含是否接受、一致版本、共同能力集或拒绝原因</returns>
    public Task<BridgeNegotiationResult> NegotiateAsync(
        string protocolVersion,
        IEnumerable<string>? capabilities = null,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(protocolVersion);

        if (!SemanticVersion.TryParse(protocolVersion, out var requestedVersion) || !SupportedVersions.Contains(requestedVersion)) {
            var supported = SupportedVersions.OrderBy(v => v).Select(v => v.Value);
            return Task.FromResult(new BridgeNegotiationResult {
                IsAccepted = false,
                RejectionReason = $"Unsupported protocol version: {protocolVersion}. Supported: {string.Join(", ", supported)}"
            });
        }

        var remoteCapabilities = capabilities?.ToList() ?? new List<string>();

        var commonCapabilities = remoteCapabilities
            .Where(c => SupportedCapabilities.Contains(c))
            .ToList();

        if (commonCapabilities.Count == 0) {
            return Task.FromResult(new BridgeNegotiationResult {
                IsAccepted = false,
                RejectionReason = "No common capabilities found between client and server"
            });
        }

        return Task.FromResult(new BridgeNegotiationResult {
            IsAccepted = true,
            AgreedVersion = requestedVersion.Value,
            CommonCapabilities = commonCapabilities
        });
    }
}
