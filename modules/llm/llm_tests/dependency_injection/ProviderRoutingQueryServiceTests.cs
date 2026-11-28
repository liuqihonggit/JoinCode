namespace Llm.Tests.DependencyInjection;

/// <summary>
/// TASK151 / ADR 0170 — 路由型 QueryService：按供应商身份指纹决定是否重建真实现。
/// <para>锁住四件不能退让的事：模型变化不重建（TASK150 的每轮读要靠同一个实例）、
/// 协议/端点/密钥变化必重建、流式与非流式走同一条路由、构造次数与调用次数无关。</para>
/// </summary>
public class ProviderRoutingQueryServiceTests {
    private static readonly MessageList EmptyHistory = new();

    [Fact]
    public async Task SameProvider_Should_BuildInnerOnce_AcrossMultipleCalls() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await Consume(service);
        await Consume(service);
        await Consume(service);

        builds.Should().Be(1, "配置没变就不该重建：真实现每轮读同一个 ProviderConfig 实例");
    }

    [Fact]
    public async Task ModelIdChange_Should_Not_Rebuild() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await Consume(service);
        config.ModelId = "another-model";
        await Consume(service);

        builds.Should().Be(1, "切模型靠每轮读配置生效（TASK150），重建实现是多余且会丢连接状态");
    }

    [Fact]
    public async Task ProtocolChange_Should_Rebuild() {
        var config = Config();
        var builds = 0;
        var seen = new List<string>();
        var service = Router(config, cfg => {
            builds++;
            seen.Add(cfg.Protocol);
            return new StubQueryService();
        });

        await Consume(service);
        config.Protocol = "anthropic";
        await Consume(service);

        builds.Should().Be(2);
        seen.Should().Equal("openai-compatible", "anthropic");
    }

    [Fact]
    public async Task EndpointChange_Should_Rebuild() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await Consume(service);
        config.Endpoint = "https://gateway.internal/v1";
        await Consume(service);

        builds.Should().Be(2, "端点写在实现构造期，不重建就等于请求还发旧地址");
    }

    [Fact]
    public async Task ApiKeyChange_Should_Rebuild() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await Consume(service);
        config.ApiKey = "sk-another";
        await Consume(service);

        builds.Should().Be(2, "认证头在构造期定型，换密钥必须换实现");
    }

    [Fact]
    public async Task DefinitionChange_Should_Rebuild() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await Consume(service);
        config.Definition = new StubDefinition(VendorKind.OpenAi, ProtocolKind.Anthropic);
        await Consume(service);

        builds.Should().Be(2, "定义决定端点路径与认证方式，换定义等于换协议知识");
    }

    [Fact]
    public async Task StreamingPath_Should_RouteThroughSameInner() {
        var config = Config();
        var builds = 0;
        var service = Router(config, _ => { builds++; return new StubQueryService(); });

        await foreach (var _ in service.GetStreamEventContentsAsync(EmptyHistory)) { }
        config.Protocol = "anthropic";
        await foreach (var _ in service.GetStreamEventContentsAsync(EmptyHistory)) { }

        builds.Should().Be(2, "流式与非流式共用同一个解析点，否则两条路径会在切换后分叉");
    }

    [Fact]
    public async Task RebuiltInner_Should_ReceiveSubsequentCalls() {
        var config = Config();
        var first = new StubQueryService();
        var second = new StubQueryService();
        var queue = new Queue<IQueryService>([first, second]);
        var service = Router(config, _ => queue.Dequeue());

        await Consume(service);
        config.Protocol = "anthropic";
        await Consume(service);
        await Consume(service);

        first.Calls.Should().Be(1, "旧实现不该再被调用");
        second.Calls.Should().Be(2, "新实现接管后续全部调用");
    }

    private static ProviderConfig Config() => new() {
        Vendor = "openai",
        Protocol = "openai-compatible",
        Endpoint = "https://api.openai.com/v1",
        ApiKey = "sk-test",
        ModelId = "gpt-4o",
        Definition = new StubDefinition(VendorKind.OpenAi, ProtocolKind.OpenAiCompatible),
    };

    private static ProviderRoutingQueryService Router(ProviderConfig config, Func<ProviderConfig, IQueryService> create)
        => new(config, create);

    private static async Task Consume(IQueryService service)
        => _ = await service.GetApiMessageContentsAsync(EmptyHistory);

    /// <summary>假实现 — 只记调用次数，协议细节与本测试无关。</summary>
    private sealed class StubQueryService : IQueryService {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
            MessageList chatHistory,
            ChatOptions? executionSettings = null,
            IChatClient? kernel = null,
            CancellationToken cancellationToken = default) {
            Calls++;
            return Task.FromResult<IReadOnlyList<ApiMessage>>(Array.Empty<ApiMessage>());
        }

        public async IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
            MessageList chatHistory,
            ChatOptions? executionSettings = null,
            IChatClient? kernel = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
            Calls++;
            await Task.CompletedTask;
            yield break;
        }
    }

    /// <summary>最小定义 — 路由只按引用比较，不读内部成员。</summary>
    private sealed class StubDefinition(VendorKind vendor, ProtocolKind protocol) : IProviderDefinition {
        public VendorKind Vendor => vendor;
        public ProtocolKind Protocol => protocol;
        public string ProviderName => vendor.ToValue();
        public string DisplayName => ProviderName;
        public string DefaultModelId => "stub-model";
        public string DefaultFastModelId => "stub-fast";
        public string? DefaultEndpoint => null;
        public IEnumerable<ModelEntry> AvailableModels => [];
        public string? ResolveApiKeyFromEnv() => null;
        public string? ApiKeyEnvironmentVariable => null;
        public string? EndpointEnvironmentVariable => null;
        public bool IsValid(ProviderConfig config) => true;
        public string GetBaseUrl(ProviderConfig config) => config.Endpoint ?? string.Empty;
        public string GetChatEndpoint(ProviderConfig config) => "chat/completions";
        public void ConfigureHttpClient(HttpClient client, ProviderConfig config) { }
    }
}
