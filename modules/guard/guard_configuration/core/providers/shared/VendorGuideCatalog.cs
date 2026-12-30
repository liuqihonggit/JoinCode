namespace Core.Configuration;

/// <summary>
/// 供应商登录引导信息 — 单一数据源为 <c>resources/guard/vendor_inferences.yml</c>。
/// <para>显示名、注册/创建 Key 的官方网址、内置接入点与接入点覆盖说明集中在此，
/// TUI 的 <c>/login</c> 与 GUI 的登录引导面共用，避免两端文案与网址漂移。</para>
/// </summary>
/// <param name="Vendor">供应商标识（小写，如 deepseek）。</param>
/// <param name="DisplayName">面向用户的显示名。</param>
/// <param name="ApiKeyEnvVar">凭据引用名（如 DEEPSEEK_API_KEY）。</param>
/// <param name="SignupUrl">注册账号并创建 API Key 的官方网址；未核实为 null。</param>
/// <param name="DefaultEndpoint">内置接入点；null 表示必须用户自备。</param>
/// <param name="EndpointHint">无内置端点或多站点时的补充指引。</param>
public sealed record VendorGuide(
    string Vendor,
    string DisplayName,
    string ApiKeyEnvVar,
    string? SignupUrl,
    string? DefaultEndpoint,
    string? EndpointHint) {

    /// <summary>协议字符串（openai-compatible / anthropic / azure 等）。</summary>
    public string Protocol { get; init; } = string.Empty;

    /// <summary>主配置文件路径（用户手改接入点的地方）。</summary>
    public string SettingsFilePath => AppDataConstants.Paths.SettingsFilePath;

    /// <summary>供应商子配置文件路径（GUI 模型页 baseURL 的落盘处，优先级高于 settings.yml）。</summary>
    public string EndpointConfigFilePath => Path.Combine(AppDataConstants.Paths.JccDirectory, "providers_llm", Vendor, "config.yml");

    /// <summary>settings.yml 里手改接入点的键名。</summary>
    public string EndpointConfigKey => $"vendor.{Vendor}.endpoint";

    /// <summary>临时覆盖接入点的环境变量名。</summary>
    public string EndpointEnvVar => "JCC_ENDPOINT";

    /// <summary>
    /// 生成给用户的「默认接入点 + 换端点时改哪个文件」说明。
    /// <para>同时点名主配置、子配置与环境变量三处，避免供应商换端点后用户不知道改哪里或改了不生效。</para>
    /// </summary>
    public string DescribeEndpointOverride() {
        var lines = new List<string> {
            DefaultEndpoint is null
                ? $"内置接入点：无（{DisplayName} 需要自备接入点）"
                : $"默认接入点：{DefaultEndpoint}",
            $"供应商更换接入点时，手动修改 {SettingsFilePath} 的 {EndpointConfigKey}（或设置环境变量 {EndpointEnvVar}）。",
            $"GUI 模型页的「接入点 / baseURL」写到 {EndpointConfigFilePath} 的 endpoint，优先级高于 settings.yml。",
        };
        if (!string.IsNullOrWhiteSpace(EndpointHint)) {
            lines.Add($"补充：{EndpointHint}");
        }
        return string.Join('\n', lines);
    }
}

/// <summary>
/// 供应商登录引导目录 — 从 <see cref="VendorInferencesData"/> 投影，供 TUI 与 GUI 共用。
/// </summary>
public static class VendorGuideCatalog {
    /// <summary>全部内置供应商引导信息（按 yml 顺序，大小写不敏感查询）。</summary>
    public static IReadOnlyList<VendorGuide> All { get; } = Build();

    private static readonly FrozenDictionary<string, VendorGuide> ByVendor = BuildIndex();

    private static FrozenDictionary<string, VendorGuide> BuildIndex() {
        var map = new Dictionary<string, VendorGuide>(StringComparer.OrdinalIgnoreCase);
        foreach (var guide in All) map.TryAdd(guide.Vendor, guide);
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>按供应商名查询引导信息（大小写不敏感）。</summary>
    public static VendorGuide? TryGet(string? vendor) =>
        string.IsNullOrWhiteSpace(vendor) ? null : ByVendor.GetValueOrDefault(vendor.Trim());

    private static IReadOnlyList<VendorGuide> Build() {
        var inferences = VendorInferencesData.Default.VendorInferences;
        return inferences.Select(pair => new VendorGuide(
            pair.Key,
            pair.Value.DisplayName ?? pair.Key,
            pair.Value.ApiKeyEnvVar ?? string.Empty,
            pair.Value.SignupUrl,
            pair.Value.DefaultEndpoint,
            pair.Value.EndpointHint) { Protocol = pair.Value.Protocol.ToValue() }).ToArray();
    }
}
