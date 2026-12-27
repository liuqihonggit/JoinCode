namespace Core.Configuration;

/// <summary>
/// vendor 推断配置数据 — 从内嵌 <c>resources/guard/vendor_inferences.yml</c> 读取。
/// <para>配置改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class VendorInferencesData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.vendor_inferences.yml";

    private static readonly Lazy<VendorInferencesData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private VendorInferencesData(FrozenDictionary<string, VendorInference> vendorInferences) {
        VendorInferences = vendorInferences;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static VendorInferencesData Default => SharedLazy.Value;

    /// <summary>vendor 名 → 推断信息（大小写不敏感）。</summary>
    internal FrozenDictionary<string, VendorInference> VendorInferences { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static VendorInferencesData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var map = SimpleYaml.TryGetMapping(root, "vendor_inferences", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'vendor_inferences'（不允许为空）");
        if (map.Children.Count == 0) {
            throw SimpleYaml.Fail(source, map, "缺少必填字段 'vendor_inferences'（不允许为空）");
        }

        var inferences = new Dictionary<string, VendorInference>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode vendorScalar || string.IsNullOrWhiteSpace(vendorScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'vendor_inferences' 的 vendor 名必须是非空标量");
            }
            if (VendorKindExtensions.FromValue(vendorScalar.Value) is null) {
                throw SimpleYaml.Fail(source, pair.Key,
                    $"'vendor_inferences' 的 vendor '{vendorScalar.Value}' 不是合法的 VendorKind 枚举值");
            }
            if (pair.Value is not YamlMappingNode entry) {
                throw SimpleYaml.Fail(source, pair.Value, $"vendor_inferences.{vendorScalar.Value} 必须是映射");
            }

            var protocolValue = SimpleYaml.RequireScalar(entry, "protocol", source);
            var protocol = ProtocolKindExtensions.FromValue(protocolValue)
                ?? throw SimpleYaml.Fail(source, entry,
                    $"vendor_inferences.{vendorScalar.Value}.protocol '{protocolValue}' 不是合法的 ProtocolKind 枚举值");

            var envVar = SimpleYaml.RequireScalar(entry, "api_key_env_var", source);
            if (ProviderEnvVarExtensions.FromValue(envVar) is null) {
                throw SimpleYaml.Fail(source, entry,
                    $"vendor_inferences.{vendorScalar.Value}.api_key_env_var '{envVar}' 不是合法的 ProviderEnvVar 枚举值");
            }

            var guide = new VendorInference(
                protocol,
                envVar,
                ParseEndpoint(entry, vendorScalar.Value, source),
                ParseOptionalText(entry, "display_name") ?? vendorScalar.Value,
                ParseHttpUrl(entry, "signup_url", vendorScalar.Value, source),
                ParseOptionalText(entry, "endpoint_hint"));

            if (!inferences.TryAdd(vendorScalar.Value, guide)) {
                throw SimpleYaml.Fail(source, pair.Key, $"'vendor_inferences' vendor '{vendorScalar.Value}' 重复");
            }
        }
        return new VendorInferencesData(inferences.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>读取可选纯文本字段（空白视为缺省）。</summary>
    private static string? ParseOptionalText(YamlMappingNode entry, string key) {
        var value = SimpleYaml.TryGetScalar(entry, key)?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>读取可选的注册/控制台网址；填了就必须是 http(s) 绝对地址，避免把用户引到错误站点。</summary>
    private static string? ParseHttpUrl(YamlMappingNode entry, string key, string vendor, string source) {
        var value = ParseOptionalText(entry, key);
        if (value is null) return null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)) {
            throw SimpleYaml.Fail(source, entry, $"vendor_inferences.{vendor}.{key} '{value}' 不是合法的 http(s) 绝对地址");
        }
        return value;
    }

    /// <summary>
    /// 解析可选的 default_endpoint — 缺省即 null（用户必须自行配置端点）；
    /// 填了就必须是 http(s) 绝对地址，否则 fail-closed，避免把写错的 URL 静默发到别处。
    /// </summary>
    private static string? ParseEndpoint(YamlMappingNode entry, string vendor, string source) {
        var endpoint = SimpleYaml.TryGetScalar(entry, "default_endpoint");
        if (string.IsNullOrWhiteSpace(endpoint)) return null;

        var trimmed = endpoint.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)) {
            throw SimpleYaml.Fail(source, entry,
                $"vendor_inferences.{vendor}.default_endpoint '{endpoint}' 不是合法的 http(s) 绝对地址");
        }

        return trimmed;
    }

    private static VendorInferencesData Load() {
        var assembly = typeof(VendorInferencesData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Configuration.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
