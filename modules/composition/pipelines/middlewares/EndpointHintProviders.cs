namespace JoinCode.Pipelines.Middlewares;

/// <summary>
/// 端点提示抽象父类 — 根据异常消息识别供应商端点并返回可读标签，子类只声明各自的匹配规则与标签。
/// </summary>
internal abstract class EndpointHintProviderBase {
    /// <summary>匹配成功时展示的端点标签。</summary>
    public abstract string Hint { get; }

    /// <summary>判断异常消息是否属于当前端点。</summary>
    /// <param name="message">异常消息文本。</param>
    public abstract bool Matches(string message);
}

/// <summary>本地服务端点提示。</summary>
internal sealed class LocalEndpointHintProvider : EndpointHintProviderBase {
    /// <inheritdoc />
    public override string Hint => "本地服务";

    /// <inheritdoc />
    public override bool Matches(string message)
        => message.Contains("localhost", StringComparison.OrdinalIgnoreCase)
        || message.Contains("127.0.0.1", StringComparison.Ordinal);
}

/// <summary>OpenAI 端点提示。</summary>
internal sealed class OpenAiEndpointHintProvider : EndpointHintProviderBase {
    /// <inheritdoc />
    public override string Hint => "OpenAI";

    /// <inheritdoc />
    public override bool Matches(string message)
        => message.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Anthropic 端点提示。</summary>
internal sealed class AnthropicEndpointHintProvider : EndpointHintProviderBase {
    /// <inheritdoc />
    public override string Hint => "Anthropic";

    /// <inheritdoc />
    public override bool Matches(string message)
        => message.Contains("api.anthropic.com", StringComparison.OrdinalIgnoreCase);
}

/// <summary>端点提示解析器 — 按注册顺序匹配供应商子类，未命中返回通用标签。</summary>
internal static class EndpointHintResolver {
    private static readonly EndpointHintProviderBase[] Providers = [
        new LocalEndpointHintProvider(),
        new OpenAiEndpointHintProvider(),
        new AnthropicEndpointHintProvider(),
    ];

    /// <summary>解析异常对应的端点标签。</summary>
    /// <param name="ex">待分类的异常。</param>
    public static string Resolve(Exception ex) {
        var message = ex.Message;
        foreach (var provider in Providers) {
            if (provider.Matches(message)) {
                return provider.Hint;
            }
        }
        return "API 服务";
    }
}