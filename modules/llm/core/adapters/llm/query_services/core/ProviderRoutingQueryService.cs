namespace Api.LLM.QueryServices;

/// <summary>
/// 路由型查询服务（ADR 0170）— 让「运行期切供应商」在不重建 DI 容器、不换 <c>IQueryService</c>
/// 引用的前提下生效。
/// <para>背景：实现是按 <see cref="ProviderConfig.ProtocolKind"/> 在 DI 解析期一次性选定的
/// （<c>ServiceRegistration.CreateQueryService</c>），而协议 / 端点 / 认证头都在构造期定型；
/// 只有换掉实现本身才能真的换协议，但 <c>IQueryService</c> 被 17 处构造函数注入，换实例要重建消费者。</para>
/// <para>做法：本类作为真实实现的**外层**持有同一个 <see cref="ProviderConfig"/> 实例，每次调用按
/// (Vendor, Protocol, Endpoint, ApiKey, Definition) 算身份指纹；指纹变了才重建内层，否则复用。
/// <see cref="ProviderConfig.ModelId"/> 不在指纹里 —— 切模型靠每轮读同一个实例生效（TASK150），
/// 重建实现只会白丢连接状态。</para>
/// <para>层次：<c>BufferedStreamingDecorator(StreamingFallbackDecorator(本类(真实现)))</c>。
/// fallback 装饰器关心「流式失败转缓冲」，与供应商无关，保持一层。</para>
/// </summary>
public sealed class ProviderRoutingQueryService : IQueryService {
    private readonly ProviderConfig _config;
    private readonly Func<ProviderConfig, IQueryService> _createInner;
    private readonly ILogger? _logger;

    private RouteSnapshot? _route;
    private int _innerBuildCount;

    /// <summary>
    /// 初始化路由型查询服务。
    /// </summary>
    /// <param name="config">与请求层共享的供应商配置实例（会被原地写）。</param>
    /// <param name="createInner">按配置创建真实实现的工厂（生产为 <c>QueryServiceFactory</c> 分派）。</param>
    /// <param name="logger">可选日志器 — 重建时打一条，供「切了没生效」类问题定位。</param>
    public ProviderRoutingQueryService(
        ProviderConfig config,
        Func<ProviderConfig, IQueryService> createInner,
        ILogger? logger = null) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(createInner);
        _config = config;
        _createInner = createInner;
        _logger = logger;
    }

    /// <summary>当前内层实现的构造次数 — 诊断用（重建与否的唯一可观测量）。</summary>
    public int InnerBuildCount => Volatile.Read(ref _innerBuildCount);

    /// <inheritdoc />
    public Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        CancellationToken cancellationToken = default)
        => Resolve().GetApiMessageContentsAsync(chatHistory, executionSettings, kernel, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        CancellationToken cancellationToken = default)
        => Resolve().GetStreamEventContentsAsync(chatHistory, executionSettings, kernel, cancellationToken);

    /// <summary>
    /// 取当前实现；身份指纹变化时重建。
    /// <para>并发模型：不可变快照 + CAS（项目禁用 lock，JCC4008）。读命中路径无同步开销；
    /// 两个线程同时判定「该重建」时只有一个能装上，输的一方用装上的那份。</para>
    /// </summary>
    private IQueryService Resolve() {
        while (true) {
            var current = ProviderFingerprint.From(_config);
            var route = Volatile.Read(ref _route);
            if (route is not null && route.Fingerprint.Equals(current)) {
                return route.Inner;
            }

            var candidate = new RouteSnapshot(_createInner(_config), current);
            if (Interlocked.CompareExchange(ref _route, candidate, route) == route) {
                Interlocked.Increment(ref _innerBuildCount);
                _logger?.LogInformation(
                    "[LLM:PROVIDER-ROUTE] 供应商身份变化，重建查询服务 → {Vendor}/{Protocol} endpoint={Endpoint}",
                    current.Vendor, current.Protocol, current.Endpoint ?? "(协议默认)");
                return candidate.Inner;
            }
        }
    }

    /// <summary>
    /// 供应商身份指纹 — 决定「要不要换实现」的全部输入。
    /// <para>Definition 按引用比较：注册表返回的就是同一定义实例，切换才会换引用。</para>
    /// </summary>
    private readonly record struct ProviderFingerprint(
        string Vendor,
        string Protocol,
        string? Endpoint,
        string ApiKey,
        IProviderDefinition? Definition) {
        /// <summary>从当前配置取值 — 每次调用现算，配置被原地写后立即反映。</summary>
        /// <param name="config">与请求层共享的供应商配置实例。</param>
        public static ProviderFingerprint From(ProviderConfig config)
            => new(config.Vendor, config.Protocol, config.Endpoint, config.ApiKey, config.Definition);
    }

    /// <summary>一次装配结果 — 内层实现与它对应的指纹，整体替换保证两者不会错配。</summary>
    private sealed class RouteSnapshot {
        /// <summary>创建快照。</summary>
        /// <param name="inner">已构造的真实实现。</param>
        /// <param name="fingerprint">构造它时的身份指纹。</param>
        public RouteSnapshot(IQueryService inner, ProviderFingerprint fingerprint) {
            Inner = inner;
            Fingerprint = fingerprint;
        }

        /// <summary>真实实现。</summary>
        public IQueryService Inner { get; }

        /// <summary>构造该实现时的身份指纹。</summary>
        public ProviderFingerprint Fingerprint { get; }
    }
}
