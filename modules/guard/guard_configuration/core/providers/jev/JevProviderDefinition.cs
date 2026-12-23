namespace Core.Configuration.Providers;

/// <summary>
/// Jev (TypeSafe AI) 供应商定义 — System One Model，返回类型化概率决策而非文本。
/// 公共模型目录/能力查询由 <see cref="ProviderDefinitionBase"/> 提供，本类只声明 Jev 协议差异：
/// Bearer Token 认证 + systemone 端点 + state/questions 请求体。
/// 配置大于代码：endpoint 从 settings.json 读取，未配置时回退官方 https://api.typesafe.ai/v1/。
/// </summary>
public sealed class JevProviderDefinition : ProviderDefinitionBase {
    /// <summary>
    /// 构造 Jev 供应商定义。
    /// </summary>
    /// <param name="modelConfigLoader">模型配置加载器，从 models.json 读取模型列表/别名/能力。</param>
    /// <param name="providerName">供应商标识（默认 "jev"）。</param>
    /// <param name="apiKeyEnvVar">API Key 环境变量名（默认 JEV_API_KEY）。</param>
    public JevProviderDefinition(IModelConfigLoader modelConfigLoader, string providerName = VendorKindEnumConstants.Jev, string? apiKeyEnvVar = null)
        : base(modelConfigLoader, providerName, apiKeyEnvVar, "https://api.typesafe.ai/v1/systemone") { }

    /// <inheritdoc />
    public override VendorKind Vendor => VendorKind.Jev;

    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Jev;

    /// <inheritdoc />
    public override string DisplayName => "Jev (TypeSafe AI)";

    /// <inheritdoc />
    public override string? ApiKeyEnvironmentVariable => ApiKeyEnvVarOverride ?? ProviderEnvVar.JevApiKey.ToValue();

    /// <summary>
    /// 获取基础 URL — 优先从配置读取，未配置时回退官方 https://api.typesafe.ai/v1/。
    /// </summary>
    public override string GetBaseUrl(ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.Endpoint)) {
            var endpoint = config.Endpoint.TrimEnd('/');
            return endpoint + "/";
        }
        return "https://api.typesafe.ai/v1/";
    }

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config) => "systemone";

    /// <summary>
    /// 配置 HttpClient — Jev 协议固有认证头（Authorization: Bearer）。
    /// </summary>
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey))
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
    }

    /// <summary>
    /// 从环境变量解析 API Key — 显式指定 envVar 时不回退，未指定时回退到 JEV_API_KEY。
    /// </summary>
    public override string? ResolveApiKeyFromEnv() {
        if (ApiKeyEnvVarOverride is not null)
            return Environment.GetEnvironmentVariable(ApiKeyEnvVarOverride);
        return Environment.GetEnvironmentVariable(ProviderEnvVar.JevApiKey.ToValue());
    }

    /// <inheritdoc />
    public override bool IsValid(ProviderConfig config) => !string.IsNullOrWhiteSpace(config.ApiKey);
}