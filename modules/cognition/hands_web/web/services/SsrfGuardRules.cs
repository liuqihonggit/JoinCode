namespace Services.Web;

/// <summary>
/// SSRF 规则数据 — <c>resources/guard/ssrf_guard.yml</c> 的唯一加载入口（DSG062 P0-1 / TASK315）。
/// <para>
/// 缺文件、空表、非法 CIDR、未知键、版本不符一律抛错（fail-closed），不允许回落到空表放行。
/// </para>
/// </summary>
internal sealed class SsrfGuardRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Hands.Web.ssrf_guard.yml";

    private static readonly Lazy<SsrfGuardRules> LazyDefault = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认规则（内嵌 YAML 严格加载）。</summary>
    public static SsrfGuardRules Default => LazyDefault.Value;

    /// <summary>禁止访问的 IPv4 网段。</summary>
    public required IReadOnlyList<CidrBlock> DeniedV4 { get; init; }

    /// <summary>禁止访问的 IPv6 网段。</summary>
    public required IReadOnlyList<CidrBlock> DeniedV6 { get; init; }

    /// <summary>NAT64 前缀（仅 /96，命中后按嵌入 IPv4 复检）。</summary>
    public required IReadOnlyList<CidrBlock> Nat64Prefixes { get; init; }

    /// <summary>
    /// 判定地址是否命中禁止网段。
    /// </summary>
    /// <param name="address">待判定地址（IPv4-mapped IPv6 先还原为 IPv4）。</param>
    /// <returns>命中信息；允许时 <see cref="SsrfAddressClassification.Blocked"/> 为 false。</returns>
    public SsrfAddressClassification Classify(IPAddress address) {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetwork) {
            var v4Bytes = address.GetAddressBytes();
            foreach (var block in DeniedV4) {
                if (block.Matches(v4Bytes))
                    return new SsrfAddressClassification(true, block.Text, "ipv4-reserved");
            }
            return SsrfAddressClassification.Allow;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6) {
            var v6Bytes = address.GetAddressBytes();
            foreach (var prefix in Nat64Prefixes) {
                if (!prefix.Matches(v6Bytes))
                    continue;
                var embedded = new byte[4];
                Array.Copy(v6Bytes, 12, embedded, 0, 4);
                foreach (var block in DeniedV4) {
                    if (block.Matches(embedded))
                        return new SsrfAddressClassification(true, $"nat64:{prefix.Text}->{block.Text}", "nat64-mapped");
                }
            }
            foreach (var block in DeniedV6) {
                if (block.Matches(v6Bytes))
                    return new SsrfAddressClassification(true, block.Text, "ipv6-reserved");
            }
            return SsrfAddressClassification.Allow;
        }

        return SsrfAddressClassification.Allow;
    }

    /// <summary>
    /// 从 YAML 文本解析规则；缺字段、空表、未知键、非法 CIDR 抛错。
    /// </summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误信息用）。</param>
    /// <returns>解析后的规则对象。</returns>
    public static SsrfGuardRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, source, ["version", "dns_fail_closed", "denied_ipv4_cidrs", "denied_ipv6_cidrs", "nat64_prefixes"]);

        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1)
            throw SimpleYaml.Fail(source, root, $"不支持的 version={version}（期望 1）");

        var failClosed = SimpleYaml.TryGetScalar(root, "dns_fail_closed");
        if (!string.Equals(failClosed, "true", StringComparison.OrdinalIgnoreCase))
            throw SimpleYaml.Fail(source, root, "dns_fail_closed 必须为 true（SSRF 规则不允许关闭 fail-closed）");

        var deniedV4 = ParseCidrList(root, "denied_ipv4_cidrs", AddressFamily.InterNetwork, source);
        var deniedV6 = ParseCidrList(root, "denied_ipv6_cidrs", AddressFamily.InterNetworkV6, source);
        var nat64Raw = RequireList(root, "nat64_prefixes", source);
        var nat64 = new List<CidrBlock>(nat64Raw.Count);
        var nat64Seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in nat64Raw) {
            var block = CidrBlock.Parse(raw, AddressFamily.InterNetworkV6, source);
            if (block.PrefixLength != 96)
                throw SimpleYaml.Fail(source, root, $"nat64_prefixes 仅支持 /96，实际为 '{raw}'");
            if (!nat64Seen.Add(block.Text))
                throw SimpleYaml.Fail(source, root, $"nat64_prefixes 重复项 '{block.Text}'");
            nat64.Add(block);
        }

        return new SsrfGuardRules {
            DeniedV4 = deniedV4,
            DeniedV6 = deniedV6,
            Nat64Prefixes = nat64,
        };
    }

    private static IReadOnlyList<CidrBlock> ParseCidrList(YamlMappingNode root, string key, AddressFamily family, string source) {
        var raw = RequireList(root, key, source);
        var blocks = new List<CidrBlock>(raw.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw) {
            var block = CidrBlock.Parse(item, family, source);
            if (!seen.Add(block.Text))
                throw SimpleYaml.Fail(source, root, $"字段 '{key}' 含重复网段 '{block.Text}'");
            blocks.Add(block);
        }
        return blocks;
    }

    private static IReadOnlyList<string> RequireList(YamlMappingNode map, string key, string source) {
        var values = SimpleYaml.GetScalarList(map, key, source);
        if (values.Count == 0)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是非空序列（fail-closed：缺表等于关掉 SSRF 防护）");
        return values;
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, string source, string[] allowed) {
        foreach (var keyNode in map.Children.Keys) {
            if (keyNode is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw SimpleYaml.Fail(source, keyNode, "根映射的键必须是非空标量");
            if (Array.IndexOf(allowed, scalar.Value) < 0)
                throw SimpleYaml.Fail(source, keyNode, $"未知字段 '{scalar.Value}'（严格解析拒绝拼写错误）");
        }
    }

    private static SsrfGuardRules LoadDefault() {
        using var stream = typeof(SsrfGuardRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[SSRF-GUARD] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}

/// <summary>SSRF 地址分类结果。</summary>
/// <param name="Blocked">是否命中禁止网段。</param>
/// <param name="MatchedCidr">命中网段（含 NAT64 映射描述）。</param>
/// <param name="RuleId">命中类别。</param>
internal readonly record struct SsrfAddressClassification(bool Blocked, string? MatchedCidr, string? RuleId) {
    /// <summary>允许访问的分类结果。</summary>
    public static SsrfAddressClassification Allow => new(false, null, null);
}

/// <summary>CIDR 网段匹配器（解析期规范化网段地址，匹配期做前缀位比较）。</summary>
internal readonly struct CidrBlock {
    private readonly byte[] _networkBytes;

    private CidrBlock(AddressFamily family, byte[] networkBytes, int prefixLength, string text) {
        Family = family;
        _networkBytes = networkBytes;
        PrefixLength = prefixLength;
        Text = text;
    }

    /// <summary>地址族。</summary>
    public AddressFamily Family { get; }

    /// <summary>前缀长度。</summary>
    public int PrefixLength { get; }

    /// <summary>规范化后的 CIDR 文本（用于诊断）。</summary>
    public string Text { get; }

    /// <summary>解析并规范化 CIDR；不合法的地址族/前缀长度/格式抛错。</summary>
    /// <param name="text">CIDR 文本。</param>
    /// <param name="expectedFamily">期望地址族。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>规范化网段。</returns>
    public static CidrBlock Parse(string text, AddressFamily expectedFamily, string source) {
        if (string.IsNullOrWhiteSpace(text))
            throw SimpleYaml.Fail(source, null, "CIDR 不能为空");
        var slash = text.IndexOf('/');
        if (slash <= 0 || slash != text.LastIndexOf('/') || slash == text.Length - 1)
            throw SimpleYaml.Fail(source, null, $"非法 CIDR '{text}'（期望 address/prefix）");
        var ipPart = text[..slash];
        var prefixPart = text[(slash + 1)..];
        if (!IPAddress.TryParse(ipPart, out var ip))
            throw SimpleYaml.Fail(source, null, $"非法 CIDR '{text}'：IP 地址无法解析");
        if (ip.AddressFamily != expectedFamily)
            throw SimpleYaml.Fail(source, null, $"非法 CIDR '{text}'：地址族不匹配（期望 {expectedFamily}）");
        if (!int.TryParse(prefixPart, NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLength))
            throw SimpleYaml.Fail(source, null, $"非法 CIDR '{text}'：前缀长度不是整数");
        var maxBits = expectedFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixLength < 0 || prefixLength > maxBits)
            throw SimpleYaml.Fail(source, null, $"非法 CIDR '{text}'：前缀长度必须在 0..{maxBits} 之间");

        var bytes = ip.GetAddressBytes();
        MaskHostBits(bytes, prefixLength);
        var normalized = $"{new IPAddress(bytes)}/{prefixLength}";
        return new CidrBlock(expectedFamily, bytes, prefixLength, normalized);
    }

    /// <summary>判断地址字节是否落在当前网段内。</summary>
    /// <param name="bytes">地址字节（必须与网段地址族一致）。</param>
    /// <returns>命中返回 true。</returns>
    public bool Matches(byte[] bytes) {
        if (bytes.Length != _networkBytes.Length)
            return false;
        var fullBytes = PrefixLength / 8;
        var remainingBits = PrefixLength % 8;
        for (var i = 0; i < fullBytes; i++) {
            if (bytes[i] != _networkBytes[i])
                return false;
        }
        if (remainingBits > 0) {
            var mask = (byte)(0xFF << (8 - remainingBits));
            if ((bytes[fullBytes] & mask) != (_networkBytes[fullBytes] & mask))
                return false;
        }
        return true;
    }

    private static void MaskHostBits(byte[] bytes, int prefixLength) {
        var fullBytes = prefixLength / 8;
        var remainingBits = prefixLength % 8;
        if (remainingBits > 0) {
            var mask = (byte)(0xFF << (8 - remainingBits));
            bytes[fullBytes] &= mask;
            fullBytes++;
        }
        for (var i = fullBytes; i < bytes.Length; i++)
            bytes[i] = 0;
    }
}