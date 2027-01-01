namespace Hub.Tests;

/// <summary>
/// 上游非鉴权类失败（550 网关重置 / 空响应体）的错误转发：Hub 必须把供应商名、状态码、原因短语与下一步
/// 包进错误体，而不是裸状态码 + 空体；401 在连续两次请求后仍要保留上游原句，不能因会话内状态丢失详情。
/// </summary>
[Collection("HubServer")]
public class HubUpstreamFailureTests : IAsyncDisposable {
    private AgentHubServer? _server;
    private readonly PortNumber _port = PortNumber.From(HubTestPorts.GetHubPort());
    private int _disposed;

    private async Task<AgentHubServer> StartAsync(SettingsJson settings) {
        _server = new AgentHubServer(settings, ProviderDefinitionRegistry.CreateEmpty(), _port);
        _server.Start();
        var sw = new SpinWait();
        while (!_server.IsRunning) sw.SpinOnce();
        return _server;
    }

    [Fact]
    public async Task ChatCompletions_Upstream550EmptyBody_WrapsProviderStatusReasonAndNextStep() {
        const string keyEnvName = "JCC_TEST_FAILURE_KEY";
        Environment.SetEnvironmentVariable(keyEnvName, "key-rejected-or-reset");
        try {
            await using var upstream = new FakeStatusUpstream(_port, ModelsCatalog("model-b"), (HttpStatusCode)550, "Response Reset by EdgeOne", "");
            await StartAsync(new SettingsJson {
                Vendor = new Dictionary<string, ProfileSettings> {
                    ["provider-b"] = new ProfileSettings {
                        Provider = "provider-b",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = upstream.BaseUrl.ToString(),
                        ApiKeyEnvVar = keyEnvName,
                        Model = "model-b",
                        Models = [new ModelItemConfig { Id = "model-b" }]
                    }
                },
                Current = new CurrentSettings { Profile = "provider-b" }
            });

            using var client = new HttpClient();
            using var response = await client.PostAsync(
                $"http://localhost:{_port.Value}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));

            response.StatusCode.Should().Be((HttpStatusCode)550, "上游状态码必须原样透传，语义不能被改成别的");
            var error = await ReadErrorAsync(response);
            error.Should().Contain("provider-b", "错误要点明是哪个供应商被上游重置");
            error.Should().Contain("HTTP 550", "状态码要随错误体一起给到客户端");
            error.Should().Contain("Response Reset by EdgeOne", "上游原因短语不能在转发时丢掉");
            error.Should().Contain("网络", "空体时下一步要指向网络/服务状态排查");
            error.Should().Contain("/model", "要给出可执行的换供应商出路");
        } finally {
            Environment.SetEnvironmentVariable(keyEnvName, null);
        }
    }

    [Fact]
    public async Task ChatCompletions_401SecondRequest_StillCarriesProviderAndUpstreamMessage() {
        const string keyEnvName = "JCC_TEST_FAILURE_KEY";
        Environment.SetEnvironmentVariable(keyEnvName, "sk-rejected-for-test");
        const string rejectedBody = """{"error":{"message":"Authentication Fails, Your api key: ****test is invalid","type":"authentication_error"}}""";
        try {
            await using var upstream = new FakeStatusUpstream(_port, ModelsCatalog("model-b"), HttpStatusCode.Unauthorized, "Unauthorized", rejectedBody);
            await StartAsync(new SettingsJson {
                Vendor = new Dictionary<string, ProfileSettings> {
                    ["provider-b"] = new ProfileSettings {
                        Provider = "provider-b",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = upstream.BaseUrl.ToString(),
                        ApiKeyEnvVar = keyEnvName,
                        Model = "model-b",
                        Models = [new ModelItemConfig { Id = "model-b" }]
                    }
                },
                Current = new CurrentSettings { Profile = "provider-b" }
            });

            using var client = new HttpClient();
            using var first = await client.PostAsync(
                $"http://localhost:{_port.Value}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));
            var firstError = await ReadErrorAsync(first);

            using var second = await client.PostAsync(
                $"http://localhost:{_port.Value}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));
            var secondError = await ReadErrorAsync(second);

            firstError.Should().Contain("Authentication Fails");
            secondError.Should().Contain("provider-b", "第二次请求不能丢失供应商名");
            secondError.Should().Contain("被上游拒绝", "第二次请求要区分「没配置」与「被拒」");
            secondError.Should().Contain("Authentication Fails", "第二次请求要保留上游原句");
        } finally {
            Environment.SetEnvironmentVariable(keyEnvName, null);
        }
    }

    private static string ModelsCatalog(string id) =>
        """{"data":[{"id":"MODEL_ID","object":"model"}]}""".Replace("MODEL_ID", id, StringComparison.Ordinal);

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response) {
        var body = await response.Content.ReadAsStringAsync();
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error)) {
                return error.GetString() ?? body;
            }
        } catch (JsonException) {
            return body;
        }

        return body;
    }

    /// <summary>按固定状态码/原因短语/错误体应答的假上游 — 模型探测只报自己的一个模型。
    /// 裸 TcpListener，避免同进程 HttpListener 前缀注册互相干扰（同 FakeRejectingUpstream 思路）。</summary>
    private sealed class FakeStatusUpstream : IAsyncDisposable {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly string _catalogText;
        private readonly ConcurrentBag<Task> _responders = [];
        private readonly HttpStatusCode _status;
        private readonly string _reason;
        private readonly string _failureText;
        private int _disposed;

        public HttpUrl BaseUrl { get; }

        public FakeStatusUpstream(PortNumber excludedPort, string catalogText, HttpStatusCode status, string reason, string failureText) {
            _status = status;
            _reason = reason;
            _failureText = failureText;
            _catalogText = catalogText;

            TcpListener? listener = null;
            HttpUrl? baseUrl = null;
            for (var attempt = 0; attempt < 50; attempt++) {
                var candidateListener = new TcpListener(IPAddress.Loopback, 0);
                candidateListener.Start();
                var candidate = ((IPEndPoint)candidateListener.LocalEndpoint).Port;
                if (candidate != excludedPort.Value && candidate != excludedPort.Value + 1 && candidate + 1 != excludedPort.Value) {
                    listener = candidateListener;
                    baseUrl = HttpUrl.Parse($"http://localhost:{candidate}/v1");
                    break;
                }

                candidateListener.Stop();
            }

            _listener = listener ?? throw new InvalidOperationException("无法分配假上游端口（连续 50 次撞被测 Hub 端口）");
            BaseUrl = baseUrl ?? throw new InvalidOperationException("假上游地址未初始化");
            _loop = Task.Run(AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync() {
            while (!_cts.IsCancellationRequested) {
                TcpClient client;
                try {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                } catch (OperationCanceledException) {
                    break;
                } catch (ObjectDisposedException) {
                    break;
                } catch (SocketException) {
                    break;
                }

                _responders.Add(Task.Run(() => RespondAsync(client)));
            }
        }

        private async Task RespondAsync(TcpClient client) {
            using (client) {
                try {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    var isPost = false;
                    while (await reader.ReadLineAsync() is { } line) {
                        if (line.Length == 0) break;
                        if (line.StartsWith("POST ", StringComparison.Ordinal)) isPost = true;
                    }

                    var body = isPost ? _failureText : _catalogText;
                    var status = isPost ? $"{(int)_status} {_reason}" : "200 OK";
                    var payload = Encoding.UTF8.GetBytes(body);
                    var header = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header);
                    await stream.WriteAsync(payload);
                    await stream.FlushAsync();
                } catch (IOException ex) {
                    _ = ex;
                } catch (SocketException ex) {
                    _ = ex;
                }
            }
        }

        public async ValueTask DisposeAsync() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            await _cts.CancelAsync();
            _listener.Stop();
            try { await _loop; } catch (OperationCanceledException) { }
            try { await Task.WhenAll(_responders); } catch (OperationCanceledException) { }
            _cts.Dispose();
        }
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_server is not null) {
            await _server.StopAsync();
            await _server.DisposeAsync();
            _server = null;
        }
    }
}
