namespace Core.Configuration.Providers;

/// <summary>
/// OpenAI 兼容协议供应商 — 通用实现，所有配置从 ProfileSettings 读取。
/// 公共模型目录/能力查询由 <see cref="ProviderDefinitionBase"/> 提供，本类只声明 OpenAI 兼容协议差异。
/// </summary>
public sealed class OpenAiCompatibleProviderDefinition : ProviderDefinitionBase {
    /// <summary>
    /// 构造 OpenAI 兼容供应商定义。
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器。</param>
    /// <param name="providerName">供应商标识（settings.yml vendor 键 / VendorKind 值）。</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名。</param>
    /// <param name="defaultEndpoint">内置预设端点（ADR 0197）— null 表示必须用户自行配置 endpoint。</param>
    public OpenAiCompatibleProviderDefinition(IModelConfigLoader modelConfigLoader, string providerName, string? apiKeyEnvVar = null, string? defaultEndpoint = null)
        : base(modelConfigLoader, providerName, apiKeyEnvVar, defaultEndpoint) { }

    /// <inheritdoc />
    public override VendorKind Vendor => VendorKindExtensions.FromValue(ProviderName) ?? VendorKind.OpenAi;

    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;

    /// <inheritdoc />
    public override string? ApiKeyEnvironmentVariable => ApiKeyEnvVarOverride ?? ProviderEnvVar.OpenAiApiKey.ToValue();

    /// <inheritdoc />
    public override string GetBaseUrl(ProviderConfig config) {
        // 用户显式 endpoint > 内置预设端点（ADR 0197）> OpenAI 官方端点（仅无预设供应商的最后兜底）
        var endpoint = !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint : DefaultEndpoint;
        return !string.IsNullOrEmpty(endpoint) ? endpoint.TrimEnd('/') + "/" : JccEndpoints.OpenAiApiBase;
    }

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config) {
        if (config.ProtocolKind == ProtocolKind.OpenAiResponses)
            return "responses";
        if (!string.IsNullOrEmpty(config.Endpoint) && config.Endpoint.TrimEnd('/').EndsWith("chat/completions", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return "chat/completions";
    }

    /// <inheritdoc />
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey))
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
    }

    /// <inheritdoc />
    /// <remarks>
    /// 显式声明了 envVar 就只认它（与 Anthropic 兼容定义同一口径）：DEEPSEEK_API_KEY 缺失时
    /// 回退 OPENAI_API_KEY 会把用户没给该供应商的密钥静默发到它的端点，401 也指错供应商。
    /// 仅当定义没声明 envVar（自定义 OpenAI 兼容端点）时才回退 OPENAI_API_KEY。
    /// </remarks>
    public override string? ResolveApiKeyFromEnv() {
        var explicitVar = ApiKeyEnvVarOverride;
        if (explicitVar is not null)
            return Environment.GetEnvironmentVariable(explicitVar);
        return Environment.GetEnvironmentVariable(ProviderEnvVar.OpenAiApiKey.ToValue());
    }

    /// <inheritdoc />
    public override bool IsValid(ProviderConfig config)
        => !string.IsNullOrWhiteSpace(config.ApiKey) || config.EnableOAuthTokenSupport;
}