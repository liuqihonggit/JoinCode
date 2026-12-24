namespace Core.Agents.Coordinator;

/// <summary>
/// Agent MCP 服务器管理器 - 负责 Agent 级别的 MCP 服务器初始化和清理
/// </summary>
public sealed partial class AgentMcpServerManager : ServiceEntity, JoinCode.Abstractions.Interfaces.IAgentMcpServerManager {
    private readonly IRemoteClientManager _remoteClientManager;
    private readonly ILogger<AgentMcpServerManager>? _logger;
    private volatile ImmutableHamT<AgentId, List<ClientId>> _agentClients = ImmutableHamT<AgentId, List<ClientId>>.Empty;
    private readonly IMcpAuthConfigProvider? _authConfigProvider;
    private readonly IMcpClientFactory? _mcpClientFactory;

    /// <summary>
    /// 构造 Agent MCP 服务器管理器实例
    /// </summary>
    /// <param name="remoteClientManager">远程客户端管理器，负责 MCP 客户端的注册与工具同步</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="authConfigProvider">可选 MCP 认证配置提供者，用于按名称解析认证信息</param>
    /// <param name="mcpClientFactory">可选 MCP 客户端工厂，用于创建内联配置对应的客户端实例</param>
    public AgentMcpServerManager(
        IRemoteClientManager remoteClientManager,
        ILogger<AgentMcpServerManager>? logger = null,
        IMcpAuthConfigProvider? authConfigProvider = null,
        IMcpClientFactory? mcpClientFactory = null) {
        _remoteClientManager = remoteClientManager ?? throw new ArgumentNullException(nameof(remoteClientManager));
        _logger = logger;
        _authConfigProvider = authConfigProvider;
        _mcpClientFactory = mcpClientFactory;
    }

    /// <summary>
    /// 为指定 Agent 初始化 MCP 服务器集合 — 连接 Agent 自身声明的 MCP 服务器并继承父级客户端
    /// </summary>
    /// <param name="agentDefinition">Agent 定义，包含 MCP 服务器声明</param>
    /// <param name="parentClientIds">可选父级客户端 ID 列表；缺省时自动取当前所有已注册客户端</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始化结果，包含已连接服务器列表与同步得到的工具名称集合</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentMcpServerResult> InitializeAgentMcpServersAsync(
        JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition agentDefinition,
        IReadOnlyList<ClientId>? parentClientIds = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(agentDefinition);

        var effectiveParentClientIds = await ResolveParentClientIdsAsync(parentClientIds, cancellationToken).ConfigureAwait(false);

        var result = new JoinCode.Abstractions.Interfaces.AgentMcpServerResult {
            AgentId = AgentId.From(agentDefinition.DisplayId)
        };

        if (agentDefinition.McpServers is null or { Count: 0 }) {
            // 没有 agent-specific MCP，仍然记录 parent 继承
            if (effectiveParentClientIds is { Count: > 0 })
                SetAgentClients(AgentId.From(agentDefinition.DisplayId), [.. effectiveParentClientIds]);
            return result;
        }

        var (connectedServers, allToolNames, newlyCreatedClientIds) =
            await ConnectDeclaredServersAsync(agentDefinition, cancellationToken).ConfigureAwait(false);

        // 合并 parent + agent-specific clients
        var allClientIds = new List<ClientId>();
        if (effectiveParentClientIds is not null && effectiveParentClientIds.Count > 0) {
            allClientIds.AddRange(effectiveParentClientIds);
        }
        allClientIds.AddRange(newlyCreatedClientIds);

        if (allClientIds.Count > 0)
            SetAgentClients(AgentId.From(agentDefinition.DisplayId), allClientIds);

        result.ConnectedServers = connectedServers;
        result.ToolNames = allToolNames;
        return result;
    }

    private async Task<IReadOnlyList<ClientId>?> ResolveParentClientIdsAsync(IReadOnlyList<ClientId>? parentClientIds, CancellationToken cancellationToken) {
        if (parentClientIds is not null) return parentClientIds;
        try {
            var allClients = await _remoteClientManager.GetAllClientsAsync(cancellationToken).ConfigureAwait(false);
            return allClients.Keys.ToList();
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentMcpServerManager] 获取父级客户端列表失败");
            return [];
        }
    }

    private async Task<(
        List<JoinCode.Abstractions.Interfaces.McpConnectedServer> ConnectedServers,
        List<string> AllToolNames,
        List<ClientId> NewlyCreatedClientIds)> ConnectDeclaredServersAsync(
        JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition agentDefinition,
        CancellationToken cancellationToken) {
        var connectedServers = new List<JoinCode.Abstractions.Interfaces.McpConnectedServer>();
        var allToolNames = new List<string>();
        var newlyCreatedClientIds = new List<ClientId>();

        foreach (var spec in agentDefinition.McpServers ?? []) {
            try {
                var (clientId, isNewlyCreated) = await ConnectMcpServerAsync(spec, cancellationToken).ConfigureAwait(false);
                if (clientId is null) continue;

                newlyCreatedClientIds.Add(clientId);
                connectedServers.Add(new JoinCode.Abstractions.Interfaces.McpConnectedServer {
                    ServerName = spec.ServerNameRef ?? "unknown",
                    ClientId = clientId,
                    IsNewlyCreated = isNewlyCreated
                });

                var syncResult = await _remoteClientManager.SyncToolsAsync(clientId, cancellationToken).ConfigureAwait(false);
                if (syncResult.Success) {
                    allToolNames.AddRange(syncResult.ToolNames);
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "Agent '{DisplayId}' 的 MCP 服务器 '{ServerName}' 连接失败",
                    agentDefinition.DisplayId, spec.ServerNameRef);
            }
        }

        return (connectedServers, allToolNames, newlyCreatedClientIds);
    }

    /// <summary>
    /// 清理指定 Agent 的所有 MCP 客户端 — 从远程客户端管理器注销并释放资源
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task CleanupAgentMcpServersAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        if (!TryRemoveAgentClients(agentId, out var clientIds))
            return;

        foreach (var clientId in clientIds) {
            try {
                await _remoteClientManager.UnregisterClientAsync(clientId, cancellationToken).ConfigureAwait(false);
                _logger?.LogInformation("已清理 Agent '{AgentId}' 的 MCP 客户端: {ClientId}", agentId, clientId);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "清理 Agent '{AgentId}' 的 MCP 客户端 '{ClientId}' 失败", agentId, clientId);
            }
        }
    }

    private void SetAgentClients(AgentId key, List<ClientId> value) {
        var current = _agentClients;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _agentClients, updated, current) == current) return;
            current = _agentClients;
        }
    }

    private bool TryRemoveAgentClients(AgentId key, [NotNullWhen(true)] out List<ClientId>? value) {
        value = null;
        var current = _agentClients;
        while (current.ContainsKey(key)) {
            value = current[key];
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _agentClients, updated, current) == current) return true;
            current = _agentClients;
        }
        return false;
    }

    private async Task<(ClientId? ClientId, bool IsNewlyCreated)> ConnectMcpServerAsync(
        JoinCode.Abstractions.Prompts.ToolPrompts.AgentMcpServerSpec spec,
        CancellationToken cancellationToken) {
        if (spec.InlineConfig is not null)
            return await ConnectInlineServerAsync(spec.ServerNameRef ?? "inline", spec.InlineConfig, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(spec.ServerNameRef))
            return await ConnectReferencedServerAsync(spec.ServerNameRef, cancellationToken).ConfigureAwait(false);

        return (null, false);
    }

    private async Task<(ClientId ClientId, bool IsNewlyCreated)> ConnectInlineServerAsync(
        string name, JoinCode.Abstractions.Prompts.ToolPrompts.AgentMcpServerInlineConfig config,
        CancellationToken cancellationToken) {
        var transportType = McpClientTransportTypeExtensions.FromValue(config.TransportType)
            ?? (!string.IsNullOrEmpty(config.Command) ? McpClientTransportType.Stdio : McpClientTransportType.Http);

        var endpoint = transportType == McpClientTransportType.Stdio
            ? config.Command ?? string.Empty
            : config.Url ?? string.Empty;

        McpAuthConfig? authConfig = null;
        if (_authConfigProvider != null && !string.IsNullOrWhiteSpace(config.AuthName)
            && !_authConfigProvider.TryGetAuthConfig(config.AuthName, out authConfig)) {
            _logger?.LogWarning("Agent 内联 MCP 服务器 '{Name}' 引用的认证配置 '{AuthName}' 不存在",
                name, config.AuthName);
        }

        var connectionConfig = new McpServerConnectionConfig {
            Name = name,
            Endpoint = endpoint,
            TransportType = transportType,
            Environment = config.Env,
            Auth = authConfig
        };

        var clientId = ClientId.From($"agent-mcp-{name}-{Guid.NewGuid():N}");

        if (_mcpClientFactory is null)
            throw new InvalidOperationException("[MCP007] IMcpClientFactory 未注册，无法创建 MCP 客户端");

        var client = _mcpClientFactory.CreateClient(connectionConfig, enableFallback: true, logger: _logger);

        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        await _remoteClientManager.RegisterClientAsync(clientId, client, cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation("已连接 Agent 内联 MCP 服务器: {Name} (ClientId={ClientId}, Transport={Transport}, Auth={HasAuth})",
            name, clientId, transportType, authConfig != null);

        return (clientId, true);
    }

    private Task<(ClientId ClientId, bool IsNewlyCreated)> ConnectReferencedServerAsync(
        string serverName, CancellationToken cancellationToken) {
        var clientId = ClientId.From($"agent-ref-{serverName}");
        _logger?.LogInformation("Agent 引用全局 MCP 服务器: {ServerName} (ClientId={ClientId})",
            serverName, clientId);

        return Task.FromResult((clientId, false));
    }
}