namespace JoinCode.Abstractions.Utils.Web;

/// <summary>
/// 预批准域名白名单，支持主机名匹配和路径前缀匹配
/// 对齐TS版 preapproved.ts 的 HOSTNAME_ONLY + PATH_PREFIXES
/// <para>白名单数据来自 <c>resources/guard/preapproved_domains.yml</c>（加载器 <see cref="PreapprovedDomainData"/>），增删域名只改 yml。</para>
/// </summary>
public static class PreapprovedDomains {
    /// <summary>
    /// 仅主机名匹配（无路径限制）— 委托 <c>resources/guard/preapproved_domains.yml</c> 的 <c>hosts</c>
    /// </summary>
    public static readonly FrozenSet<string> Hosts = PreapprovedDomainData.Default.Hosts;

    /// <summary>
    /// 路径前缀匹配（主机名 → 允许的路径前缀列表）— 委托 <c>resources/guard/preapproved_domains.yml</c> 的 <c>path_prefixes</c>
    /// </summary>
    public static readonly FrozenDictionary<string, string[]> PathPrefixes = PreapprovedDomainData.Default.PathPrefixes;

    /// <summary>
    /// 检查主机名是否为预批准域名
    /// </summary>
    public static bool IsPreapprovedHost(string hostname) {
        var stripped = hostname.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? hostname[4..]
            : hostname;
        return Hosts.Contains(stripped) || Hosts.Contains(hostname);
    }

    /// <summary>
    /// 检查URL是否为预批准URL（主机名+路径前缀匹配）
    /// 对齐TS版 isPreapprovedHost(hostname, pathname)
    /// </summary>
    public static bool IsPreapprovedUrl(string url) {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
            return false;

        var hostname = parsed.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? parsed.Host[4..]
            : parsed.Host;

        // 先查纯主机名集合
        if (Hosts.Contains(hostname) || Hosts.Contains(parsed.Host))
            return true;

        // 再查路径前缀映射
        if (!PathPrefixes.TryGetValue(hostname, out var prefixes) &&
            !PathPrefixes.TryGetValue(parsed.Host, out prefixes))
            return false;

        var path = parsed.AbsolutePath;
        foreach (var prefix in prefixes) {
            // 强制路径段边界：/anthropics 不匹配 /anthropics-evil/malware
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                (path.Length == prefix.Length || path[prefix.Length] == '/'))
                return true;
        }

        return false;
    }
}
