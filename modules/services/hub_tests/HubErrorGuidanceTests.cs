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
        _server = new AgentHubServer(settings, registry, _port);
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

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_server is not null) {
            await _server.StopAsync();
            await _server.DisposeAsync();
            _server = null;
        }
    }
}
