namespace Core.Configuration.Providers;

/// <summary>
/// Azure OpenAI 供应商 — OAuth + 复合认证 + 特殊 URL 格式。
/// 公共模型目录/能力查询由 <see cref="ProviderDefinitionBase"/> 提供，本类只声明 Azure 协议差异。
/// </summary>
public sealed class AzureProviderDefinition : ProviderDefinitionBase {
    /// <summary>
    /// 构造 Azure OpenAI 供应商定义。
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器。</param>
    public AzureProviderDefinition(IModelConfigLoader modelConfigLoader)
        : base(modelConfigLoader, VendorKind.Azure.ToValue(), ProviderEnvVar.AzureOpenAiApiKey.ToValue(), null) { }

    /// <inheritdoc />
    public override VendorKind Vendor => VendorKind.Azure;

    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Azure;

    /// <inheritdoc />
    public override string DisplayName => "Azure OpenAI";

    /// <inheritdoc />
    public override string? EndpointEnvironmentVariable => ProviderEnvVar.AzureOpenAiEndpoint.ToValue();

    /// <inheritdoc />
    public override string? DefaultApiVersion => "2024-02-01";

    /// <inheritdoc />
    public override string GetBaseUrl(ProviderConfig config)
        => $"{config.Endpoint?.TrimEnd('/')}/openai/deployments/{config.ModelId}";

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config)
        => $"chat/completions?api-version={config.ApiVersion}";

    /// <inheritdoc />
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey))
            client.DefaultRequestHeaders.Add("api-key", config.ApiKey);
    }

    /// <inheritdoc />
    public override string? ResolveEndpointFromEnv()
        => Environment.GetEnvironmentVariable(ProviderEnvVar.AzureOpenAiEndpoint.ToValue());

    /// <inheritdoc />
    public override bool IsValid(ProviderConfig config)
        => !string.IsNullOrWhiteSpace(config.ApiKey) && !string.IsNullOrWhiteSpace(config.Endpoint);

    /// <inheritdoc />
    public override bool IsCompoundAuthFormat(string apiKey) => apiKey.StartsWith("{");

    /// <inheritdoc />
    public override bool SupportsOAuth => true;

    /// <inheritdoc />
    public override OAuthConfig? GetOAuthConfig() => new() {
        Provider = VendorKindEnumConstants.Azure,
        ClientId = ClientId.From(Environment.GetEnvironmentVariable(JccEnvVar.AzureClientId.ToValue())),
        AuthorizationEndpoint = JccEndpointsResolver.AzureOAuthAuthorizeUrl,
        TokenEndpoint = JccEndpointsResolver.AzureOAuthTokenUrl,
        RedirectUri = JccEndpoints.AzureOAuthRedirectUri,
        Scope = new List<string> { JccEndpoints.AzureOAuthScope }
    };

    /// <inheritdoc />
    public override bool TryExtractApiKeyFromCompound(string apiKey, [NotNullWhen(true)] out string? extractedApiKey) {
        extractedApiKey = null;
        Dictionary<string, string>? data;
        try {
            data = RelaxedJsonSerializer.Deserialize(apiKey, ConfigJsonContext.Default.DictionaryStringString);
        } catch (Exception) {
            return false;
        }

        if (data is null || !data.TryGetValue("apiKey", out var key) || string.IsNullOrEmpty(key)) {
            return false;
        }

        extractedApiKey = key;
        return true;
    }

    /// <inheritdoc />
    public override bool RequiresInteractiveEndpoint => true;

    /// <inheritdoc />
    public override string? EndpointPromptText => "请输入 Azure OpenAI Endpoint（如 https://your-resource.openai.azure.com）";

    /// <inheritdoc />
    public override string? EndpointRequiredMessage => "Azure OpenAI 必须提供 Endpoint，配置已取消。";

    /// <inheritdoc />
    public override string SerializeAuthCredentials(string apiKey, string? endpoint) {
        var authData = new Dictionary<string, string> {
            ["endpoint"] = endpoint ?? string.Empty,
            ["apiKey"] = apiKey
        };
        return RelaxedJsonSerializer.SerializeCompact(authData, ConfigJsonContext.Default);
    }

    /// <inheritdoc />
    protected override string ProviderConfigKey => VendorKindEnumConstants.OpenAi;
}