namespace Hub.Tests;

/// <summary>
/// /v1/chat/completions 400 引导文案 — 全新安装必须先 /login，配了凭据但没选模型才指向 /model。
/// 两条路径都是用户第一次上手时会看到的唯一路标，文案错了就是死胡同（TASK187）。
/// </summary>
[Collection("HubServer")]
public class HubErrorGuidanceTests : IAsyncDisposable {
    private const string KeyAEnvName = "JCC_TEST_GUIDANCE_KEY_A";
    private const string KeyBEnvName = "JCC_TEST_GUIDANCE_KEY_B";

    private AgentHubServer? _server;
    private readonly int _port = HubTestPorts.GetHubPort();
    private int _disposed;

    private async Task<AgentHubServer> StartHubAsync(SettingsJson settings, IProviderDefinitionRegistry registry) {
        _server = new AgentHubServer(settings, registry, PortNumber.From(_port));
        _server.Start();
        var sw = new SpinWait();
        while (!_server.IsRunning) sw.SpinOnce();
        return _server;
    }

    [Fact]
    public async Task ChatCompletions_NoCredentialsAnywhere_GuidancePointsToLogin() {
        // 用显式未设置的 envVar 供应商（不用内置预设）：预设会读开发机真实环境变量与 ~/.jcc/auth.yml，
        // 断言会随个人配置漂移（CI 干净机器必红）。
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        Environment.SetEnvironmentVariable(KeyBEnvName, null);
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["provider-a"] = new ProfileSettings {
                    Provider = "provider-a",
                    Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                    Endpoint = "http://localhost:9998/v1",
                    ApiKeyEnvVar = KeyAEnvName,
                    Model = "model-a"
                },
                ["provider-b"] = new ProfileSettings {
                    Provider = "provider-b",
                    Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                    Endpoint = "http://localhost:9997/v1",
                    ApiKeyEnvVar = KeyBEnvName,
                    Model = "model-b"
                }
            },
            Current = new CurrentSettings { Profile = "provider-a" }
        };
        await StartHubAsync(settings, ProviderDefinitionRegistry.CreateEmpty());

        using var client = new HttpClient();
        using var response = await client.PostAsync(
            $"http://localhost:{_port}/v1/chat/completions",
            new StringContent("""
                {"model":"whatever","messages":[{"role":"user","content":"hi"}]}
                """, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("/login", "一个凭据都没有时 /model 是死胡同，正确下一步是 /login");
        content.Should().NotContain("/model");
    }

    [Fact]
    public async Task ChatCompletions_KeyConfiguredButUnknownModel_GuidancePointsToModel() {
        Environment.SetEnvironmentVariable(KeyAEnvName, "key-a");
        Environment.SetEnvironmentVariable(KeyBEnvName, "key-b");
        try {
            var settings = new SettingsJson {
                Vendor = new Dictionary<string, ProfileSettings> {
                    ["provider-a"] = new ProfileSettings {
                        Provider = "provider-a",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = "http://localhost:9998/v1",
                        ApiKeyEnvVar = KeyAEnvName,
                        Model = "model-a",
                        Models = [new ModelItemConfig { Id = "model-a" }]
                    },
                    ["provider-b"] = new ProfileSettings {
                        Provider = "provider-b",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = "http://localhost:9997/v1",
                        ApiKeyEnvVar = KeyBEnvName,
                        Model = "model-b",
                        Models = [new ModelItemConfig { Id = "model-b" }]
                    }
                },
                Current = new CurrentSettings { Profile = "provider-a" }
            };
            await StartHubAsync(settings, ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            using var response = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""
                    {"model":"unknown-model","messages":[{"role":"user","content":"hi"}]}
                    """, Encoding.UTF8, "application/json"));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var content = await response.Content.ReadAsStringAsync();
            content.Should().Contain("/model", "凭据已配置、只是模型对不上时，指回 /login 会误导");
        } finally {
            Environment.SetEnvironmentVariable(KeyAEnvName, null);
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    [Fact]
    public async Task ChatCompletions_KeyConfiguredButNoModelsFetched_GuidancePointsToNetworkOrLogin() {
        Environment.SetEnvironmentVariable(KeyAEnvName, "key-a");
        Environment.SetEnvironmentVariable(KeyBEnvName, "key-b");
        try {
            // 两个供应商都配了凭据但都没拉到模型 —— 单供应商会被兜底路由走网络请求，到不了 400 引导分支
            var settings = new SettingsJson {
                Vendor = new Dictionary<string, ProfileSettings> {
                    ["provider-a"] = new ProfileSettings {
                        Provider = "provider-a",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = "http://localhost:9998/v1",
                        ApiKeyEnvVar = KeyAEnvName
                    },
                    ["provider-b"] = new ProfileSettings {
                        Provider = "provider-b",
                        Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                        Endpoint = "http://localhost:9997/v1",
                        ApiKeyEnvVar = KeyBEnvName
                    }
                },
                Current = new CurrentSettings { Profile = "provider-a" }
            };
            await StartHubAsync(settings, ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            using var response = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""
                    {"model":"","messages":[{"role":"user","content":"hi"}]}
                    """, Encoding.UTF8, "application/json"));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var content = await response.Content.ReadAsStringAsync();
            var error = ReadError(content);
            error.Should().Contain("拉到任何模型", "有凭据但目录为空时 /model 没有内容可选，指引要指向网络/重新登录");
            error.Should().NotContain("请求未指定模型");
        } finally {
            Environment.SetEnvironmentVariable(KeyAEnvName, null);
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    /// <summary>响应体是 \uXXXX 转义的 JSON — 断言中文必须解码后比较。</summary>
    private static string ReadError(string json) {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("error").GetString() ?? string.Empty;
    }

    /// <summary>TASK188 — /config/default 必须下发登录态：Hub 模式下客户端本地 ApiKey 恒为空，这是 TUI 登录门唯一判据。</summary>
    [Fact]
    public async Task ConfigDefault_ReportsLoggedInFromCredentials() {
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["provider-a"] = new ProfileSettings {
                    Provider = "provider-a",
                    Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                    Endpoint = "http://localhost:9998/v1",
                    ApiKeyEnvVar = KeyAEnvName,
                }
            },
            Current = new CurrentSettings { Profile = "provider-a" }
        };
        await StartHubAsync(settings, ProviderDefinitionRegistry.CreateEmpty());
        using var client = new HttpClient();

        var withoutKey = await client.GetStringAsync($"http://localhost:{_port}/config/default");
        withoutKey.Should().Contain("\"loggedIn\":false");

        Environment.SetEnvironmentVariable(KeyAEnvName, "key-a");
        try {
            var withKey = await client.GetStringAsync($"http://localhost:{_port}/config/default");
            withKey.Should().Contain("\"loggedIn\":true");
        } finally {
            Environment.SetEnvironmentVariable(KeyAEnvName, null);
        }
    }


    /// <summary>上游 401 = 这把 Key 被拒绝：错误里必须有供应商名与下一步，而不是供应商原文裸奔。</summary>
    [Fact]
    public async Task ChatCompletions_UpstreamRejectsKey_WrapsWithProviderAndNextStep() {
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        Environment.SetEnvironmentVariable(KeyBEnvName, "sk-rejected-for-test");
        try {
            await using var upstreamB = new FakeRejectingUpstream(_port, "model-b");
            await StartHubAsync(
                BuildSettings(("http://localhost:9997/v1", "model-a"), (upstreamB.BaseUrl, "model-b")),
                ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            using var response = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            var error = await ReadErrorAsync(response);
            error.Should().Contain("provider-b", "错误里必须点明是哪个供应商的 Key 被拒");
            error.Should().Contain("被上游拒绝", "要区分「没配置」与「配了但被上游拒绝」");
            error.Should().Contain("环境变量 JCC_TEST_GUIDANCE_KEY_B", "Key 来自环境变量时，/login 写 auth.yml 会被覆盖 — 必须指向环境变量");
            error.Should().Contain("更新该环境变量", "下一步要能真正修好这把 Key");
            error.Should().Contain("Authentication Fails", "上游原句要保留，便于核对");
        } finally {
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    /// <summary>被上游拒绝过的供应商不得再出现在「可切换」建议里 —— 否则用户从一条 401 被指到另一条 401。</summary>
    [Fact]
    public async Task ChatCompletions_Advice_SkipsProviderWhoseKeyWasRejected() {
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        Environment.SetEnvironmentVariable(KeyBEnvName, "sk-rejected-for-test");
        try {
            await using var upstreamA = new FakeRejectingUpstream(_port, "model-a");
            await using var upstreamB = new FakeRejectingUpstream(_port, "model-b");
            await StartHubAsync(
                BuildSettings((upstreamA.BaseUrl, "model-a"), (upstreamB.BaseUrl, "model-b")),
                ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            // 第一次：打到有 Key 的 provider-b，上游 401 → Hub 记住这把 Key 被拒
            using var first = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));
            var firstError = await ReadErrorAsync(first);
            first.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"实际错误：{firstError}");

            // 第二次：打到没 Key 的 provider-a —— 建议里不能把用户再指向 provider-b
            using var second = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""{"model":"model-a","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));
            var error = await ReadErrorAsync(second);
            second.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"实际错误：{error}");
            error.Should().NotContain("有可用凭据", "provider-b 的 Key 已被上游拒绝，不能再当作可切换目标");
            error.Should().Contain("已被上游拒绝", "没有可用凭据时要说清为什么没有");
            error.Should().Contain("环境变量 JCC_TEST_GUIDANCE_KEY_B", "被拒的 Key 来自环境变量，出路是改它而不是 /login");
        } finally {
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    /// <summary>唯一有 Key 的供应商被上游拒绝后，/config/default 不能再报 loggedIn=true ——
    /// TUI 登录门与 /status 都以它为真相，否则用户会一直在「已登录」状态撞 401。</summary>
    [Fact]
    public async Task ConfigDefault_AfterUpstreamRejectsKey_ReportsLoggedOutWithHint() {
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        Environment.SetEnvironmentVariable(KeyBEnvName, "sk-rejected-for-test");
        try {
            await using var upstreamB = new FakeRejectingUpstream(_port, "model-b");
            await StartHubAsync(
                BuildSettings(("http://localhost:9997/v1", "model-a"), (upstreamB.BaseUrl, "model-b")),
                ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            using var rejected = await client.PostAsync(
                $"http://localhost:{_port}/v1/chat/completions",
                new StringContent("""{"model":"model-b","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"));
            rejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var configJson = await client.GetStringAsync($"http://localhost:{_port}/config/default");
            configJson.Should().Contain("\"loggedIn\":false", "唯一有 Key 的供应商已被上游拒绝，不能再报已登录");
            configJson.Should().Contain("credentialHint");
            configJson.Should().Contain("credentialShortHint", "TUI footer 要用短状态，避免同一长错误在多处重复");
            configJson.Should().Contain("JCC_TEST_GUIDANCE_KEY_B");
        } finally {
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    /// <summary>模型目录要告诉客户端哪些供应商当前没有可用凭据 — 56 个模型全标成可用会继续骗人。</summary>
    [Fact]
    public async Task Models_MarksProvidersWithoutUsableCredential() {
        Environment.SetEnvironmentVariable(KeyAEnvName, null);
        Environment.SetEnvironmentVariable(KeyBEnvName, "key-b");
        try {
            await StartHubAsync(
                BuildSettings(("http://localhost:9997/v1", "model-a"), ("http://localhost:9998/v1", "model-b")),
                ProviderDefinitionRegistry.CreateEmpty());

            using var client = new HttpClient();
            var json = await client.GetStringAsync($"http://localhost:{_port}/v1/models");
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement.GetProperty("data");

            data.EnumerateArray().Should().Contain(item =>
                item.GetProperty("provider").GetString() == "provider-a"
                && !item.GetProperty("available").GetBoolean(), "provider-a 没有 Key");
            data.EnumerateArray().Should().Contain(item =>
                item.GetProperty("provider").GetString() == "provider-b"
                && item.GetProperty("available").GetBoolean(), "provider-b 有 Key");
        } finally {
            Environment.SetEnvironmentVariable(KeyBEnvName, null);
        }
    }

    /// <summary>错误体里取可执行的那句话（Hub 输出 JSON，非 ASCII 会被转义 — 不能直接对原文断言）。</summary>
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

    /// <summary>两供应商配置：provider-a 无 Key（凭据缺失路径），provider-b 有 Key 且端点为假上游（上游拒绝路径）。</summary>
    private static SettingsJson BuildSettings(
        (string Endpoint, string Model) providerA,
        (string Endpoint, string Model) providerB) => new() {
        Vendor = new Dictionary<string, ProfileSettings> {
            ["provider-a"] = new ProfileSettings {
                Provider = "provider-a",
                Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                Endpoint = providerA.Endpoint,
                ApiKeyEnvVar = KeyAEnvName,
                Model = providerA.Model
            },
            ["provider-b"] = new ProfileSettings {
                Provider = "provider-b",
                Protocol = ProtocolKindEnumConstants.OpenAiCompatible,
                Endpoint = providerB.Endpoint,
                ApiKeyEnvVar = KeyBEnvName,
                Model = providerB.Model
            }
        },
        Current = new CurrentSettings { Profile = "provider-a" }
    };

    /// <summary>假上游 — POST 一律 401（模拟 Key 失效/欠费），模型探测只报自己的一个模型。
    /// 用裸 TcpListener 而非 HttpListener：同进程内两个 HttpListener 的前缀注册会跟被测 Hub 的
    /// HTTP.sys 绑定互相干扰（实测 WSAEACCES），裸 socket 读掉请求头就够。</summary>
    private sealed class FakeRejectingUpstream : IAsyncDisposable {
        private const string UnauthorizedBody =
            """{"error":{"message":"Authentication Fails, Your api key: ****test is invalid","type":"authentication_error"}}""";

        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly string _modelsBody;
        private readonly ConcurrentBag<Task> _responders = [];
        private int _disposed;

        public string BaseUrl { get; }

        /// <param name="excludedPort">被测 Hub 的端口（它还要占 port+1）—— 必须避开，
        /// 否则 OS 常把刚释放的端口再分配过来，Hub 启动就撞「地址已在使用」。</param>
        /// <param name="modelId">本上游目录里唯一的模型（供 Hub 拉取，决定请求路由到哪个供应商）。</param>
        public FakeRejectingUpstream(int excludedPort, string modelId) {
            _modelsBody = """{"data":[{"id":"MODEL_ID","object":"model"}]}""".Replace("MODEL_ID", modelId, StringComparison.Ordinal);
            // 有界重试：排除被测 Hub 的 HTTP 端口与 TCP 端口，避免同进程绑定互相抢占；50 次仍撞端口直接失败，不无线轮询。
            TcpListener? listener = null;
            string? baseUrl = null;
            for (var attempt = 0; attempt < 50; attempt++) {
                var candidateListener = new TcpListener(IPAddress.Loopback, 0);
                candidateListener.Start();
                var candidate = ((IPEndPoint)candidateListener.LocalEndpoint).Port;
                if (candidate != excludedPort && candidate != excludedPort + 1 && candidate + 1 != excludedPort) {
                    listener = candidateListener;
                    baseUrl = $"http://localhost:{candidate}/v1";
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

                    var body = isPost ? UnauthorizedBody : _modelsBody;
                    var status = isPost ? "401 Unauthorized" : "200 OK";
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
