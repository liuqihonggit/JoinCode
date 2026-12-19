namespace IO.ProcessService;

/// <summary>
/// GitHub API 端口检测 — 网络不稳定时检测端口可达性,给出友好错误提示
/// <para>检测模式: 请求失败时用 TcpClient 检测 host:port 是否可达,不可达时返回友好错误提示</para>
/// <para>动态路由（路由池/冷却/限流切换）见 GitHubApiClient.Routing.cs（ADR 0229）</para>
/// </summary>
public sealed partial class GitHubApiClient {
    private static readonly TimeSpan PortCheckTimeout = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.PortCheckTimeoutMs");

    /// <summary>
    /// 从 URI 提取 host 和 port — 默认端口补全(https→443, http→80)
    /// </summary>
    internal static (string host, int port) ExtractHostPort(Uri uri) {
        var host = uri.Host;
        var port = uri.Port == -1 ? (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? 443 : 80) : uri.Port;
        return (host, port);
    }

    /// <summary>
    /// 检测 host:port 是否可达 — TcpClient 带 2s 超时,不抛异常
    /// </summary>
    internal static async Task<bool> IsPortReachableAsync(string host, int port, CancellationToken ct) {
        try {
            using var timeoutCts = new CancellationTokenSource(PortCheckTimeout);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return true;
        } catch {
            return false;
        }
    }

    /// <summary>
    /// 构建网络错误友好提示 — 检测端口可达性,给出可能原因和建议
    /// </summary>
    internal async Task<string> BuildNetworkErrorMessageAsync(Exception ex, CancellationToken ct) {
        var baseUrl = CurrentBaseUri;
        var (host, port) = ExtractHostPort(baseUrl);
        var reachable = await IsPortReachableAsync(host, port, ct).ConfigureAwait(false);

        if (reachable) {
            return $"GitHub API 连接失败（{host}:{port} 端口可达，可能是 API 服务端问题或 SSL 握手失败）。\n原始错误: {ex.Message}\n建议: 稍后重试，或检查 GitHub Status (https://www.githubstatus.com)";
        }

        return $"GitHub API 端口不可达: {host}:{port} 连接失败。\n可能原因: ① 网络断开 ② 代理/VPN 断开 ③ DNS 解析失败 ④ 防火墙拦截端口 {port}\n建议: 检查网络连接、代理配置、DNS 解析(nslookup {host})";
    }
}
