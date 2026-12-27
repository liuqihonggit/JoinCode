namespace Composition.Tests.Commands;

/// <summary>
/// /login 命令单元测试 — 覆盖 provider 解析(默认 openai/大小写归一)/不支持 provider 提示与引导/
/// API Key 空输入与 null 回调降级/API Key 成功登录(auth.json 写入+登录后刷新缓存)/
/// Endpoint 交互式收集(Azure 形态两分支)/OAuth 前置缺失三级降级/OAuth 授权码为空
/// <para>auth.json 写入经 InMemoryFileSystem(0磁盘IO),路径与命令侧 AppDataConstants.Paths.AuthFilePath 同源</para>
/// </summary>
[Collection("command-output")]
public sealed class LoginCommandTest {
    private static readonly string AuthPath = AppDataConstants.Paths.AuthFilePath;

    /// <summary>
    /// 假 Provider 定义 — 实现 IProviderDefinition 抽象成员,OAuth/Endpoint 行为由构造参数控制,
    /// SerializeAuthCredentials 覆写为复合凭证格式以便断言 endpoint 收集链路
    /// </summary>
    private sealed class FakeProviderDefinition : IProviderDefinition {
        private readonly bool _supportsOAuth;
        private readonly OAuthConfig? _oauthConfig;
        private readonly bool _requiresEndpoint;

        private readonly string _providerName;
        private readonly string _displayName;

        public FakeProviderDefinition(
            bool supportsOAuth = false,
            OAuthConfig? oauthConfig = null,
            bool requiresEndpoint = false,
            string providerName = "openai",
            string displayName = "OpenAI") {
            _supportsOAuth = supportsOAuth;
            _oauthConfig = oauthConfig;
            _requiresEndpoint = requiresEndpoint;
            _providerName = providerName;
            _displayName = displayName;
        }

        public VendorKind Vendor => VendorKind.OpenAi;
        public ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;
        public string ProviderName => _providerName;
        public string DisplayName => _displayName;
        public string DefaultModelId => "test-model";
        public string DefaultFastModelId => "test-model";
        public string? DefaultEndpoint => null;
        public IEnumerable<ModelEntry> AvailableModels => [];
        public string? ApiKeyEnvironmentVariable => "OPENAI_API_KEY";
        public string? EndpointEnvironmentVariable => null;
        public string? ResolveApiKeyFromEnv() => null;
        public bool IsValid(ProviderConfig config) => true;
        public string GetBaseUrl(ProviderConfig config) => "https://api.openai.com/v1";
        public string GetChatEndpoint(ProviderConfig config) => "chat/completions";
        public void ConfigureHttpClient(HttpClient client, ProviderConfig config) { }

        public bool SupportsOAuth => _supportsOAuth;
        public OAuthConfig? GetOAuthConfig() => _oauthConfig;
        public bool RequiresInteractiveEndpoint => _requiresEndpoint;
        public string? EndpointPromptText => "请输入 Endpoint:";
        public string? EndpointRequiredMessage => "Endpoint 不能为空";
        public string SerializeAuthCredentials(string apiKey, string? endpoint)
            => _requiresEndpoint && endpoint is not null
                ? $"endpoint={endpoint};key={apiKey}"
                : apiKey;
    }

    private static Mock<IProviderDefinitionRegistry> CreateRegistry(
        Func<string, IProviderDefinition?> tryGet,
        params string[] registeredProviders) {
        var mock = new Mock<IProviderDefinitionRegistry>();
        mock.Setup(r => r.TryGet(It.IsAny<string>())).Returns(tryGet);
        mock.Setup(r => r.GetRegisteredProviders()).Returns(registeredProviders);
        return mock;
    }

    [Fact]
    public async Task Execute_UnknownProvider_ShowsErrorWithSupportedList() {
        var registry = CreateRegistry(_ => null, "openai", "anthropic");
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var readPasswordCalled = false;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "bogus",
            readPassword: _ => { readPasswordCalled = true; return "sk-key"; });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("不支持的提供商: bogus");
        output.Should().Contain("openai, anthropic");
        output.Should().Contain("不带参数运行 /login 可按列表选择");
        readPasswordCalled.Should().BeFalse("未知 provider 不应进入密钥输入环节");
    }

    [Fact]
    public async Task Execute_Status_ShowsCurrentProviderAndCredentialState() {
        var services = CommandTestHarness.CreateServices(
            workflowConfig: new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "deepseek", ApiKey = "sk-test", ModelId = "deepseek-chat" },
            });
        var readPasswordCalled = false;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "status",
            readPassword: _ => { readPasswordCalled = true; return "sk-key"; });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("登录状态:");
        output.Should().Contain("供应商: deepseek");
        output.Should().Contain("凭据: 已配置");
        output.Should().Contain("模型: deepseek-chat");
        output.Should().NotContain("sk-test", "状态查询不能回显 API Key");
        readPasswordCalled.Should().BeFalse("/login status 是只读查询，不能进入密钥输入");
    }

    [Fact]
    public async Task Execute_StatusWithExtraArgs_ShowsUsageWithoutReadingCredential() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "status extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /login status");
        output.Should().NotContain("不支持的提供商: status");
    }

    /// <summary>
    /// Hub 形态（ADR 0155 默认安装即 Hub 客户端）下 /login 必须照常写 auth.yml ——
    /// Hub 每次请求按名读同一份凭据，此前空注册表让默认安装根本无法录入密钥（TASK185 真机复现）。
    /// </summary>
    [Fact]
    public async Task Execute_HubMode_WritesSharedAuthFileInsteadOfRefusing() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object),
            workflowConfig: new WorkflowConfig { Provider = new ProviderConfig { Vendor = "hub" } });
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-hub-123");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("OpenAI 登录成功！");
        output.Should().NotContain("请在 Hub 端配置凭据", "Hub 与 jcc 共用本机 auth.yml，把用户支去服务端配置是死路");
        output.Should().NotContain("本次会话不会使用", "Hub 会话路由直接读取共享凭据，不能和“凭据即时生效”自相矛盾");
        fs.FileExists(AuthPath).Should().BeTrue("Hub 模式下凭据同样落 auth.yml");
    }

    [Fact]
    public async Task Execute_EmptyArgs_PromptMessageIncludesProviderChoicesBeforeSelection() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(name => name == "openai" ? definition : null, "openai", "deepseek");
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            configureDi: di => di.AddSingleton(registry.Object));
        string? promptMessage = null;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "",
            prompt: message => { promptMessage = message; return "1"; },
            readPassword: _ => "sk-key");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        promptMessage.Should().NotBeNull();
        promptMessage.Should().Contain("1. openai");
        promptMessage.Should().Contain("2. deepseek");
        promptMessage.Should().Contain("直接回车默认 openai");
        output.Should().Contain("OpenAI 登录成功！");
    }

    [Fact]
    public async Task Execute_EmptyArgs_AcceptsProviderNameInInteractivePrompt() {
        var definition = new FakeProviderDefinition();
        string? resolved = null;
        var registry = CreateRegistry(name => {
            resolved = name;
            return name == "deepseek" ? definition : null;
        }, "openai", "deepseek");
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            configureDi: di => di.AddSingleton(registry.Object));
        string? promptMessage = null;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "",
            prompt: message => { promptMessage = message; return "DeepSeek"; },
            readPassword: _ => "sk-key");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        promptMessage.Should().Contain("序号或名称");
        resolved.Should().Be("deepseek", "交互式选择应接受供应商名称（大小写不敏感）而不只认序号");
        output.Should().Contain("登录成功！");
    }

    /// <summary>
    /// 非 Hub 但 vendor 配置为空时也不该输出空列表尾巴（"支持的提供商: "）。
    /// </summary>
    [Fact]
    public async Task Execute_NoProviderConfigured_ShowsConfigGuidance() {
        var registry = CreateRegistry(_ => null);
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        output.Should().Contain("settings.yml");
        output.Should().NotContain("支持的提供商: ");
    }

    [Fact]
    public async Task Execute_EmptyArgs_HubVendor_FallsBackToOpenAiInsteadOfReportingHubUnsupported() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(name => string.Equals(name, "openai", StringComparison.OrdinalIgnoreCase) ? definition : null, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object),
            workflowConfig: new WorkflowConfig { Provider = new ProviderConfig { Vendor = "hub" } });
        var context = CommandTestHarness.CreateContext(
            services, arguments: "",
            prompt: _ => "",
            readPassword: _ => "sk-hub-123");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        output.Should().NotContain("不支持的提供商: hub", "hub 是会话路由，不是可登录供应商，裸 /login 应回落到默认 openai");
        output.Should().Contain("OpenAI 登录成功！");
    }

    [Fact]
    public async Task Execute_EmptyArgs_NoInputChannel_ShowsProviderUsageInsteadOfDefaulting() {
        string? resolved = null;
        var registry = CreateRegistry(name => {
            resolved = name;
            return null;
        }, "openai", "deepseek");
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        resolved.Should().BeNull("无交互通道时不能偷偷选 openai 再报空 Key");
        output.Should().Contain("当前环境没有交互式输入通道");
        output.Should().Contain("支持的提供商: openai, deepseek");
        output.Should().Contain("用法: /login <provider>");
        output.Should().Contain("/login status");
    }

    [Fact]
    public async Task Execute_ProviderName_IsNormalizedToLowerCase() {
        var requested = string.Empty;
        var registry = CreateRegistry(name => {
            requested = name;
            return null;
        });
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "OpenAI");

        await CommandTestHarness.CaptureOutputAsync(() => new LoginCommand().ExecuteAsync(context));

        requested.Should().Be("openai", "provider 参数应 ToLowerInvariant 归一后再查注册表");
    }

    [Fact]
    public async Task Execute_EmptyApiKey_ShowsErrorWithoutAuthWrite() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "   ");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("API Key 不能为空");
        output.Should().NotContain("登录成功");
        output.Should().NotContain("已重置成本和速率限制数据", "登录失败不应触发登录后刷新");
        fs.FileExists(AuthPath).Should().BeFalse("失败的登录不应写入 auth.json");
    }

    [Fact]
    public async Task Execute_NullReadPasswordCallback_DegradesToFailedLogin() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "openai", readPassword: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("API Key 不能为空", "ReadPassword 回调缺失(无输入通道)应等价空密钥降级");
        output.Should().Contain("没有密钥输入通道", "无输入通道要给凭据文件位置与格式，而不是停在报错上");
        output.Should().NotContain("非交互模式", "TUI 恒置 ForceNonInteractive，不能据此谎报非交互");
        fs.FileExists(AuthPath).Should().BeFalse();
    }

    [Fact]
    public async Task Execute_CancelledPasswordPrompt_ShouldReportCancelledNotEmpty() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已取消登录", "ESC 取消是用户决定，不能报成输入错误");
        output.Should().NotContain("API Key 不能为空");
        fs.FileExists(AuthPath).Should().BeFalse();
    }

    [Fact]
    public async Task Execute_ValidApiKey_PersistsAuthFileAndRefreshes() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var rateLimitTracker = new Mock<IRateLimitTracker>();
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            rateLimitTracker: rateLimitTracker.Object,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-test-123");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 登录到 OpenAI ===");
        output.Should().Contain("OpenAI 登录成功！");
        output.Should().Contain("已重置成本和速率限制数据", "登录成功后应刷新成本与速率限制");
        rateLimitTracker.Verify(t => t.Clear(), Times.Once, "登录后刷新应清除速率限制缓存");
        fs.FileExists(AuthPath).Should().BeTrue("成功登录应写入 auth.yml");
        var authContent = ConfigTextFormat.ToJson(AuthPath, await fs.ReadAllTextAsync(AuthPath));
        authContent.Should().Contain("\"openai\"", "auth.yml 的键应为 provider 小写标识");
        authContent.Should().Contain("sk-test-123", "auth.yml 应存储 SerializeAuthCredentials 序列化的凭证");
    }

    [Fact]
    public async Task Execute_ValidApiKey_UpdatesActiveProviderApiKey() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var config = new WorkflowConfig { Provider = new ProviderConfig { Vendor = "openai" } };
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            workflowConfig: config,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-mock-login-only");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        // 同一进程的 /status、banner、登录门都读运行态 ApiKey：只落盘不写回会「登录成功」与「未登录」同屏
        config.Provider.ApiKey.Should().Be("sk-mock-login-only", "登录后必须刷新运行态凭据，否则本进程仍判未登录");
        output.Should().NotContain("本次会话不会使用", "供应商与当前会话一致时不该出现错位告警");
    }

    [Fact]
    public async Task Execute_OtherProviderThanActive_KeepsActiveKeyAndWarns() {
        var definition = new FakeProviderDefinition();
        var registry = CreateRegistry(_ => definition, "openai");
        var config = new WorkflowConfig { Provider = new ProviderConfig { Vendor = "deepseek" } };
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            workflowConfig: config,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-mock-login-only");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        config.Provider.ApiKey.Should().BeEmpty("登录别的供应商不得把当前会话凭据写成另一个供应商的 Key");
        output.Should().Contain("当前会话供应商是 deepseek", "登录错位必须给出可操作提示（否则表现为登录成功但请求仍无凭据）");
        output.Should().Contain("/vendor openai");
    }

    [Fact]
    public async Task Execute_EndpointProvider_EmptyEndpoint_ShowsError() {
        var definition = new FakeProviderDefinition(requiresEndpoint: true);
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-key",
            prompt: _ => "  ");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("Endpoint 不能为空", "RequiresInteractiveEndpoint 供应商空 endpoint 应拒绝");
        fs.FileExists(AuthPath).Should().BeFalse("endpoint 校验失败不应写 auth.json");
    }

    [Fact]
    public async Task Execute_EndpointProvider_ValidEndpoint_SerializesCompoundCredentials() {
        var definition = new FakeProviderDefinition(requiresEndpoint: true);
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai",
            readPassword: _ => "sk-key",
            prompt: _ => "https://my-resource.openai.azure.com");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("登录成功");
        fs.FileExists(AuthPath).Should().BeTrue();
        var authContent = await fs.ReadAllTextAsync(AuthPath);
        authContent.Should().Contain("endpoint=https://my-resource.openai.azure.com",
            "复合凭证应含交互收集的 endpoint");
        authContent.Should().Contain("key=sk-key", "复合凭证应含 API Key");
    }

    [Fact]
    public async Task Execute_OAuthWithoutPkceGenerator_ShowsError() {
        var definition = new FakeProviderDefinition(supportsOAuth: true);
        var registry = CreateRegistry(_ => definition, "openai");
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "openai --oauth");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("PKCE 生成器未初始化");
        output.Should().NotContain("登录成功");
        fs.FileExists(AuthPath).Should().BeFalse();
    }

    [Fact]
    public async Task Execute_OAuthWithoutTokenStorage_ShowsError() {
        var definition = new FakeProviderDefinition(supportsOAuth: true);
        var registry = CreateRegistry(_ => definition, "openai");
        var pkce = new Mock<IPkceGenerator>();
        pkce.Setup(g => g.Generate()).Returns(new PkceParameters {
            CodeVerifier = "verifier-0123456789012345678901234567890123456789",
            CodeChallenge = "challenge",
            CodeChallengeMethod = "S256",
        });
        var services = CommandTestHarness.CreateServices(
            pkceGenerator: pkce.Object,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "openai --oauth");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("Token 存储未初始化");
    }

    [Fact]
    public async Task Execute_OAuthWithoutConfig_ShowsError() {
        var definition = new FakeProviderDefinition(supportsOAuth: true, oauthConfig: null);
        var registry = CreateRegistry(_ => definition, "openai");
        var pkce = new Mock<IPkceGenerator>();
        pkce.Setup(g => g.Generate()).Returns(new PkceParameters {
            CodeVerifier = "verifier-0123456789012345678901234567890123456789",
            CodeChallenge = "challenge",
            CodeChallengeMethod = "S256",
        });
        var tokenStorage = new Mock<ITokenStorage>();
        var services = CommandTestHarness.CreateServices(
            pkceGenerator: pkce.Object,
            tokenStorage: tokenStorage.Object,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "openai --oauth");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("OpenAI 不支持 OAuth 登录", "GetOAuthConfig 为 null 时应提示供应商不支持");
    }

    [Fact]
    public async Task Execute_OAuthEmptyAuthCode_ShowsErrorWithoutTokenSave() {
        var oauthConfig = new OAuthConfig {
            Provider = "openai",
            ClientId = ClientId.From("client-id"),
            AuthorizationEndpoint = "https://auth.example.com/authorize",
            TokenEndpoint = "https://auth.example.com/token",
            RedirectUri = "http://localhost:8913/callback",
        };
        var definition = new FakeProviderDefinition(supportsOAuth: true, oauthConfig: oauthConfig);
        var registry = CreateRegistry(_ => definition, "openai");
        var pkce = new Mock<IPkceGenerator>();
        pkce.Setup(g => g.Generate()).Returns(new PkceParameters {
            CodeVerifier = "verifier-0123456789012345678901234567890123456789",
            CodeChallenge = "challenge",
            CodeChallengeMethod = "S256",
        });
        var tokenStorage = new Mock<ITokenStorage>();
        var services = CommandTestHarness.CreateServices(
            pkceGenerator: pkce.Object,
            tokenStorage: tokenStorage.Object,
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(
            services, arguments: "openai --oauth",
            prompt: _ => "   ");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("请在浏览器中打开以下链接进行授权", "应输出授权 URL 引导用户");
        output.Should().Contain("https://auth.example.com/authorize");
        output.Should().Contain("授权码不能为空", "空授权码应拒绝,不得发起令牌交换");
        tokenStorage.Verify(t => t.SaveTokenAsync(It.IsAny<string>(), It.IsAny<OAuthToken>(), It.IsAny<CancellationToken>()),
            Times.Never, "空授权码不应保存任何令牌");
    }

    [Fact]
    public async Task Execute_OnlyOAuthFlag_NoInputChannel_ShowsProviderUsageInsteadOfUnsupportedProvider() {
        var registry = CreateRegistry(_ => null, "openai");
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "--oauth");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        output.Should().Contain("当前环境没有交互式输入通道");
        output.Should().NotContain("不支持的提供商: --oauth", "provider 可省略，--oauth 是旗标不能当成供应商名");
    }

    [Fact]
    public async Task Execute_OAuthFlagBeforeProvider_StillUsesOAuthPath() {
        var definition = new FakeProviderDefinition(supportsOAuth: true);
        var registry = CreateRegistry(_ => definition, "openai");
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "--oauth openai");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        output.Should().Contain("PKCE 生成器未初始化", "旗标在前的写法也必须识别为 OAuth 登录");
        output.Should().NotContain("不支持的提供商");
    }

    /// <summary>人性化登录引导：密码框消息内嵌注册网址、默认接入点与手改文件，TUI 对话框内可见。</summary>
    [Fact]
    public async Task Execute_LoginGuideEnabled_PasswordPromptIncludesSignupUrlAndEndpointFile() {
        var definition = new FakeProviderDefinition(providerName: "deepseek", displayName: "DeepSeek");
        var registry = CreateRegistry(name => name == "deepseek" ? definition : null, "deepseek");
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            configureDi: di => di.AddSingleton(registry.Object));
        string? passwordMessage = null;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "deepseek",
            readPassword: message => { passwordMessage = message; return "sk-key"; });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new LoginCommand().ExecuteAsync(context));

        passwordMessage.Should().NotBeNull();
        passwordMessage.Should().Contain("https://platform.deepseek.com/api_keys");
        passwordMessage.Should().Contain("https://api.deepseek.com");
        passwordMessage.Should().Contain("vendor.deepseek.endpoint");
        passwordMessage.Should().Contain("settings.yml");
        passwordMessage.Should().Contain("输入 o 打开注册页");
        output.Should().Contain("https://platform.deepseek.com/api_keys");
    }

    /// <summary>开关关闭二值对照 — 回退旧提示，不展示引导网址与接入点说明。</summary>
    [Fact]
    public async Task Execute_LoginGuideDisabled_PasswordPromptOmitsGuide() {
        var previous = Environment.GetEnvironmentVariable("JCC_LOGIN_GUIDE");
        Environment.SetEnvironmentVariable("JCC_LOGIN_GUIDE", "false");
        try {
            var definition = new FakeProviderDefinition(providerName: "deepseek", displayName: "DeepSeek");
            var registry = CreateRegistry(_ => definition, "deepseek");
            var services = CommandTestHarness.CreateServices(
                fileSystem: TestFileSystem.Current,
                configureDi: di => di.AddSingleton(registry.Object));
            string? passwordMessage = null;
            var context = CommandTestHarness.CreateContext(
                services, arguments: "deepseek",
                readPassword: message => { passwordMessage = message; return "sk-key"; });

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(
                () => new LoginCommand().ExecuteAsync(context));

            passwordMessage.Should().Be("请输入 DeepSeek API Key:");
            output.Should().NotContain("https://platform.deepseek.com/api_keys");
        } finally {
            Environment.SetEnvironmentVariable("JCC_LOGIN_GUIDE", previous);
        }
    }

    /// <summary>裸 /login 供应商选择列表按供应商给出不同注册网址。</summary>
    [Fact]
    public async Task Execute_EmptyArgs_LoginPromptListsDifferentVendorUrls() {
        var registry = CreateRegistry(_ => null, "openai", "deepseek");
        var services = CommandTestHarness.CreateServices(
            fileSystem: TestFileSystem.Current,
            configureDi: di => di.AddSingleton(registry.Object));
        string? promptMessage = null;
        var context = CommandTestHarness.CreateContext(
            services, arguments: "",
            prompt: message => { promptMessage = message; return "bogus"; },
            readPassword: _ => "sk-key");

        await CommandTestHarness.CaptureOutputAsync(() => new LoginCommand().ExecuteAsync(context));

        promptMessage.Should().Contain("https://platform.openai.com/api-keys");
        promptMessage.Should().Contain("https://platform.deepseek.com/api_keys");
    }
}
