
namespace Core.Configuration.Providers;

/// <summary>
/// OpenAI 兼容协议供应商 — 通用实现，所有配置从 ProfileSettings 读取
/// 覆盖所有 OpenAI 兼容协议的供应商
/// </summary>
public sealed class OpenAiCompatibleProviderDefinition : IProviderDefinition {
    private readonly IModelConfigLoader _modelConfigLoader;
    private readonly string _providerName;
    private readonly string? _apiKeyEnvVar;
    private readonly string? _defaultEndpoint;

    /// <summary>
    /// 构造 OpenAI 兼容供应商定义
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器</param>
    /// <param name="providerName">供应商标识（settings.yml vendor 键 / VendorKind 值）</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名</param>
    /// <param name="defaultEndpoint">内置预设端点（ADR 0197）— null 表示必须用户自行配置 endpoint。</param>
    public OpenAiCompatibleProviderDefinition(IModelConfigLoader modelConfigLoader, string providerName, string? apiKeyEnvVar = null, string? defaultEndpoint = null) {
        _modelConfigLoader = modelConfigLoader;
        _providerName = providerName;
        _apiKeyEnvVar = apiKeyEnvVar;
        _defaultEndpoint = defaultEndpoint;
    }

    /// <inheritdoc />
    public VendorKind Vendor => VendorKindExtensions.FromValue(_providerName) ?? VendorKind.OpenAi;

    /// <inheritdoc />
    public ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;

    /// <inheritdoc />
    public string ProviderName => _providerName;

    /// <inheritdoc />
    public string DisplayName => _providerName;

    /// <inheritdoc />
    public string DefaultModelId => _modelConfigLoader.GetDefaultModelId(_providerName);

    /// <inheritdoc />
    public string DefaultFastModelId => _modelConfigLoader.GetDefaultFastModelId(_providerName);

    /// <inheritdoc />
    public string? DefaultEndpoint => _defaultEndpoint;

    /// <inheritdoc />
    public string? ApiKeyEnvironmentVariable => _apiKeyEnvVar;

    /// <inheritdoc />
    public string? EndpointEnvironmentVariable => null;

    /// <inheritdoc />
    public string GetBaseUrl(ProviderConfig config) {
        // 用户显式 endpoint > 内置预设端点（ADR 0197）> OpenAI 官方端点（仅无预设供应商的最后兜底）
        var endpoint = !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint : _defaultEndpoint;
        return !string.IsNullOrEmpty(endpoint) ? endpoint.TrimEnd('/') + "/" : JccEndpoints.OpenAiApiBase;
    }

    /// <inheritdoc />
    public string GetChatEndpoint(ProviderConfig config) {
        if (config.ProtocolKind == ProtocolKind.OpenAiResponses)
            return "responses";
        if (!string.IsNullOrEmpty(config.Endpoint) && config.Endpoint.TrimEnd('/').EndsWith("chat/completions", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return "chat/completions";
    }

    /// <inheritdoc />
    public void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey))
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
    }

    /// <inheritdoc />
    /// <remarks>
    /// 显式声明了 envVar 就只认它（与 Anthropic 兼容定义同一口径）：DEEPSEEK_API_KEY 缺失时
    /// 回退 OPENAI_API_KEY 会把用户没给该供应商的密钥静默发到它的端点，401 也指错供应商。
    /// 仅当定义没声明 envVar（自定义 OpenAI 兼容端点）时才回退 OPENAI_API_KEY。
    /// </remarks>
    public string? ResolveApiKeyFromEnv() {
        if (_apiKeyEnvVar is not null)
            return Environment.GetEnvironmentVariable(_apiKeyEnvVar);
        return Environment.GetEnvironmentVariable(ProviderEnvVar.OpenAiApiKey.ToValue());
    }

    /// <inheritdoc />
    public bool IsValid(ProviderConfig config)
        => !string.IsNullOrWhiteSpace(config.ApiKey) || config.EnableOAuthTokenSupport;

    /// <inheritdoc />
    public IEnumerable<ModelEntry> AvailableModels => _modelConfigLoader.GetModels(_providerName);

    /// <inheritdoc />
    public string? ResolveAlias(string input) => _modelConfigLoader.ResolveAlias(_providerName, input);

    /// <inheritdoc />
    public bool SupportsFastMode(string modelId) => _modelConfigLoader.SupportsFastMode(_providerName, modelId);

    /// <inheritdoc />
    public bool SupportsEffort(string modelId) => _modelConfigLoader.SupportsEffort(_providerName, modelId);

    /// <inheritdoc />
    public bool SupportsMaxEffort(string modelId) => _modelConfigLoader.SupportsMaxEffort(_providerName, modelId);

    /// <inheritdoc />
    public bool SupportsThinkingMode(string modelId) => _modelConfigLoader.SupportsThinkingMode(_providerName, modelId);

    /// <inheritdoc />
    public bool SupportsModality(string modelId, ModelModalityKind modality) => _modelConfigLoader.SupportsModality(_providerName, modelId, modality);

    /// <inheritdoc />
    public ModelModalityKind GetModalities(string modelId) => _modelConfigLoader.GetModalities(_providerName, modelId);
}