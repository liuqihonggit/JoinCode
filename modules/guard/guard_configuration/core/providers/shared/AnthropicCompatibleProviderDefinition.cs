
namespace Core.Configuration.Providers;

/// <summary>
/// Anthropic 兼容协议供应商 — 通用实现,任何供应商(含 DeepSeek)配 protocol:"anthropic" 即用此类
/// 对齐 OpenAiCompatibleProviderDefinition 的通用化模式:供应商身份从 providerName 推导,不硬编码
/// 协议固有:x-api-key 认证 + v1/messages 端点 + anthropic-version 头
/// 配置大于代码:endpoint 优先取 settings.yml 的 vendor.&lt;name&gt;.endpoint,其次取 vendor_inferences.yml 的内置预设(ADR 0197),
/// 两者都没有且非 Anthropic 供应商时抛异常避免静默错发
/// </summary>
public sealed class AnthropicCompatibleProviderDefinition : IProviderDefinition {
    private readonly IModelConfigLoader _modelConfigLoader;
    private readonly string _providerName;
    private readonly string? _apiKeyEnvVar;
    private readonly string? _anthropicBeta;
    private readonly string? _defaultEndpoint;

    /// <summary>
    /// Anthropic 协议默认 beta 特性串 — Anthropic 供应商未配置时回退使用,保持 prompt caching 等特性兼容
    /// </summary>
    private const string DefaultAnthropicBeta = "prompt-caching-2024-07-31,prompt-caching-scope-2026-01-05,context-management-2025-06-27";

    /// <summary>
    /// 构造 Anthropic 兼容协议供应商定义
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器</param>
    /// <param name="providerName">供应商标识（settings.yml vendor 键 / VendorKind 值）</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名</param>
    /// <param name="anthropicBeta">anthropic-beta 头值；缺省时 Anthropic 供应商回退默认特性串，其他供应商不发该头</param>
    /// <param name="defaultEndpoint">内置预设端点（ADR 0197）— null 表示必须用户自行配置 endpoint。</param>
    public AnthropicCompatibleProviderDefinition(IModelConfigLoader modelConfigLoader, string providerName = VendorKindEnumConstants.Anthropic, string? apiKeyEnvVar = null, string? anthropicBeta = null, string? defaultEndpoint = null) {
        _modelConfigLoader = modelConfigLoader;
        _providerName = providerName;
        _apiKeyEnvVar = apiKeyEnvVar;
        _anthropicBeta = ResolveAnthropicBeta(anthropicBeta);
        _defaultEndpoint = defaultEndpoint;
    }

    /// <summary>
    /// 解析 anthropic-beta 头值 — 用户配置优先,Anthropic 供应商未配置回退默认,其他供应商未配置则不发(安全)
    /// </summary>
    private string? ResolveAnthropicBeta(string? configured) {
        if (configured is not null) return configured;
        if (string.Equals(_providerName, VendorKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase))
            return DefaultAnthropicBeta;
        return null;
    }

    /// <inheritdoc />
    public VendorKind Vendor => VendorKindExtensions.FromValue(_providerName) ?? VendorKind.Anthropic;
    /// <inheritdoc />
    public ProtocolKind Protocol => ProtocolKind.Anthropic;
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
    public string? ApiKeyEnvironmentVariable => _apiKeyEnvVar ?? ProviderEnvVar.AnthropicApiKey.ToValue();
    /// <inheritdoc />
    public string? EndpointEnvironmentVariable => null;

    /// <summary>
    /// 获取基础 URL — 用户配置 endpoint > 内置预设端点 > Anthropic 官方兜底,其他供应商未配置时抛异常避免静默错发
    /// </summary>
    public string GetBaseUrl(ProviderConfig config) {
        var endpoint = !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint : _defaultEndpoint;
        if (!string.IsNullOrEmpty(endpoint))
            return endpoint.TrimEnd('/') + "/";
        if (string.Equals(_providerName, VendorKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase))
            return JccEndpoints.AnthropicApiBase;
        throw new InvalidOperationException(
            $"供应商 '{_providerName}' 使用 Anthropic 协议但未配置 endpoint。" +
            $"请在 settings.json 的 vendor.{_providerName}.endpoint 配置 Anthropic 兼容端点" +
            $"(如 DeepSeek 为 https://api.deepseek.com/anthropic)。");
    }

    /// <inheritdoc />
    public string GetChatEndpoint(ProviderConfig config) => "v1/messages";

    /// <summary>
    /// 配置 HttpClient — Anthropic 协议固有认证头(x-api-key + anthropic-version)
    /// anthropic-beta 头按配置发送:用户配置 > Anthropic 供应商默认 > 其他供应商不发(避免 DeepSeek 等不支持的特性报错)
    /// </summary>
    public void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey)) {
            client.DefaultRequestHeaders.Add("x-api-key", config.ApiKey);
            client.DefaultRequestHeaders.Add("anthropic-version", "2024-10-22");
            if (_anthropicBeta is not null)
                client.DefaultRequestHeaders.Add("anthropic-beta", _anthropicBeta);
        }
    }

    /// <summary>
    /// 从环境变量解析 API Key — 显式指定 envVar 时不回退,未指定时回退到 ANTHROPIC_API_KEY(兼容 Anthropic 默认)
    /// </summary>
    public string? ResolveApiKeyFromEnv() {
        if (_apiKeyEnvVar is not null)
            return Environment.GetEnvironmentVariable(_apiKeyEnvVar);
        return Environment.GetEnvironmentVariable(ProviderEnvVar.AnthropicApiKey.ToValue());
    }

    /// <inheritdoc />
    public bool IsValid(ProviderConfig config)
        => !string.IsNullOrWhiteSpace(config.ApiKey) || config.EnableOAuthTokenSupport;

    /// <inheritdoc />
    public bool SupportsWebSearch => true;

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