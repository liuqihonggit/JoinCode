namespace Core.Configuration;

/// <summary>
/// 统一供应商档案 — 内置预设与用户自定义共用同一形状（ADR 0255）。
/// <para>自定义字段（协议 / 接入点 / 模型 / 思考深度 / 凭据引用）全部是字符串；
/// 预设只比自定义多出登录引导信息（显示名、注册网址、接入点提示）。</para>
/// </summary>
public sealed record VendorProfile {
    /// <summary>供应商标识（小写字母开头，仅字母/数字/下划线/连字符）。</summary>
    public required string Vendor { get; init; }

    /// <summary>面向用户的显示名。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>协议字符串（如 openai-compatible / anthropic / azure / responses）。</summary>
    public required string Protocol { get; init; }

    /// <summary>API Key 环境变量名（凭据引用名，如 MY_VENDOR_API_KEY）。</summary>
    public string ApiKeyEnvVar { get; init; } = string.Empty;

    /// <summary>接入点地址（预设为内置端点，自定义为用户填写值）。</summary>
    public string Endpoint { get; init; } = string.Empty;

    /// <summary>默认模型名称（自定义必填；预设可为空）。</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>思考深度（low/medium/high/max/auto）。</summary>
    public string Effort { get; init; } = string.Empty;

    /// <summary>模型列表拉取相对路径（可选）。</summary>
    public string ModelsEndpoint { get; init; } = string.Empty;

    /// <summary>注册账号并创建 API Key 的官方网址（预设通常有，自定义可为 null）。</summary>
    public string? SignupUrl { get; init; }

    /// <summary>无内置端点或多站点时的补充指引（预设通常有）。</summary>
    public string? EndpointHint { get; init; }

    /// <summary>是否内置预设（来自 <c>resources/guard/vendor_inferences.yml</c>）。</summary>
    public bool IsPreset { get; init; }

    /// <summary>是否用户自定义供应商。</summary>
    public bool IsCustom => !IsPreset;

    /// <summary>主配置文件路径（用户手改接入点的位置）。</summary>
    public string SettingsFilePath => AppDataConstants.Paths.SettingsFilePath;

    /// <summary>用户自定义供应商定义文件路径（<c>~/.jcc/vendors.yml</c>）。</summary>
    public string VendorsFilePath => VendorProfileStore.GetVendorsFilePath();

    /// <summary>供应商子配置文件路径（GUI 模型页 baseURL 的落盘处）。</summary>
    public string EndpointConfigFilePath =>
        Path.Combine(AppDataConstants.Paths.JccDirectory, "providers_llm", Vendor, "config.yml");

    /// <summary>settings.yml 里手改接入点的键名。</summary>
    public string EndpointConfigKey => $"vendor.{Vendor}.endpoint";

    /// <summary>vendors.yml 里自定义接入点的键名。</summary>
    public string VendorsEndpointKey => $"vendors.{Vendor}.endpoint";

    /// <summary>临时覆盖接入点的环境变量名。</summary>
    public string EndpointEnvVar => "JCC_ENDPOINT";

    /// <summary>转成 settings.yml 的供应商预设条目（自定义供应商由 vendors.yml 投影，模型同步进入模型目录）。</summary>
    public ProfileSettings ToProfileSettings() {
        var models = string.IsNullOrWhiteSpace(Model)
            ? new List<ModelItemConfig>()
            : [new ModelItemConfig { Id = Model, DisplayName = Model }];
        return new ProfileSettings {
            Provider = Vendor,
            Protocol = Protocol,
            Model = string.IsNullOrWhiteSpace(Model) ? null : Model,
            Endpoint = string.IsNullOrWhiteSpace(Endpoint) ? null : Endpoint,
            ApiKeyEnvVar = string.IsNullOrWhiteSpace(ApiKeyEnvVar) ? null : ApiKeyEnvVar,
            Models = models,
            ModelsEndpoint = string.IsNullOrWhiteSpace(ModelsEndpoint) ? null : ModelsEndpoint,
        };
    }

    /// <summary>生成给用户的「当前接入点 + 改哪个文件哪个键」说明。</summary>
    /// <param name="paths">应用数据路径；null 取进程默认（测试注入隔离路径时传入）。</param>
    public string DescribeEndpointOverride(AppDataPaths? paths = null) {
        var root = paths ?? AppDataConstants.Paths;
        var lines = new List<string> {
            string.IsNullOrWhiteSpace(Endpoint)
                ? $"内置接入点：无（{DisplayName} 需要自备接入点）"
                : $"当前接入点：{Endpoint}",
        };
        if (IsCustom) {
            lines.Add($"如需更换接入点，编辑 {VendorProfileStore.GetVendorsFilePath(root)} 的 {VendorsEndpointKey}（或在 TUI 运行 /vendor add、GUI 供应商面板修改）。");
        } else {
            lines.Add($"供应商更换接入点时，手动修改 {root.SettingsFilePath} 的 {EndpointConfigKey}（或设置环境变量 {EndpointEnvVar}）。");
            lines.Add($"GUI 模型页的「接入点 / baseURL」写到 {Path.Combine(root.JccDirectory, "providers_llm", Vendor, "config.yml")} 的 endpoint，优先级高于 settings.yml。");
        }
        if (!string.IsNullOrWhiteSpace(EndpointHint)) {
            lines.Add($"补充：{EndpointHint}");
        }
        return string.Join('\n', lines);
    }
}

/// <summary>用户自定义供应商输入 — 凭据字段为 <see cref="SecretString"/>，其余为字符串字段（表单/命令行原样传入，保存前统一校验与规范化）。</summary>
public sealed record VendorProfileInput {
    /// <summary>供应商标识。</summary>
    public string Vendor { get; init; } = string.Empty;

    /// <summary>显示名（留空则取供应商标识）。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>协议字符串。</summary>
    public string Protocol { get; init; } = string.Empty;

    /// <summary>接入点 URL。</summary>
    public string Endpoint { get; init; } = string.Empty;

    /// <summary>模型名称。</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>思考深度（留空默认 auto）。</summary>
    public string Effort { get; init; } = string.Empty;

    /// <summary>API Key 明文凭据（强类型 <see cref="SecretString"/>）；禁止写入日志、异常消息或用户可见文本，留空表示沿用已有存储值。</summary>
    public SecretString ApiKey { get; init; } = SecretString.Empty;

    /// <summary>API Key 环境变量名（留空自动派生）。</summary>
    public string ApiKeyEnvVar { get; init; } = string.Empty;

    /// <summary>模型列表拉取相对路径（可选）。</summary>
    public string ModelsEndpoint { get; init; } = string.Empty;
}

/// <summary>供应商档案校验失败 — 消息面向用户，可直接展示。</summary>
public sealed class VendorValidationException : Exception {
    /// <summary>构造校验失败异常。</summary>
    /// <param name="message">面向用户的错误说明。</param>
    public VendorValidationException(string message) : base(message) { }

    /// <summary>构造校验失败异常。</summary>
    /// <param name="message">面向用户的错误说明。</param>
    /// <param name="innerException">内层异常。</param>
    public VendorValidationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>自定义供应商定义文件（<c>~/.jcc/vendors.yml</c>）根 DTO — 与内置 vendor_inferences.yml 同形状的字符串字段。</summary>
public sealed class VendorsFile {
    /// <summary>文件版本号。</summary>
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    /// <summary>供应商名 → 档案条目（大小写不敏感）。</summary>
    [JsonPropertyName("vendors")]
    public Dictionary<string, VendorProfileEntry> Vendors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>vendors.yml 中的单条自定义供应商条目 — 全部字符串字段；预设只多出 signup_url/endpoint_hint 等引导信息。</summary>
public sealed class VendorProfileEntry {
    /// <summary>显示名。</summary>
    [JsonPropertyName("display_name")]
    public string? DisplayName { get; set; }

    /// <summary>协议字符串。</summary>
    [JsonPropertyName("protocol")]
    public string? Protocol { get; set; }

    /// <summary>API Key 环境变量名。</summary>
    [JsonPropertyName("api_key_env_var")]
    public string? ApiKeyEnvVar { get; set; }

    /// <summary>接入点 URL。</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }

    /// <summary>模型名称。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    /// <summary>思考深度。</summary>
    [JsonPropertyName("effort")]
    public string? Effort { get; set; }

    /// <summary>模型列表拉取相对路径。</summary>
    [JsonPropertyName("models_endpoint")]
    public string? ModelsEndpoint { get; set; }

    /// <summary>注册网址（可选，预设使用）。</summary>
    [JsonPropertyName("signup_url")]
    public string? SignupUrl { get; set; }

    /// <summary>接入点提示（可选，预设使用）。</summary>
    [JsonPropertyName("endpoint_hint")]
    public string? EndpointHint { get; set; }
}

/// <summary>合并后的供应商目录 — 内置预设 + 用户自定义，供 TUI/GUI 同源消费。</summary>
public sealed class VendorProfileCatalog {
    /// <summary>构造目录。</summary>
    /// <param name="presets">内置预设。</param>
    /// <param name="custom">用户自定义。</param>
    public VendorProfileCatalog(IReadOnlyList<VendorProfile> presets, IReadOnlyList<VendorProfile> custom) {
        Presets = presets;
        Custom = custom;
        All = [.. presets, .. custom];
        var byVendor = new Dictionary<string, VendorProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in All) byVendor.TryAdd(profile.Vendor, profile);
        _byVendor = byVendor.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private readonly FrozenDictionary<string, VendorProfile> _byVendor;

    /// <summary>全部供应商（预设在前，自定义在后）。</summary>
    public IReadOnlyList<VendorProfile> All { get; }

    /// <summary>内置预设。</summary>
    public IReadOnlyList<VendorProfile> Presets { get; }

    /// <summary>用户自定义。</summary>
    public IReadOnlyList<VendorProfile> Custom { get; }

    /// <summary>按名称查询（大小写不敏感）。</summary>
    /// <param name="vendor">供应商标识。</param>
    public VendorProfile? TryGet(string? vendor) {
        if (string.IsNullOrWhiteSpace(vendor)) return null;
        return _byVendor.GetValueOrDefault(vendor.Trim());
    }
}
