namespace Hub.Tests;

/// <summary>
/// Anthropic 上游转发端到端 — 真 HTTP：jcc 客户端说 OpenAI，Hub 翻成 /v1/messages 打到假上游，再把响应翻回 OpenAI。
/// <para>覆盖 wiring 契约：URL 拼接、x-api-key/anthropic-version 头、请求体翻译、非流式 JSON 与 SSE 两种响应形态。</para>
/// </summary>
[Collection("HubServer")]
public class AnthropicForwardingE2ETests : IAsyncDisposable {
    private const string ApiKeyEnvVarName = "JCC_TEST_ANTHROPIC_FORWARD_KEY";

    private readonly FakeAnthropicUpstream _upstream = new();
    private AgentHubServer? _server;
    private int _hubPort;
    private int _disposed;

    private async Task<AgentHubServer> StartHubAsync(string? managedHeadersHelper = null, bool anthropic = true) {
        Environment.SetEnvironmentVariable(ApiKeyEnvVarName, "test-key");
        _hubPort = HubTestPorts.GetHubPort();
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["anthropic-provider"] = new ProfileSettings {
                    Provider = "anthropic-provider",
                    Protocol = anthropic ? ProtocolKindEnumConstants.Anthropic : ProtocolKindEnumConstants.OpenAiCompatible,
                    Endpoint = _upstream.BaseUrl,
                    ApiKeyEnvVar = ApiKeyEnvVarName,
                    Model = "claude-x"
                }
            },
            Current = new CurrentSettings { Profile = "anthropic-provider" }
        };

        _server = new AgentHubServer(settings, ProviderDefinitionRegistry.CreateEmpty(), PortNumber.From(_hubPort),
            managedCustomHeadersHelper: managedHeadersHelper);
        _server.Start();
        var sw = new SpinWait();
        while (!_server.IsRunning) sw.SpinOnce();
        return _server;
    }

    [Fact]
    public async Task ChatCompletions_NonStream_TranslatesBothWays() {
        _upstream.ResponseBody = """
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-x",
             "content":[{"type":"text","text":"hi there"}],"stop_reason":"end_turn",
             "usage":{"input_tokens":3,"output_tokens":2}}
            """;
        await StartHubAsync();

        using var client = new HttpClient();
        using var response = await client.PostAsync(
            $"http://localhost:{_hubPort}/v1/chat/completions",
            new StringContent("""
                {"model":"claude-x","stream":false,"max_tokens":100,
                 "messages":[{"role":"system","content":"be nice"},{"role":"user","content":"hello"}]}
                """, Encoding.UTF8, "application/json"));

        response.IsSuccessStatusCode.Should().BeTrue();
        var content = await response.Content.ReadAsStringAsync();
        using var result = JsonDocument.Parse(content);
        result.RootElement.GetProperty("object").GetString().Should().Be("chat.completion");
        result.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString().Should().Be("hi there");
        result.RootElement.GetProperty("choices")[0].GetProperty("finish_reason").GetString().Should().Be("stop");
        result.RootElement.GetProperty("usage").GetProperty("prompt_tokens").GetInt32().Should().Be(3);

        var request = _upstream.Requests.Single();
        request.Path.Should().Be("/v1/messages");
        request.ApiKey.Should().Be("test-key");
        request.AnthropicVersion.Should().Be("2024-10-22");

        using var upstreamBody = JsonDocument.Parse(request.Body);
        upstreamBody.RootElement.GetProperty("system").GetString().Should().Be("be nice");
        upstreamBody.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(100);
        var upstreamMessages = upstreamBody.RootElement.GetProperty("messages");
        upstreamMessages.GetArrayLength().Should().Be(1);
        upstreamMessages[0].GetProperty("role").GetString().Should().Be("user");
        upstreamMessages[0].GetProperty("content")[0].GetProperty("text").GetString().Should().Be("hello");
    }

    [Fact]
    public async Task ChatCompletions_Stream_TranslatesAnthropicSseToOpenAiChunks() {
        _upstream.StreamBody = """
            event: message_start
            data: {"type":"message_start","message":{"id":"msg_2","model":"claude-x","usage":{"input_tokens":4,"output_tokens":1}}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hel"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"lo"}}

            event: content_block_stop
            data: {"type":"content_block_stop","index":0}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":2}}

            event: message_stop
            data: {"type":"message_stop"}

            """;
        await StartHubAsync();

        using var client = new HttpClient();
        using var response = await client.PostAsync(
            $"http://localhost:{_hubPort}/v1/chat/completions",
            new StringContent("""
                {"model":"claude-x","stream":true,
                 "messages":[{"role":"user","content":"hi"}]}
                """, Encoding.UTF8, "application/json"));

        response.IsSuccessStatusCode.Should().BeTrue();
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("chat.completion.chunk");
        content.Should().Contain("Hel");
        content.Should().Contain("finish_reason\":\"stop");
        content.Should().Contain("data: [DONE]");
        content.Should().NotContain("message_start");

        _upstream.Requests.Single().Path.Should().Be("/v1/messages");
    }

    [Fact]
    public async Task ChatCompletions_Anthropic_ManagedHeadersHelperInjectsUpstreamHeaders() {
        await StartHubAsync(managedHeadersHelper: """echo {"X-Acme":"acme","X-Region":"cn"}""");

        using var client = new HttpClient();
        using var response = await client.PostAsync(
            $"http://localhost:{_hubPort}/v1/chat/completions",
            new StringContent("""
                {"model":"claude-x","stream":false,
                 "messages":[{"role":"user","content":"hi"}]}
                """, Encoding.UTF8, "application/json"));

        response.IsSuccessStatusCode.Should().BeTrue();
        var request = _upstream.Requests.Single(r => r.Path == "/v1/messages");
        request.ManagedAcme.Should().Be("acme");
        request.ManagedRegion.Should().Be("cn");
        request.ApiKey.Should().Be("test-key", "托管头注入不能覆盖供应商鉴权头");
        request.Authorization.Should().BeNull();
    }

    [Fact]
    public async Task ChatCompletions_OpenAi_ManagedHeadersHelperInjectsUpstreamHeaders() {
        _upstream.OpenAiCompletionResponse = """{"id":"chatcmpl_1","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}""";
        await StartHubAsync(managedHeadersHelper: """echo {"X-Acme":"acme","X-Region":"cn"}""", anthropic: false);

        using var client = new HttpClient();
        using var response = await client.PostAsync(
            $"http://localhost:{_hubPort}/v1/chat/completions",
            new StringContent("""
                {"model":"claude-x","stream":false,
                 "messages":[{"role":"user","content":"hi"}]}
                """, Encoding.UTF8, "application/json"));

        response.IsSuccessStatusCode.Should().BeTrue();
        var request = _upstream.Requests.Single(r => r.Path == "/v1/chat/completions");
        request.ManagedAcme.Should().Be("acme");
        request.ManagedRegion.Should().Be("cn");
        request.Authorization.Should().Be("Bearer test-key", "托管头注入不能覆盖供应商鉴权头");
    }

    [Fact]
    public async Task Models_Anthropic_ManagedHeadersHelperInjectsUpstreamHeaders() {
        await StartHubAsync(managedHeadersHelper: """echo {"X-Acme":"acme","X-Region":"cn"}""");
        await WaitForModelRequestAsync();

        var request = _upstream.ModelRequests.Single(r => r.Path == "/v1/models");
        request.ManagedAcme.Should().Be("acme");
        request.ManagedRegion.Should().Be("cn");
        request.ApiKey.Should().Be("test-key", "托管头注入不能覆盖供应商鉴权头");
        request.AnthropicVersion.Should().Be("2024-10-22");
        request.Authorization.Should().BeNull();
    }

    [Fact]
    public async Task Models_OpenAi_ManagedHeadersHelperInjectsUpstreamHeaders() {
        await StartHubAsync(managedHeadersHelper: """echo {"X-Acme":"acme","X-Region":"cn"}""", anthropic: false);
        await WaitForModelRequestAsync();

        var request = _upstream.ModelRequests.Single(r => r.Path == "/models");
        request.ManagedAcme.Should().Be("acme");
        request.ManagedRegion.Should().Be("cn");
        request.Authorization.Should().Be("Bearer test-key", "托管头注入不能覆盖供应商鉴权头");
        request.ApiKey.Should().BeNull();
    }

    private async Task WaitForModelRequestAsync() {
        for (var i = 0; i < 500 && _upstream.ModelRequests.IsEmpty; i++) {
            await Task.Delay(20);
        }
    }

    private static int GetFreePort() {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Environment.SetEnvironmentVariable(ApiKeyEnvVarName, null);
        if (_server is not null) {
            await _server.StopAsync();
            await _server.DisposeAsync();
            _server = null;
        }
        await _upstream.DisposeAsync();
    }

    /// <summary>假 Anthropic 上游 — /v1/messages 返回预置 JSON/SSE，其余路径（模型列表探测）返回空列表。</summary>
    private sealed class FakeAnthropicUpstream : IAsyncDisposable {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private int _disposed;

        public int Port { get; }
        public string BaseUrl => $"http://localhost:{Port}";
        public ConcurrentQueue<CapturedRequest> Requests { get; } = new();
        /// <summary>启动/热重载时模型列表拉取请求（与聊天请求分开，避免既有 Single() 断言受异步拉取影响）。</summary>
        public ConcurrentQueue<CapturedRequest> ModelRequests { get; } = new();
        public string ResponseBody { get; set; } = "{}";
        public string? StreamBody { get; set; }
        public string OpenAiCompletionResponse { get; set; } = """{"id":"chatcmpl_1","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}""";

        public FakeAnthropicUpstream() {
            Port = GetFreePort();
            _listener.Prefixes.Add($"{BaseUrl}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        private async Task LoopAsync() {
            while (!_cts.IsCancellationRequested) {
                HttpListenerContext context;
                try {
                    context = await _listener.GetContextAsync();
                } catch (HttpListenerException) {
                    break;
                } catch (ObjectDisposedException) {
                    break;
                }
                // 顺序处理：假上游响应都是内存写，无长连接
                await HandleAsync(context);
            }
        }

        private async Task HandleAsync(HttpListenerContext context) {
            try {
                using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding);
                var body = await reader.ReadToEndAsync();
                var path = context.Request.Url?.AbsolutePath ?? string.Empty;

                if (context.Request.HttpMethod == "POST" &&
                    string.Equals(path, "/v1/messages", StringComparison.Ordinal)) {
                    Requests.Enqueue(new CapturedRequest(
                        path,
                        context.Request.Headers["x-api-key"],
                        context.Request.Headers["anthropic-version"],
                        body,
                        context.Request.Headers["X-Acme"],
                        context.Request.Headers["X-Region"],
                        context.Request.Headers["Authorization"]));
                    context.Response.ContentType = StreamBody is not null ? "text/event-stream" : "application/json";
                    var payload = Encoding.UTF8.GetBytes(StreamBody ?? ResponseBody);
                    await context.Response.OutputStream.WriteAsync(payload);
                } else if (context.Request.HttpMethod == "POST" &&
                           string.Equals(path, "/v1/chat/completions", StringComparison.Ordinal)) {
                    Requests.Enqueue(new CapturedRequest(
                        path,
                        context.Request.Headers["x-api-key"],
                        context.Request.Headers["anthropic-version"],
                        body,
                        context.Request.Headers["X-Acme"],
                        context.Request.Headers["X-Region"],
                        context.Request.Headers["Authorization"]));
                    context.Response.ContentType = "application/json";
                    var payload = Encoding.UTF8.GetBytes(OpenAiCompletionResponse);
                    await context.Response.OutputStream.WriteAsync(payload);
                } else {
                    if (context.Request.HttpMethod == "GET" &&
                        (string.Equals(path, "/v1/models", StringComparison.Ordinal) || string.Equals(path, "/models", StringComparison.Ordinal))) {
                        ModelRequests.Enqueue(new CapturedRequest(
                            path,
                            context.Request.Headers["x-api-key"],
                            context.Request.Headers["anthropic-version"],
                            string.Empty,
                            context.Request.Headers["X-Acme"],
                            context.Request.Headers["X-Region"],
                            context.Request.Headers["Authorization"]));
                    }
                    context.Response.ContentType = "application/json";
                    var payload = Encoding.UTF8.GetBytes("""{"data":[]}""");
                    await context.Response.OutputStream.WriteAsync(payload);
                }
            } finally {
                context.Response.Close();
            }
        }

        public async ValueTask DisposeAsync() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _cts.Cancel();
            _listener.Stop();
            try { await _loop; } catch (OperationCanceledException) { }
            _cts.Dispose();
        }
    }

    private sealed record CapturedRequest(
        string Path,
        string? ApiKey,
        string? AnthropicVersion,
        string Body,
        string? ManagedAcme,
        string? ManagedRegion,
        string? Authorization);
}
