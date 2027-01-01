namespace Core.Hub.Server;

public sealed partial class AgentHubServer : IAsyncDisposable {
    private readonly HttpListener _httpListener;
    private readonly ILogger<AgentHubServer>? _logger;
    private readonly CancellationTokenSource _cts;
    private readonly AgentRegistry _agentRegistry = new();
    private volatile ProviderCatalog _catalog = new();
    private Task? _listenerTask;
    private Task? _tcpListenerTask;
    private Task? _startupStatusTask;
    private Task? _modelFetchTask;
    private readonly TcpListener? _tcpListener;
    private volatile bool _running;
    private volatile string? _managedCustomHeadersHelper;
    private int _disposed;

    /// <summary>上游拒绝过的 Key（供应商 → 那把被拒的 Key）：记住具体值，Key 一换（/login）即自动失效 ——
    /// 「已配置」不等于「能用」，不区分就会把用户从一条 401 指向另一条 401。</summary>
    private readonly ConcurrentDictionary<string, SecretString> _rejectedKeys =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>TCP 消息推送端口（SSE 降级备用）。</summary>
    public PortNumber TcpPort { get; }

    /// <summary>获取服务器监听端口。</summary>
    public PortNumber Port { get; }

    /// <summary>获取服务器是否正在运行。</summary>
    public bool IsRunning => _running;

    /// <summary>获取已连接的 Agent 数量。</summary>
    public int ConnectedAgents => _agentRegistry.Count;

    /// <summary>获取供应商目录 — 统一内存结构，消费点通过 catalog[providerName].CurrentModel 解引用。</summary>
    public ProviderCatalog Catalog => _catalog;

    /// <summary>
    /// 构造 AgentHubServer — 多 Agent 中央服务器。
    /// </summary>
    /// <param name="settings">settings.json 配置（vendor 字典作为模型配置来源）。</param>
    /// <param name="providerRegistry">Provider 定义注册表（用于配置认证头）。</param>
    /// <param name="port">监听端口；null = 生产默认 3457。</param>
    /// <param name="host">监听主机，默认 localhost。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="managedCustomHeadersHelper">已启用的托管动态请求头命令（null = 未启用；由 Program 加载 managed-settings 并经策略门控解析）。</param>
    public AgentHubServer(
        SettingsJson settings,
        IProviderDefinitionRegistry providerRegistry,
        PortNumber? port = null,
        string host = "localhost",
        ILogger<AgentHubServer>? logger = null,
        string? managedCustomHeadersHelper = null) {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providerRegistry);
        _logger = logger;
        _managedCustomHeadersHelper = managedCustomHeadersHelper;
        var effectivePort = port ?? PortNumber.From(3457);
        Port = effectivePort;
        // port+1 超出 1–65535 时由 PortNumber.From fail-fast（沿用原构造期范围防御）。
        TcpPort = PortNumber.From(effectivePort.Value + 1);
        _cts = new CancellationTokenSource();
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://{host}:{effectivePort.Value}/");
        _tcpListener = new TcpListener(IPAddress.Loopback, TcpPort.Value);

        BuildCatalog(settings, providerRegistry);
    }

    /// <summary>启动服务器。</summary>
    public void Start() {
        if (_running) {
            _logger?.LogWarning("[AgentHubServer] 服务器已在运行");
            return;
        }

        _httpListener.Start();
        _running = true;
        _logger?.LogInformation("[AgentHubServer] 服务器已启动，端口: {Port}", Port.Value);

        _startupStatusTask = Task.Run(async () => await ReportStartupStatusAsync().ConfigureAwait(false));
        _modelFetchTask = Task.Run(async () => await FetchModelsAsync().ConfigureAwait(false));

        _listenerTask = Task.Run(ListenAsync);
        if (_tcpListener is not null) {
            _tcpListener.Start();
            _tcpListenerTask = Task.Run(TcpListenAsync);
            _logger?.LogInformation("[AgentHubServer] TCP 消息端口已启动: {TcpPort}", TcpPort.Value);
        }
    }

    /// <summary>
    /// 从 settings + registry 构建 ProviderCatalog — 把协议/模型/APIKey/Endpoint 组装到 ProviderEntry 中。
    /// <para>目录来源 = ADR 0197 内置预设 ∪ settings.yml 的 vendor 节点。只遍历 settings.Vendor 时，
    /// 全新安装（还没写过 vendor 节点）会得到空目录：客户端拉不到模型，请求被兜底到 provider[0]，
    /// 报出来的「API Key 未配置」还是用户没选过的供应商（TASK185 真机复现）。</para>
    /// </summary>
    private void BuildCatalog(SettingsJson settings, IProviderDefinitionRegistry registry) {
        var currentProvider = settings.Current?.Profile ?? string.Empty;
        var entries = new Dictionary<string, ProviderEntry>(StringComparer.OrdinalIgnoreCase);

        var userProfiles = settings.Vendor is { Count: > 0 }
            ? (IEnumerable<string>)settings.Vendor.Keys
            : Array.Empty<string>();

        foreach (var providerName in registry.GetRegisteredProviders()
                     .Concat(userProfiles)
                     .Distinct(StringComparer.OrdinalIgnoreCase)) {
            var profile = settings.Vendor is not null && settings.Vendor.TryGetValue(providerName, out var p)
                ? p : new ProfileSettings { Provider = providerName };
            var definition = registry.TryGet(providerName);

            // 用户显式 endpoint > 内置预设端点（ADR 0197）——预设没端点的供应商（azure/agnes 等）仍需用户配置
            var endpoint = !string.IsNullOrEmpty(profile.Endpoint) ? profile.Endpoint : definition?.DefaultEndpoint;
            if (string.IsNullOrEmpty(endpoint)) {
                _logger?.LogDebug("[AgentHubServer] Provider '{Name}' 无 endpoint，跳过", providerName);
                continue;
            }

            var apiKey = ResolveApiKey(profile, definition);
            var models = BuildModelEntries(profile);
            var currentModel = ResolveCurrentModel(profile, models);

            var entry = new ProviderEntry(
                name: providerName,
                endpoint: endpoint,
                protocol: profile.Protocol ?? definition?.Protocol.ToValue() ?? ProtocolKindEnumConstants.OpenAiCompatible,
                apiKeyEnvVar: profile.ApiKeyEnvVar ?? definition?.ApiKeyEnvironmentVariable,
                currentModel: currentModel,
                models: models);

            entries[providerName] = entry;

            var keyStatus = apiKey.IsEmpty ? "未配置" : "已配置";
            _logger?.LogInformation("[AgentHubServer] Provider: {Name} | 协议: {Protocol} | API Key: {KeyStatus} | 模型数: {ModelCount}",
                providerName, entry.Protocol, keyStatus, models.Count);
        }

        var catalog = new ProviderCatalog();
        catalog.UpdateProviders(entries, currentProvider);
        _catalog = catalog;
    }

    /// <summary>从 ProfileSettings 构建 ModelEntry 列表。</summary>
    private static IReadOnlyList<ModelEntry> BuildModelEntries(ProfileSettings profile) {
        var list = new List<ModelEntry>();
        if (profile.Models is not null) {
            foreach (var m in profile.Models) {
                list.Add(new ModelEntry(
                    id: m.Id,
                    displayName: string.IsNullOrWhiteSpace(m.DisplayName) ? m.Id : m.DisplayName,
                    contextWindow: m.ContextWindow,
                    description: m.Description));
            }
        }
        return list;
    }

    /// <summary>解析当前模型 — 优先 profile.Model，其次 models 列表第一个。</summary>
    private static ModelEntry? ResolveCurrentModel(ProfileSettings profile, IReadOnlyList<ModelEntry> models) {
        if (string.IsNullOrEmpty(profile.Model)) {
            return models.Count > 0 ? models[0] : null;
        }
        var match = models.FirstOrDefault(m =>
            string.Equals(m.Id, profile.Model, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match;
        return new ModelEntry(profile.Model, profile.Model, 0);
    }

    /// <summary>停止服务器。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task StopAsync(CancellationToken cancellationToken = default) {
        _cts.Cancel();
        _running = false;

        _httpListener.Stop();
        _tcpListener?.Stop();

        await _agentRegistry.CloseAllAsync(cancellationToken).ConfigureAwait(false);

        if (_listenerTask != null) {
            await _listenerTask.ConfigureAwait(false);
            _listenerTask = null;
        }

        if (_tcpListenerTask != null) {
            try { await _tcpListenerTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _tcpListenerTask = null;
        }

        if (_startupStatusTask != null) {
            try { await _startupStatusTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _startupStatusTask = null;
        }

        if (_modelFetchTask != null) {
            try { await _modelFetchTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _modelFetchTask = null;
        }

        _logger?.LogInformation("[AgentHubServer] 服务器已停止");
    }

    /// <summary>
    /// 热重载 Provider 配置 — 全量读取 settings.json + 重建 ProviderCatalog，原子替换。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task ReloadProvidersAsync(CancellationToken ct = default) {
        _logger?.LogInformation("[AgentHubServer] 开始热重载 Provider 配置");

        var fs = FileSystemFactory.Create();
        // 必须走合并 providers_llm/ 子文件的加载器：ConfigLoader.LoadSettingsJsonAsync 只读 settings.yml 本体，
        // ADR 0176 树状布局下 vendor 配置全在 providers_llm/{profile}/config.yml，读出来的 Vendor 永远是空的。
        var newSettings = await SettingsLoader.LoadUserSettingsFromDirAsync(
            fs, AppDataConstants.Paths.JccDirectory, ct).ConfigureAwait(false);
        newSettings ??= new SettingsJson();
        await RefreshManagedPolicyAsync(fs, ct).ConfigureAwait(false);

        var newRegistry = ProviderDefinitionRegistry.Create(
            new ModelConfigLoader(),
            fs);

        BuildCatalog(newSettings, newRegistry);

        // 热重载必须重新拉一次模型目录：凭据是 /login 写进 auth.yml 的，而目录里每个供应商的模型
        // 只有在拿到 key 之后才拉得到。只重建 catalog 不重拉，用户登录完仍然看不到任何模型。
        await FetchModelsAsync().ConfigureAwait(false);

        _logger?.LogInformation("[AgentHubServer] 热重载完成 — Providers: {Count}", _catalog.GetProviderNames().Count);
    }

    /// <summary>
    /// 应用热重载 — 用新的 SettingsJson 和 ProviderDefinitionRegistry 重建 ProviderCatalog，原子替换。
    /// 供测试注入特定配置验证热重载行为。
    /// </summary>
    /// <param name="newSettings">新的 SettingsJson。</param>
    /// <param name="newRegistry">新的 ProviderDefinitionRegistry。</param>
    internal void ApplyReload(SettingsJson newSettings, IProviderDefinitionRegistry newRegistry) {
        BuildCatalog(newSettings, newRegistry);
        _logger?.LogInformation("[AgentHubServer] 热重载完成 — Providers: {Count}", _catalog.GetProviderNames().Count);
    }

    /// <summary>刷新托管策略投影的 customHeadersHelper — managed-settings 变化后跟随热重载生效。</summary>
    private async Task RefreshManagedPolicyAsync(IFileSystem fs, CancellationToken ct) {
        var policySettings = await SettingsLoader.LoadPolicySettingsAsync(fs, ct, _logger).ConfigureAwait(false);
        _managedCustomHeadersHelper = ManagedPolicyResolver.ResolveManagedCustomHeadersHelper(policySettings);
    }

    /// <summary>单次上游请求前执行动态请求头 helper；失败/未启用降级为空。</summary>
    private async Task<IReadOnlyDictionary<string, string>?> ResolveManagedHeadersAsync(CancellationToken ct) {
        var helper = _managedCustomHeadersHelper;
        return helper is null
            ? null
            : await ManagedCustomHeaders.GetAsync(helper, _logger, ct).ConfigureAwait(false);
    }

    /// <summary>从 ProviderEntry 解析 API Key 及其来源 — 环境变量 > auth.json。
    /// 返回来源是为了在 Key 被上游拒绝时给出走得通的下一步：环境变量只能改环境变量，/login 写 auth.yml 会被覆盖。</summary>
    private static ResolvedApiKey ResolveApiKeyForEntry(ProviderEntry entry) {
        if (!string.IsNullOrEmpty(entry.ApiKeyEnvVar)) {
            var envKey = Environment.GetEnvironmentVariable(entry.ApiKeyEnvVar);
            if (!string.IsNullOrEmpty(envKey)) return new ResolvedApiKey(SecretString.From(envKey), entry.ApiKeyEnvVar);
        }

        var authKey = ConfigLoader.LoadStoredApiKeyAsync(entry.Name, FileSystemFactory.Create())
            .GetAwaiter().GetResult();  // style-allow: sync-block — 同步 HTTP 处理契约: Hub 同步处理器等待异步结果
        return new ResolvedApiKey(SecretString.From(authKey), null);
    }

    /// <summary>从 ProfileSettings + IProviderDefinition 解析 API Key — 环境变量 > auth.json。</summary>
    private static SecretString ResolveApiKey(ProfileSettings profile, IProviderDefinition? definition) {
        if (definition != null) {
            var envKey = definition.ResolveApiKeyFromEnv();
            if (!string.IsNullOrEmpty(envKey)) return SecretString.From(envKey);
        }

        if (!string.IsNullOrEmpty(profile.ApiKeyEnvVar)) {
            var envKey = Environment.GetEnvironmentVariable(profile.ApiKeyEnvVar);
            if (!string.IsNullOrEmpty(envKey)) return SecretString.From(envKey);
        }

        var authKey = ConfigLoader.LoadStoredApiKeyAsync(profile.Provider ?? string.Empty, FileSystemFactory.Create())
            .GetAwaiter().GetResult();  // style-allow: sync-block — 同步 HTTP 处理契约: Hub 同步处理器等待异步结果
        if (!string.IsNullOrEmpty(authKey)) return SecretString.From(authKey);

        return SecretString.Empty;
    }

    private async Task TcpListenAsync() {
        if (_tcpListener is null) return;
        while (!_cts.Token.IsCancellationRequested) {
            try {
                var tcpClient = await _tcpListener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                _ = HandleTcpClientAsync(tcpClient, _cts.Token);
            } catch (OperationCanceledException) {
                break;
            } catch (Exception ex) {
                _logger?.LogError(ex, "[AgentHubServer] TCP Accept 异常");
            }
        }
    }

    private async Task HandleTcpClientAsync(TcpClient tcpClient, CancellationToken cancellationToken) {
        using var client = tcpClient;
        try {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false));

            var agentIdLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(agentIdLine) || !_agentRegistry.IsRegistered(AgentId.From(agentIdLine))) {
                var errorMsg = new UTF8Encoding(false).GetBytes("ERROR: agent not found\n");
                await stream.WriteAsync(errorMsg, cancellationToken).ConfigureAwait(false);
                return;
            }

            var okMsg = new UTF8Encoding(false).GetBytes("OK\n");
            await stream.WriteAsync(okMsg, cancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("[AgentHubServer] TCP 连接: {AgentId}", agentIdLine);

            await foreach (var message in _agentRegistry.ReceiveAsync(AgentId.From(agentIdLine), cancellationToken).ConfigureAwait(false)) {
                var json = JsonSerializer.Serialize(message, HubServerJsonContext.Default.AgentMessageRequest);
                var jsonBytes = new UTF8Encoding(false).GetBytes(json);
                var lengthPrefix = BitConverter.GetBytes(jsonBytes.Length);
                if (BitConverter.IsLittleEndian) {
                    Array.Reverse(lengthPrefix);
                }
                await stream.WriteAsync(lengthPrefix, cancellationToken).ConfigureAwait(false);
                await stream.WriteAsync(jsonBytes, cancellationToken).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "[AgentHubServer] TCP 连接关闭");
        }
    }

    private async Task ListenAsync() {
        while (!_cts.Token.IsCancellationRequested) {
            try {
                var context = await _httpListener.GetContextAsync().ConfigureAwait(false);
                try {
                    await HandleRequestAsync(context, _cts.Token).ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger?.LogError(ex, "[AgentHubServer] HandleRequestAsync 异常");
                }
            } catch (HttpListenerException) when (_cts.Token.IsCancellationRequested) {
                break;
            } catch (Exception ex) {
                _logger?.LogError(ex, "[AgentHubServer] 处理请求失败");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var path = context.Request.Url?.AbsolutePath ?? "/";

        switch (path) {
            case "/health":
                await WriteJsonResponseAsync(context.Response, new HubHealthResponse {
                    Status = "ok",
                    Agents = _agentRegistry.Count,
                    Providers = _catalog.GetProviderNames().Count
                }).ConfigureAwait(false);
                break;

            case "/agents":
                await WriteJsonResponseAsync(context.Response, new HubAgentsResponse {
                    Agents = _agentRegistry.GetAll()
                }).ConfigureAwait(false);
                break;

            case "/v1/models":
                await HandleModelsAsync(context).ConfigureAwait(false);
                break;

            case "/config/default":
                await HandleConfigDefaultAsync(context).ConfigureAwait(false);
                break;

            case "/v1/chat/completions":
                await HandleChatCompletionsAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "/agent/register":
                await HandleAgentRegisterAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "/agent/unregister":
                await HandleAgentUnregisterAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "/agent/heartbeat":
                await HandleAgentHeartbeatAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "/agent/message":
                await HandleAgentMessageAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "/agent/route":
                await HandleAgentRouteAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            default:
                if (path.StartsWith("/agent/messages/", StringComparison.Ordinal)) {
                    await HandleAgentMessagesSseAsync(context, path, cancellationToken).ConfigureAwait(false);
                } else {
                    context.Response.StatusCode = 404;
                    await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Not found" }).ConfigureAwait(false);
                }
                break;
        }
    }
    /// <summary>异步释放服务器资源。</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        if (_running) {
            _cts.Cancel();
            _running = false;
            _httpListener.Stop();
            _tcpListener?.Stop();
        }

        if (_listenerTask != null) {
            try { await _listenerTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _listenerTask = null;
        }

        if (_tcpListenerTask != null) {
            try { await _tcpListenerTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _tcpListenerTask = null;
        }

        if (_startupStatusTask != null) {
            try { await _startupStatusTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _startupStatusTask = null;
        }

        if (_modelFetchTask != null) {
            try { await _modelFetchTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _modelFetchTask = null;
        }

        await _agentRegistry.CloseAllAsync(CancellationToken.None).ConfigureAwait(false);

        _cts.Dispose();
    }
}
