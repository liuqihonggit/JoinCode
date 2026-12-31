namespace JoinCode.Gui.WebHost;

/// <summary>
/// GUI 供应商/登录引导目录 — 把共享 <see cref="VendorProfileCatalog"/>（内置预设 + 用户自定义 vendors.yml）
/// 与当前凭据状态、配置接入点合成前端可渲染视图。
/// <para>单一真相：网址/内置端点/手改说明/协议/模型/思考深度来自 L1 Guard.Configuration 的共享档案层，
/// 密钥状态来自共享 auth.yml 与环境变量，当前接入点来自 settings.yml/providers_llm 子文件，与 TUI 同源（ADR 0255）。</para>
/// </summary>
internal sealed class DshLoginGuideCatalog {
    private readonly IFileSystem _fs;
    private readonly AppDataPaths _paths;
    private readonly DshCredentialStore _credentials;

    /// <summary>连接测试 HTTP 处理器工厂（默认真实网络；测试注入伪处理器）。</summary>
    internal Func<HttpMessageHandler> TesterHandlerFactory { get; set; } = () => new HttpClientHandler();

    internal DshLoginGuideCatalog(IFileSystem fs, AppDataPaths paths, DshCredentialStore credentials) {
        _fs = fs;
        _paths = paths;
        _credentials = credentials;
    }

    /// <summary>构建供应商/登录引导视图（预设在前，自定义在后；自定义受开关门控）。</summary>
    internal async Task<DshLoginGuideView> DescribeAsync(CancellationToken cancellationToken) {
        var settings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, _paths.JccDirectory, cancellationToken).ConfigureAwait(false);
        var includeCustom = JccFeatureFlags.CustomVendorEnabled;
        var notice = (string?)null;
        var profiles = new List<VendorProfile>(VendorProfileStore.Presets);
        if (includeCustom) {
            try {
                profiles.AddRange(await VendorProfileStore.LoadCustomAsync(_fs, _paths, cancellationToken).ConfigureAwait(false));
            } catch (VendorValidationException ex) {
                notice = ex.Message;
            }
        }
        var refs = profiles.Select(profile => KeyRefOf(profile)).ToList();
        var states = await _credentials.DescribeAsync(refs, cancellationToken).ConfigureAwait(false);
        var activeProfile = settings?.Current?.Profile;
        var vendors = new List<DshLoginGuideVendor>(profiles.Count);
        foreach (var profile in profiles) {
            var keyRef = KeyRefOf(profile);
            var state = states[keyRef];
            var configuredEndpoint = settings?.Vendor is { } vendor && vendor.TryGetValue(profile.Vendor, out var configured)
                ? configured.Endpoint
                : null;
            var defaultEndpoint = string.IsNullOrWhiteSpace(profile.Endpoint) ? null : profile.Endpoint;
            vendors.Add(ToVendor(profile, keyRef, state, defaultEndpoint, configuredEndpoint, activeProfile));
        }
        return new DshLoginGuideView {
            Enabled = JccFeatureFlags.LoginGuideEnabled,
            OpenBrowser = JccFeatureFlags.LoginGuideOpenBrowserEnabled,
            CustomVendorEnabled = includeCustom,
            TestConnectionEnabled = JccFeatureFlags.CustomVendorTestConnectionEnabled,
            Notice = notice,
            Vendors = vendors,
        };
    }

    /// <summary>保存（新增或更新）自定义供应商 — 校验/落盘/存密钥全部委托共享 <see cref="VendorProfileStore"/>。</summary>
    internal async Task<VendorProfile> SaveCustomAsync(DshVendorSaveArgs request, CancellationToken cancellationToken) {
        var input = new VendorProfileInput {
            Vendor = request.Vendor ?? string.Empty,
            DisplayName = request.DisplayName ?? string.Empty,
            Protocol = request.Protocol ?? string.Empty,
            Endpoint = request.Endpoint ?? string.Empty,
            Model = request.Model ?? string.Empty,
            Effort = request.Effort ?? string.Empty,
            ApiKey = SecretString.From(request.ApiKey),
            ApiKeyEnvVar = request.ApiKeyEnvVar ?? string.Empty,
            ModelsEndpoint = request.ModelsEndpoint ?? string.Empty,
        };
        return await VendorProfileStore.SaveCustomAsync(_fs, input, _paths, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>删除自定义供应商（内置预设拒绝）；返回是否确实移除。</summary>
    internal Task<bool> RemoveCustomAsync(string vendor, CancellationToken cancellationToken)
        => VendorProfileStore.RemoveCustomAsync(_fs, vendor, _paths, cancellationToken);

    /// <summary>按名称查合并目录中的供应商档案（预设或自定义）。</summary>
    internal async Task<VendorProfile?> FindProfileAsync(string vendor, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(vendor)) return null;
        var catalog = await VendorProfileStore.LoadCatalogAsync(_fs, _paths, cancellationToken).ConfigureAwait(false);
        return catalog.TryGet(vendor.Trim());
    }

    /// <summary>
    /// 连接测试 — 表单字段优先，缺省字段与 API Key 回退已保存供应商档案 / 环境变量 / auth.yml；
    /// 实际探测委托共享 <see cref="VendorConnectionTester"/>，与 TUI <c>/vendor test</c> 同一实现。
    /// </summary>
    internal async Task<VendorConnectionTestResult> TestConnectionAsync(DshVendorTestArgs request, CancellationToken cancellationToken) {
        var vendor = (request.Vendor ?? string.Empty).Trim().ToLowerInvariant();
        var protocol = (request.Protocol ?? string.Empty).Trim();
        var endpoint = (request.Endpoint ?? string.Empty).Trim();
        var model = (request.Model ?? string.Empty).Trim();
        var apiKey = (request.ApiKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(apiKey) && vendor.Length > 0) {
            apiKey = await ResolveSavedApiKeyAsync(vendor, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        }
        if ((string.IsNullOrEmpty(protocol) || string.IsNullOrEmpty(endpoint)) && vendor.Length > 0) {
            var saved = await FindProfileAsync(vendor, cancellationToken).ConfigureAwait(false);
            if (saved is not null) {
                protocol = string.IsNullOrEmpty(protocol) ? saved.Protocol : protocol;
                endpoint = string.IsNullOrEmpty(endpoint) ? saved.Endpoint : endpoint;
                model = string.IsNullOrEmpty(model) ? saved.Model : model;
            }
        }
        var tester = new VendorConnectionTester { HandlerFactory = TesterHandlerFactory };
        return await tester.TestAsync(new VendorConnectionTestRequest {
            Vendor = vendor,
            Protocol = protocol,
            Endpoint = endpoint,
            Model = model,
            ApiKey = apiKey,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>已保存 API Key：环境变量优先（按供应商档案），其次共享 auth.yml。</summary>
    private async Task<string?> ResolveSavedApiKeyAsync(string vendor, CancellationToken cancellationToken) {
        var profile = await FindProfileAsync(vendor, cancellationToken).ConfigureAwait(false);
        if (profile is not null) {
            return await VendorProfileStore.ResolveApiKeyAsync(profile, _fs, _paths, cancellationToken).ConfigureAwait(false);
        }
        var stored = await ConfigLoader.LoadStoredApiKeyAsync(vendor, _fs, cancellationToken, _paths).ConfigureAwait(false);
        return string.IsNullOrEmpty(stored) ? null : stored;
    }

    private DshLoginGuideVendor ToVendor(VendorProfile profile, string keyRef, DshCredentialState state, string? defaultEndpoint, string? configuredEndpoint, string? activeProfile) => new() {
        Vendor = profile.Vendor,
        DisplayName = profile.DisplayName,
        SignupUrl = profile.SignupUrl,
        ApiKeyRef = keyRef,
        DefaultEndpoint = defaultEndpoint,
        EffectiveEndpoint = configuredEndpoint ?? defaultEndpoint,
        EndpointConfigKey = profile.EndpointConfigKey,
        EndpointConfigFilePath = profile.IsCustom
            ? VendorProfileStore.GetVendorsFilePath(_paths)
            : Path.Combine(_paths.JccDirectory, "providers_llm", profile.Vendor, "config.yml"),
        SettingsFilePath = profile.IsCustom ? VendorProfileStore.GetVendorsFilePath(_paths) : _paths.SettingsFilePath,
        EndpointEnvVar = profile.EndpointEnvVar,
        EndpointHint = profile.EndpointHint,
        EndpointOverrideText = profile.DescribeEndpointOverride(_paths),
        Protocol = profile.Protocol,
        Model = profile.Model,
        Effort = profile.Effort,
        IsCustom = profile.IsCustom,
        Editable = profile.IsCustom,
        Configured = state.Configured,
        CredentialSource = state.Source,
        Writable = state.Writable,
        Active = string.Equals(activeProfile, profile.Vendor, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>凭据引用名（与 DshCredentialStore 路由表同一推导：大写 + 非字母数字折下划线 + _API_KEY）。</summary>
    private static string KeyRefOf(VendorProfile profile) => DshCredentialStore.DeriveKeyRef(profile.Vendor);

    /// <summary>
    /// 用系统默认程序打开主配置文件（用户手动改 vendor.&lt;name&gt;.endpoint 的入口）。
    /// <para>路径固定来自注入的 <see cref="AppDataPaths"/>，不接受前端传入路径，避免任意文件打开。</para>
    /// </summary>
    internal (bool Ok, string Message) OpenSettingsFile() {
        var path = _paths.SettingsFilePath;
        try {
            using var process = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return (true, path);
        } catch (Exception ex) {
            return (false, $"无法自动打开 {path}（{ex.Message}）；请手动用文本编辑器打开该文件，在 vendor.<供应商>.endpoint 中填写接入点。");
        }
    }
}

/// <summary>供应商/登录引导视图（<c>loginGuide/catalog</c> 返回值）。</summary>
internal sealed class DshLoginGuideView {
    /// <summary>登录引导总开关是否启用。</summary>
    public bool Enabled { get; init; }
    /// <summary>是否允许打开供应商注册页。</summary>
    public bool OpenBrowser { get; init; }
    /// <summary>自定义供应商总开关是否启用（关闭时前端隐藏自定义表单）。</summary>
    public bool CustomVendorEnabled { get; init; }
    /// <summary>连接测试子开关是否启用（关闭时「测试连接」按钮禁用）。</summary>
    public bool TestConnectionEnabled { get; init; }
    /// <summary>目录加载提示（如 vendors.yml 损坏被忽略）。</summary>
    public string? Notice { get; init; }
    /// <summary>供应商清单（预设在前，自定义在后）。</summary>
    public List<DshLoginGuideVendor> Vendors { get; init; } = [];
}

/// <summary>单个供应商的登录引导 + 自定义档案视图。</summary>
internal sealed class DshLoginGuideVendor {
    /// <summary>供应商标识。</summary>
    public string Vendor { get; init; } = string.Empty;
    /// <summary>面向用户的显示名。</summary>
    public string DisplayName { get; init; } = string.Empty;
    /// <summary>注册/创建 Key 的官方网址（自定义可为 null）。</summary>
    public string? SignupUrl { get; init; }
    /// <summary>凭据引用名（如 DEEPSEEK_API_KEY）。</summary>
    public string ApiKeyRef { get; init; } = string.Empty;
    /// <summary>内置默认接入点；null 表示需自备。</summary>
    public string? DefaultEndpoint { get; init; }
    /// <summary>当前配置生效的接入点（用户覆盖优先于内置默认）。</summary>
    public string? EffectiveEndpoint { get; init; }
    /// <summary>主配置文件中手改接入点的键名。</summary>
    public string EndpointConfigKey { get; init; } = string.Empty;
    /// <summary>GUI 模型页 baseURL 的落盘文件路径（自定义为 vendors.yml）。</summary>
    public string EndpointConfigFilePath { get; init; } = string.Empty;
    /// <summary>主配置文件路径（自定义为 vendors.yml）。</summary>
    public string SettingsFilePath { get; init; } = string.Empty;
    /// <summary>临时覆盖接入点的环境变量名。</summary>
    public string EndpointEnvVar { get; init; } = string.Empty;
    /// <summary>无内置端点或多站点时的补充指引。</summary>
    public string? EndpointHint { get; init; }
    /// <summary>面向用户的接入点覆盖说明（含文件路径与键名）。</summary>
    public string EndpointOverrideText { get; init; } = string.Empty;
    /// <summary>协议字符串（openai-compatible / anthropic / azure / responses）。</summary>
    public string Protocol { get; init; } = string.Empty;
    /// <summary>默认模型名称（自定义必填；预设可为空）。</summary>
    public string Model { get; init; } = string.Empty;
    /// <summary>思考深度（low/medium/high/max/auto）。</summary>
    public string Effort { get; init; } = string.Empty;
    /// <summary>是否用户自定义供应商（来源 vendors.yml）。</summary>
    public bool IsCustom { get; init; }
    /// <summary>是否允许在面板中编辑/删除（仅自定义供应商）。</summary>
    public bool Editable { get; init; }
    /// <summary>是否已配置密钥。</summary>
    public bool Configured { get; init; }
    /// <summary>密钥来源（env / stored / null）。</summary>
    public string? CredentialSource { get; init; }
    /// <summary>本页是否允许写入该引用。</summary>
    public bool Writable { get; init; }
    /// <summary>是否为当前会话供应商。</summary>
    public bool Active { get; init; }
}
