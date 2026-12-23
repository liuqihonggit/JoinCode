namespace Core.Configuration.Providers;

/// <summary>
/// Anthropic 兼容协议供应商 — 任何供应商（含 DeepSeek）配 protocol:"anthropic" 即用此类。
/// 公共模型目录/能力查询由 <see cref="ProviderDefinitionBase"/> 提供，本类只声明 Anthropic 协议差异：
/// x-api-key 认证、v1/messages 端点、anthropic-version / anthropic-beta 头与供应商身份推导。
/// 配置大于代码：endpoint 优先取 settings.yml 的 vendor.&lt;name&gt;.endpoint，其次取 vendor_inferences.yml 的内置预设（ADR 0197），
/// 两者都没有且非 Anthropic 供应商时抛异常避免静默错发。
/// </summary>
public sealed class AnthropicCompatibleProviderDefinition : ProviderDefinitionBase {
    private readonly string? _anthropicBeta;
    private readonly string? _apiKeyEnvVar;

    /// <summary>
    /// Anthropic 协议默认 beta 特性串 — Anthropic 供应商未配置时回退使用，保持 prompt caching 等特性兼容。
    /// </summary>
    private const string DefaultAnthropicBeta = "prompt-caching-2024-07-31,prompt-caching-scope-2026-01-05,context-management-2025-06-27";

    /// <summary>
    /// 构造 Anthropic 兼容协议供应商定义。
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器。</param>
    /// <param name="providerName">供应商标识（settings.yml vendor 键 / VendorKind 值）。</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名。</param>
    /// <param name="anthropicBeta">anthropic-beta 头值；缺省时 Anthropic 供应商回退默认特性串，其他供应商不发该头。</param>
    /// <param name="defaultEndpoint">内置预设端点（ADR 0197）— null 表示必须用户自行配置 endpoint。</param>
    public AnthropicCompatibleProviderDefinition(IModelConfigLoader modelConfigLoader, string providerName = VendorKindEnumConstants.Anthropic, string? apiKeyEnvVar = null, string? anthropicBeta = null, string? defaultEndpoint = null)
        : base(modelConfigLoader, providerName, apiKeyEnvVar, defaultEndpoint) {
        _apiKeyEnvVar = apiKeyEnvVar;
        _anthropicBeta = ResolveAnthropicBeta(anthropicBeta);
    }

    /// <inheritdoc />
    public override VendorKind Vendor => VendorKindExtensions.FromValue(ProviderName) ?? VendorKind.Anthropic;

    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Anthropic;

    /// <inheritdoc />
    public override string? ApiKeyEnvironmentVariable => _apiKeyEnvVar ?? ProviderEnvVar.AnthropicApiKey.ToValue();

    /// <summary>
    /// 获取基础 URL — 用户配置 endpoint > 内置预设端点 > Anthropic 官方兜底，其他供应商未配置时抛异常避免静默错发。
    /// </summary>
    public override string GetBaseUrl(ProviderConfig config) {
        var endpoint = !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint : DefaultEndpoint;
        if (!string.IsNullOrEmpty(endpoint))
            return endpoint.TrimEnd('/') + "/";
        if (string.Equals(ProviderName, VendorKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase))
            return JccEndpoints.AnthropicApiBase;
        throw new InvalidOperationException(
            $"供应商 '{ProviderName}' 使用 Anthropic 协议但未配置 endpoint。" +
            $"请在 settings.json 的 vendor.{ProviderName}.endpoint 配置 Anthropic 兼容端点" +
            $"(如 DeepSeek 为 https://api.deepseek.com/anthropic)。");
    }

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config) => "v1/messages";

    /// <summary>
    /// 配置 HttpClient — Anthropic 协议固有认证头（x-api-key + anthropic-version）。
    /// anthropic-beta 头按配置发送：用户配置 > Anthropic 供应商默认 > 其他供应商不发（避免 DeepSeek 等不支持的特性报错）。
    /// </summary>
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey)) {
            client.DefaultRequestHeaders.Add("x-api-key", config.ApiKey);
            client.DefaultRequestHeaders.Add("anthropic-version", "2024-10-22");
            if (_anthropicBeta is not null)
                client.DefaultRequestHeaders.Add("anthropic-beta", _anthropicBeta);
        }
    }

    /// <summary>
    /// 从环境变量解析 API Key — 显式指定 envVar 时不回退，未指定时回退到 ANTHROPIC_API_KEY（兼容 Anthropic 默认）。
    /// </summary>
    public override string? ResolveApiKeyFromEnv() {
        if (_apiKeyEnvVar is not null)
            return Environment.GetEnvironmentVariable(_apiKeyEnvVar);
        return Environment.GetEnvironmentVariable(ProviderEnvVar.AnthropicApiKey.ToValue());
    }

    /// <inheritdoc />
    public override bool IsValid(ProviderConfig config)
        => !string.IsNullOrWhiteSpace(config.ApiKey) || config.EnableOAuthTokenSupport;

    private string? ResolveAnthropicBeta(string? configured) {
        if (configured is not null) return configured;
        if (string.Equals(ProviderName, VendorKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase))
            return DefaultAnthropicBeta;
        return null;
    }
}