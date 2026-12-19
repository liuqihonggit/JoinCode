namespace Services.Web;

/// <summary>
/// 网络守卫判定结果
/// </summary>
/// <param name="Allowed">是否放行</param>
/// <param name="Reason">拒绝原因(Allowed=true 时为 null)</param>
/// <param name="RuleId">命中的判定步骤/规则 id（便于诊断与测试）</param>
/// <param name="MatchedCidr">命中的禁止网段（无则 null）</param>
public sealed record NetworkGuardDecision(
    bool Allowed,
    string? Reason,
    string? RuleId = null,
    string? MatchedCidr = null);

/// <summary>
/// SSRF 私有网络地址守卫 — 阻止请求访问内网/链路本地/回环/保留地址
/// 对齐 Reasonix web_fetch SSRF 防护：在 DNS 解析后检查解析后的 IP 地址。
/// <para>
/// 规则数据唯一来源为 <c>resources/guard/ssrf_guard.yml</c>（<see cref="SsrfGuardRules"/>，严格加载 fail-closed）。
/// 判定步骤：host 非空 → IP 字面量规范化判定 → DNS 解析 fail-closed → 全部解析地址逐一判定。
/// </para>
/// </summary>
public static class PrivateNetworkGuard {
    /// <summary>
    /// 判断指定 IP 地址是否属于私有/保留地址（回环、链路本地、内网、组播、文档/基准段、NAT64 映射内网等）。
    /// </summary>
    /// <param name="address">待检查的 IP 地址。</param>
    /// <returns>属于私有/保留地址返回 true，否则返回 false。</returns>
    public static bool IsPrivateAddress(IPAddress address) {
        ArgumentNullException.ThrowIfNull(address);
        return SsrfGuardRules.Default.Classify(address).Blocked;
    }

    /// <summary>
    /// 校验主机地址是否可放行 — SSRF 统一入口(唯一数据源,双闸/重定向复检复用, ADR 0196)
    /// <para>
    /// fail-closed 策略: DNS 解析失败 → 拒绝(禁止放行未验证的主机);
    /// 多解析结果中任一私网 IP → 拒绝; IP 字面量 → 直接判定不触发 DNS。
    /// </para>
    /// </summary>
    /// <param name="host">主机名或 IP 字面量</param>
    /// <returns>判定结果(Allowed=false 时携带面向用户的引导文案)</returns>
    public static NetworkGuardDecision ValidateHost(string host) =>
        ValidateHost(host, Dns.GetHostAddresses);

    /// <summary>
    /// 带可注入 DNS 解析器的校验入口 — 惰性注入仅测试使用,生产调用无参重载
    /// </summary>
    /// <param name="host">主机名或 IP 字面量</param>
    /// <param name="dnsResolver">DNS 解析函数</param>
    public static NetworkGuardDecision ValidateHost(string host, Func<string, IPAddress[]> dnsResolver) {
        ArgumentNullException.ThrowIfNull(dnsResolver);
        // 步骤 1：host 非空。
        if (string.IsNullOrWhiteSpace(host)) {
            return new NetworkGuardDecision(false, "SSRF protection: empty host is not allowed.", "empty-host");
        }

        // 步骤 2：IP 字面量直接判定，不触发 DNS。
        if (IPAddress.TryParse(host, out var directIp)) {
            var direct = ClassifyAddress(directIp, host, out var description);
            return direct.Blocked
                ? new NetworkGuardDecision(false,
                    $"SSRF protection: direct IP address {description} is a private/reserved address. Access to internal networks is blocked (rule: {direct.RuleId}, matched: {direct.MatchedCidr}).",
                    "direct-ip-denied",
                    direct.MatchedCidr)
                : new NetworkGuardDecision(true, null, "direct-ip-public");
        }

        // 步骤 3：DNS 解析失败 fail-closed。
        IPAddress[] addresses;
        try {
            addresses = dnsResolver(host);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return new NetworkGuardDecision(false,
                $"SSRF protection: DNS resolution failed for host {host} ({ex.GetType().Name}), request is denied (fail-closed). " +
                "Unresolvable hosts cannot be verified as safe — check the URL or use a resolvable hostname.",
                "dns-resolution-failed");
        }

        // 步骤 4：零地址 fail-closed。
        if (addresses.Length == 0) {
            return new NetworkGuardDecision(false,
                $"SSRF protection: host {host} resolved to zero addresses, request is denied (fail-closed).",
                "dns-zero-addresses");
        }

        // 步骤 5：任一解析地址命中禁止网段即拒绝。
        foreach (var addr in addresses) {
            var classification = SsrfGuardRules.Default.Classify(addr);
            if (classification.Blocked) {
                return new NetworkGuardDecision(false,
                    $"SSRF protection: hostname {host} resolves to private/reserved address {addr}. " +
                    $"Access to internal networks is blocked (rule: {classification.RuleId}, matched: {classification.MatchedCidr}).",
                    "dns-address-denied",
                    classification.MatchedCidr);
            }
        }

        return new NetworkGuardDecision(true, null, "dns-addresses-public");
    }

    private static SsrfAddressClassification ClassifyAddress(IPAddress address, string originalHost, out string description) {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        description = originalHost;
        return SsrfGuardRules.Default.Classify(address);
    }
}