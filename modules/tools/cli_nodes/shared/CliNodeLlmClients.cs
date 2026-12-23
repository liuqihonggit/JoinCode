// 二级模型调用供应商适配 — 通用父类承载 HTTP/错误处理，协议子类只负责各自请求与响应格式。
// 不支持当前协议的供应商不会在工具目录里消失：运行期抛出可读错误，由调用方原样反馈给 LLM。
namespace JoinCode.CliNode.Llm;

internal abstract class CliNodeLlmClientBase {
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    protected CliNodeLlmConfig Config { get; }

    protected CliNodeLlmClientBase(CliNodeLlmConfig config) => Config = config;

    public async Task<string> AskAsync(string? system, string userText, string? base64Image, string? mime, TimeSpan timeout, CancellationToken ct) {
        using var request = BuildRequest(system, userText, base64Image, mime);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        HttpResponseMessage response;
        try {
            response = await Http.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            throw new ArgumentException($"LLM 请求超时（{timeout.TotalMilliseconds:0} ms）");
        }
        using (response) {
            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new ArgumentException($"LLM API 错误: HTTP {(int)response.StatusCode} {ExtractError(body)}");
            return ParseResponse(body);
        }
    }

    protected abstract HttpRequestMessage BuildRequest(string? system, string userText, string? base64Image, string? mime);

    protected abstract string ParseResponse(string body);

    protected static StringContent JsonContent(string json) => new(json, Encoding.UTF8, "application/json");

    protected static string ExtractError(string body) {
        if (string.IsNullOrWhiteSpace(body)) return "空响应";
        try {
            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error)) {
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                    return message.GetString() ?? Truncate(body);
                if (error.ValueKind == JsonValueKind.String)
                    return error.GetString() ?? Truncate(body);
            }
        } catch (JsonException) {
        }
        return Truncate(body);
    }

    protected static string Truncate(string body) => body.Length <= 300 ? body : body[..300];
}

internal sealed class OpenAiCompatibleLlmClient : CliNodeLlmClientBase {
    public OpenAiCompatibleLlmClient(CliNodeLlmConfig config) : base(config) { }

    protected override HttpRequestMessage BuildRequest(string? system, string userText, string? base64Image, string? mime) {
        var messages = new List<OpenAiChatMessage>();
        if (!string.IsNullOrWhiteSpace(system))
            messages.Add(new OpenAiChatMessage { Role = "system", Content = system });
        object content = base64Image is null
            ? userText
            : new object[] {
                new OpenAiContentPart { Type = "text", Text = userText },
                new OpenAiContentPart {
                    Type = "image_url",
                    ImageUrl = new OpenAiImageUrl { Url = $"data:{mime ?? "image/png"};base64,{base64Image}" },
                },
            };
        messages.Add(new OpenAiChatMessage { Role = "user", Content = content });

        var payload = new OpenAiChatRequest { Model = Config.Model, Messages = messages };
        var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(Config.Endpoint));
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Config.ApiKey);
        request.Content = JsonContent(JsonSerializer.Serialize(payload, CliNodeLlmJsonContext.Default.OpenAiChatRequest));
        return request;
    }

    protected override string ParseResponse(string body) {
        OpenAiChatResponse? parsed;
        try {
            parsed = JsonSerializer.Deserialize(body, CliNodeLlmJsonContext.Default.OpenAiChatResponse);
        } catch (JsonException) {
            throw new ArgumentException($"LLM 返回非 JSON: {Truncate(body)}");
        }
        if (parsed?.Error?.Message is { Length: > 0 } error)
            throw new ArgumentException($"LLM API 错误: {error}");
        var text = parsed?.Choices?.FirstOrDefault()?.Message?.Content;
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("LLM 返回空响应");
        return text;
    }

    private static string BuildEndpoint(string endpoint)
        => endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? endpoint
            : endpoint + "/chat/completions";
}

internal sealed class AnthropicLlmClient : CliNodeLlmClientBase {
    private const string AnthropicVersion = "2023-06-01";

    public AnthropicLlmClient(CliNodeLlmConfig config) : base(config) { }

    protected override HttpRequestMessage BuildRequest(string? system, string userText, string? base64Image, string? mime) {
        object content = base64Image is null
            ? userText
            : new List<AnthropicContentBlock> {
                new() { Type = "text", Text = userText },
                new() {
                    Type = "image",
                    Source = new AnthropicImageSource {
                        Type = "base64",
                        MediaType = mime ?? "image/png",
                        Data = base64Image,
                    },
                },
            };
        var payload = new AnthropicRequest {
            Model = Config.Model,
            System = string.IsNullOrWhiteSpace(system) ? null : system,
            Messages = [new AnthropicMessage { Role = "user", Content = content }],
        };
        var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(Config.Endpoint));
        request.Headers.TryAddWithoutValidation("x-api-key", Config.ApiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
        request.Content = JsonContent(JsonSerializer.Serialize(payload, CliNodeLlmJsonContext.Default.AnthropicRequest));
        return request;
    }

    protected override string ParseResponse(string body) {
        AnthropicResponse? parsed;
        try {
            parsed = JsonSerializer.Deserialize(body, CliNodeLlmJsonContext.Default.AnthropicResponse);
        } catch (JsonException) {
            throw new ArgumentException($"LLM 返回非 JSON: {Truncate(body)}");
        }
        if (parsed?.Error?.Message is { Length: > 0 } error)
            throw new ArgumentException($"LLM API 错误: {error}");
        var text = parsed?.Content is null
            ? ""
            : string.Concat(parsed.Content
                .Where(block => block.Type == "text" && !string.IsNullOrEmpty(block.Text))
                .Select(block => block.Text));
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("LLM 返回空响应");
        return text;
    }

    private static string BuildEndpoint(string endpoint) {
        if (endpoint.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)) return endpoint;
        return endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? endpoint + "/messages"
            : endpoint + "/v1/messages";
    }
}

internal sealed class UnsupportedProtocolLlmClient : CliNodeLlmClientBase {
    public UnsupportedProtocolLlmClient(CliNodeLlmConfig config) : base(config) { }

    protected override HttpRequestMessage BuildRequest(string? system, string userText, string? base64Image, string? mime)
        => throw new ArgumentException(
            $"当前 LLM 协议 '{Config.Protocol}'（供应商 '{Config.Provider}'）不支持二级模型调用；支持协议: {CliNodeLlmProtocols.OpenAiCompatible} / {CliNodeLlmProtocols.Anthropic}。");

    protected override string ParseResponse(string body) => throw new InvalidOperationException();
}

internal static class CliNodeLlm {
    public static CliNodeLlmConfig ResolveConfig() => CliNodeLlmConfigResolver.Resolve();

    public static Task<string> AskAsync(string userPrompt, CancellationToken ct)
        => SendAsync(userPrompt, system: null, base64Image: null, mime: null, ct);

    public static Task<string> AskTextAsync(string system, string user, CancellationToken ct)
        => SendAsync(user, system, base64Image: null, mime: null, ct);

    public static Task<string> AskVisionAsync(string system, string userText, string base64Image, string mime, CancellationToken ct)
        => SendAsync(userText, system, base64Image, mime, ct);

    private static Task<string> SendAsync(string userPrompt, string? system, string? base64Image, string? mime, CancellationToken ct) {
        var config = CliNodeLlmConfigResolver.Resolve();
        var client = CreateClient(config);
        var timeout = FeatureFlagCatalog.GetTimeSpan("CliNodeLlm.HttpTimeoutMs");
        return client.AskAsync(system, userPrompt, base64Image, mime, timeout, ct);
    }

    private static CliNodeLlmClientBase CreateClient(CliNodeLlmConfig config)
        => config.Protocol switch {
            CliNodeLlmProtocols.Anthropic => new AnthropicLlmClient(config),
            CliNodeLlmProtocols.OpenAiCompatible => new OpenAiCompatibleLlmClient(config),
            _ => new UnsupportedProtocolLlmClient(config),
        };
}