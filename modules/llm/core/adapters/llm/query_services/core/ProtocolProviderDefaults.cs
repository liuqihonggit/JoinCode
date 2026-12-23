namespace Api.LLM.QueryServices;

/// <summary>
/// 协议默认值抽象父类 — 当调用方未注入供应商定义时，为回退定义提供各协议的端点、认证与模型配置键差异。
/// </summary>
internal abstract class ProtocolProviderDefaultsBase {
    /// <summary>当前协议。</summary>
    public abstract ProtocolKind Protocol { get; }

    /// <summary>读取模型目录时使用的配置键。</summary>
    public abstract string ConfigKey { get; }

    /// <summary>计算基础 URL。</summary>
    /// <param name="config">供应商配置。</param>
    public abstract string GetBaseUrl(ProviderConfig config);

    /// <summary>计算聊天端点路径。</summary>
    /// <param name="config">供应商配置。</param>
    public abstract string GetChatEndpoint(ProviderConfig config);

    /// <summary>配置协议固有认证头。</summary>
    /// <param name="client">HTTP 客户端。</param>
    /// <param name="config">供应商配置。</param>
    public abstract void ConfigureHttpClient(HttpClient client, ProviderConfig config);

    /// <summary>按协议返回默认策略子类。</summary>
    /// <param name="protocol">协议枚举。</param>
    public static ProtocolProviderDefaultsBase For(ProtocolKind protocol) => protocol switch {
        ProtocolKind.Anthropic => new AnthropicProtocolDefaults(),
        ProtocolKind.Azure => new AzureProtocolDefaults(),
        ProtocolKind.OpenAiResponses => new OpenAiResponsesProtocolDefaults(),
        ProtocolKind.Agnes => new AgnesProtocolDefaults(),
        _ => new OpenAiCompatibleProtocolDefaults(),
    };
}

/// <summary>OpenAI 兼容协议默认策略。</summary>
internal class OpenAiCompatibleProtocolDefaults : ProtocolProviderDefaultsBase {
    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;

    /// <inheritdoc />
    public override string ConfigKey => VendorKindEnumConstants.OpenAi;

    /// <inheritdoc />
    public override string GetBaseUrl(ProviderConfig config)
        => !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint.TrimEnd('/') + "/" : JccEndpoints.OpenAiApiBase;

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config)
        => !string.IsNullOrEmpty(config.Endpoint) && config.Endpoint.TrimEnd('/').EndsWith("chat/completions", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : "chat/completions";

    /// <inheritdoc />
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (!string.IsNullOrEmpty(config.ApiKey))
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
    }
}

/// <summary>Anthropic 协议默认策略。</summary>
internal sealed class AnthropicProtocolDefaults : ProtocolProviderDefaultsBase {
    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Anthropic;

    /// <inheritdoc />
    public override string ConfigKey => VendorKindEnumConstants.Anthropic;

    /// <inheritdoc />
    public override string GetBaseUrl(ProviderConfig config)
        => !string.IsNullOrEmpty(config.Endpoint) ? config.Endpoint.TrimEnd('/') + "/" : JccEndpoints.AnthropicApiBase;

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config) => "v1/messages";

    /// <inheritdoc />
    public override void ConfigureHttpClient(HttpClient client, ProviderConfig config) {
        if (string.IsNullOrEmpty(config.ApiKey)) return;
        client.DefaultRequestHeaders.Add("x-api-key", config.ApiKey);
        client.DefaultRequestHeaders.Add("anthropic-version", "2024-10-22");
    }
}

/// <summary>Azure 协议默认策略。</summary>
internal sealed class AzureProtocolDefaults : ProtocolProviderDefaultsBase {
    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Azure;

    /// <inheritdoc />
    public override string ConfigKey => VendorKindEnumConstants.OpenAi;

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
}

/// <summary>OpenAI Responses 协议默认策略。</summary>
internal sealed class OpenAiResponsesProtocolDefaults : OpenAiCompatibleProtocolDefaults {
    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.OpenAiResponses;

    /// <inheritdoc />
    public override string GetChatEndpoint(ProviderConfig config) => "responses";
}

/// <summary>Agnes 协议默认策略 — 复用 OpenAI 兼容传输格式，模型配置键为 agnes。</summary>
internal sealed class AgnesProtocolDefaults : OpenAiCompatibleProtocolDefaults {
    /// <inheritdoc />
    public override ProtocolKind Protocol => ProtocolKind.Agnes;

    /// <inheritdoc />
    public override string ConfigKey => VendorKindEnumConstants.Agnes;
}