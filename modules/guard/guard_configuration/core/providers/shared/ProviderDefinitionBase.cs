namespace Core.Configuration.Providers;

/// <summary>
/// 供应商定义抽象父类 — 收敛所有供应商共用的模型目录/别名/能力查询、默认端点与密钥环境变量字段。
/// 子类只声明协议差异：认证头、端点拼接、协议判定与厂商特有配置。
/// </summary>
public abstract class ProviderDefinitionBase : IProviderDefinition {
    /// <summary>模型配置加载器。</summary>
    protected readonly IModelConfigLoader ModelConfigLoader;

    private readonly string _providerName;
    private readonly string? _apiKeyEnvVar;
    private readonly string? _defaultEndpoint;

    /// <summary>
    /// 初始化供应商定义公共字段。
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器。</param>
    /// <param name="providerName">供应商标识（settings.yml vendor 键 / VendorKind 值）。</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名；null 表示由子类回退默认值。</param>
    /// <param name="defaultEndpoint">内置预设端点；null 表示无预设。</param>
    protected ProviderDefinitionBase(IModelConfigLoader modelConfigLoader, string providerName, string? apiKeyEnvVar, string? defaultEndpoint) {
        ModelConfigLoader = modelConfigLoader;
        _providerName = providerName;
        _apiKeyEnvVar = apiKeyEnvVar;
        _defaultEndpoint = defaultEndpoint;
    }

    /// <summary>读取模型目录时使用的配置键，默认等于供应商标识。</summary>
    protected virtual string ProviderConfigKey => _providerName;

    /// <summary>构造时显式声明的 API Key 环境变量名；null 表示未声明。</summary>
    protected string? ApiKeyEnvVarOverride => _apiKeyEnvVar;

    /// <inheritdoc />
    public abstract VendorKind Vendor { get; }

    /// <inheritdoc />
    public abstract ProtocolKind Protocol { get; }

    /// <inheritdoc />
    public string ProviderName => _providerName;

    /// <inheritdoc />
    public virtual string DisplayName => _providerName;

    /// <inheritdoc />
    public string DefaultModelId => ModelConfigLoader.GetDefaultModelId(ProviderConfigKey);

    /// <inheritdoc />
    public string DefaultFastModelId => ModelConfigLoader.GetDefaultFastModelId(ProviderConfigKey);

    /// <inheritdoc />
    public string? DefaultEndpoint => _defaultEndpoint;

    /// <inheritdoc />
    public virtual string? ApiKeyEnvironmentVariable => _apiKeyEnvVar;

    /// <inheritdoc />
    public virtual string? EndpointEnvironmentVariable => null;

    /// <inheritdoc />
    public virtual string? DefaultApiVersion => null;

    /// <inheritdoc />
    public virtual string? ResolveEndpointFromEnv() => null;

    /// <inheritdoc />
    public abstract bool IsValid(ProviderConfig config);

    /// <inheritdoc />
    public virtual string? ResolveApiKeyFromEnv()
        => _apiKeyEnvVar is not null ? Environment.GetEnvironmentVariable(_apiKeyEnvVar) : null;

    /// <inheritdoc />
    public virtual IEnumerable<ModelEntry> AvailableModels => ModelConfigLoader.GetModels(ProviderConfigKey);

    /// <inheritdoc />
    public virtual string? ResolveAlias(string input) => ModelConfigLoader.ResolveAlias(ProviderConfigKey, input);

    /// <inheritdoc />
    public virtual bool SupportsFastMode(string modelId) => ModelConfigLoader.SupportsFastMode(ProviderConfigKey, modelId);

    /// <inheritdoc />
    public virtual bool SupportsEffort(string modelId) => ModelConfigLoader.SupportsEffort(ProviderConfigKey, modelId);

    /// <inheritdoc />
    public virtual bool SupportsMaxEffort(string modelId) => ModelConfigLoader.SupportsMaxEffort(ProviderConfigKey, modelId);

    /// <summary>检查模型是否支持思考模式。</summary>
    /// <param name="modelId">模型 ID。</param>
    public virtual bool SupportsThinkingMode(string modelId) => ModelConfigLoader.SupportsThinkingMode(ProviderConfigKey, modelId);

    /// <inheritdoc />
    public virtual bool SupportsModality(string modelId, ModelModalityKind modality) => ModelConfigLoader.SupportsModality(ProviderConfigKey, modelId, modality);

    /// <inheritdoc />
    public virtual ModelModalityKind GetModalities(string modelId) => ModelConfigLoader.GetModalities(ProviderConfigKey, modelId);

    /// <inheritdoc />
    public abstract string GetBaseUrl(ProviderConfig config);

    /// <inheritdoc />
    public abstract string GetChatEndpoint(ProviderConfig config);

    /// <inheritdoc />
    public abstract void ConfigureHttpClient(HttpClient client, ProviderConfig config);

    /// <inheritdoc />
    public virtual bool SupportsOAuth => false;

    /// <inheritdoc />
    public virtual OAuthConfig? GetOAuthConfig() => null;

    /// <inheritdoc />
    public virtual bool IsCompoundAuthFormat(string apiKey) => false;

    /// <inheritdoc />
    public virtual bool TryExtractApiKeyFromCompound(string apiKey, [NotNullWhen(true)] out string? extractedApiKey) {
        extractedApiKey = null;
        return false;
    }

    /// <inheritdoc />
    public virtual bool RequiresInteractiveEndpoint => false;

    /// <inheritdoc />
    public virtual string SerializeAuthCredentials(string apiKey, string? endpoint) => apiKey;

    /// <inheritdoc />
    public virtual string? EndpointPromptText => null;

    /// <inheritdoc />
    public virtual string? EndpointRequiredMessage => null;
}