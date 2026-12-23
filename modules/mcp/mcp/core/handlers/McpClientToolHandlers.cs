

namespace McpToolDispatch;

/// <summary>
/// MCP 客户端工具处理器 - 提供与远程 MCP 服务器交互的能力
/// </summary>
[McpToolDispatch(ToolCategory.McpClient)]
public partial class McpClientToolHandlers : ServiceEntity {
    private readonly ConcurrentDictionary<string, IMcpClient> _clients = new();
    private readonly ILogger<McpClientToolHandlers>? _logger;
    private readonly McpClientToolDeps _deps;
    private int _asyncDisposed;

    /// <summary>
    /// 初始化 MCP 客户端工具处理器，可选地从磁盘加载并异步恢复持久化的连接配置
    /// </summary>
    /// <param name="deps">MCP 客户端工具依赖项（可选，null 时使用默认空依赖）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="fileSystem">文件系统抽象（可选，传入则启用磁盘持久化）</param>
    public McpClientToolHandlers(McpClientToolDeps? deps = null, ILogger<McpClientToolHandlers>? logger = null, IFileSystem? fileSystem = null)
        : base(nameof(McpClientToolHandlers)) {
        _deps = deps ?? new McpClientToolDeps();
        _logger = logger;
        _persistenceFs = fileSystem;
        _stateFilePath = fileSystem is not null ? GetStateFilePath() : null;

        if (_persistenceFs is not null) {
            _restoreCts = new CancellationTokenSource();
            _restoreTask = LoadAndRestoreAsync();
        }
    }

    /// <summary>
    /// 加载持久化连接配置并异步恢复连接 — 构造函数 fire-and-forget 启动，GetClientAsync 通过 WaitForRestoreAsync 等待完成。
    /// </summary>
    private async Task LoadAndRestoreAsync() {
        var entries = await LoadStateAsync().ConfigureAwait(false);
        if (entries is null || entries.Count == 0) return;
        await RestoreConnectionsAsync(entries).ConfigureAwait(false);
    }

    /// <summary>
    /// 连接到 MCP 服务器
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpConnect, "Connect to MCP server", "mcp")]
    public async Task<ToolResult> McpConnectAsync(
        [McpToolParameter("Connection name for subsequent reference")] string connection_name,
        [McpToolParameter("Server endpoint (command or URL)")] string endpoint,
        [McpToolParameter("Transport type: stdio, sse, http", Required = false, DefaultValue = McpTransportTypeEnumConstants.Stdio)] string transport_type = McpTransportTypeEnumConstants.Stdio,
        [McpToolParameter("Whether to use OAuth authentication", Required = false, DefaultValue = "false")] bool use_oauth = false,
        [McpToolParameter("Authentication config name (from mcp_auth_*)", Required = false)] string? auth_name = null,
        CancellationToken cancellationToken = default) {
        if (ValidateConnectInputs(connection_name, endpoint) is { } inputError) return inputError;
        try {
            var (config, authError) = await BuildConnectConfigAsync(connection_name, endpoint, transport_type, use_oauth, auth_name, cancellationToken).ConfigureAwait(false);
            if (authError is not null) return authError;
            var client = CreateClientByTransport(config, transport_type);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!_clients.TryAdd(connection_name, client)) {
                await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionAlreadyExists, connection_name)).Build();
            }
            SaveConnectionEntry(connection_name, endpoint, transport_type, use_oauth, auth_name);
            if (_deps.ElicitationHandler is not null) client.SetElicitationHandler(_deps.ElicitationHandler);
            var syncWarning = await SyncRemoteToolsAsync(connection_name, client, cancellationToken).ConfigureAwait(false);
            var responseText = BuildConnectResponse(connection_name, client);
            if (syncWarning is not null) responseText = $"{responseText}{Environment.NewLine}{syncWarning}";
            if (!_isRestoring) {
                var persistWarning = await SaveStateAsync(cancellationToken).ConfigureAwait(false);
                if (persistWarning is not null) responseText = $"{responseText}{Environment.NewLine}警告：连接配置持久化失败：{persistWarning}";
            }
            return ToolResultBuilder.Success().WithText(responseText).Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError(ex, L.T(StringKey.ConnectMcpServerFailedLog), connection_name);
            _deps.TelemetryService.RecordError("mcp", ex, new Dictionary<string, string> {
                ["operation"] = "mcp_connect",
                ["connection"] = connection_name,
                ["transport"] = transport_type,
                ["endpoint"] = endpoint,
            });
            return ToolResultBuilder.Error().WithText($"Failed to connect to MCP server '{connection_name}': {ex.Message}").Build();
        }
    }

    private ToolResult? ValidateConnectInputs(string connectionName, string endpoint) {
        if (string.IsNullOrWhiteSpace(connectionName)) return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        if (string.IsNullOrWhiteSpace(endpoint)) return ToolResultBuilder.Error().WithText(L.T(StringKey.EndpointCannotBeEmpty)).Build();
        if (_deps.ServerStateManager?.IsDisabled(connectionName) == true)
            return ToolResultBuilder.Error().WithText($"MCP 服务器 '{connectionName}' 已被禁用，请先启用后再连接").Build();
        if (_clients.ContainsKey(connectionName)) return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionAlreadyExists, connectionName)).Build();
        return null;
    }

    private async Task<(McpServerConnectionConfig Config, ToolResult? Error)> BuildConnectConfigAsync(string connectionName, string endpoint, string transportType, bool useOAuth, string? authName, CancellationToken cancellationToken) {
        var config = BuildBaseConnectionConfig(connectionName, endpoint, transportType);
        if (!string.IsNullOrWhiteSpace(authName) && _deps.AuthToolHandlers != null) {
            if (!_deps.AuthToolHandlers.TryGetAuthConfig(authName, out var authConfig))
                return (config, ToolResultBuilder.Error().WithText(L.T(StringKey.AuthConfigNotFound, authName)).Build());
            return (WithAuth(config, authConfig), null);
        }
        if (useOAuth && _deps.OAuthService != null) {
            if (!_deps.OAuthService.IsAuthenticated && !await _deps.OAuthService.StartAuthorizationFlowAsync(cancellationToken).ConfigureAwait(false))
                return (config, ToolResultBuilder.Error().WithText(L.T(StringKey.OAuthAuthenticationFailed)).Build());
            var accessToken = await _deps.OAuthService.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(accessToken))
                return (config, ToolResultBuilder.Error().WithText(L.T(StringKey.CannotGetOAuthAccessToken)).Build());
            return (WithAuth(config, new McpAuthConfig { Type = McpAuthType.Bearer, BearerToken = accessToken }), null);
        }
        return (config, null);
    }

    private static McpServerConnectionConfig WithAuth(McpServerConnectionConfig config, McpAuthConfig auth) => new() {
        Name = config.Name, Endpoint = config.Endpoint, TransportType = config.TransportType, Auth = auth
    };

    private void SaveConnectionEntry(string connectionName, string endpoint, string transportType, bool useOAuth, string? authName) {
        var newEntry = new McpConnectionEntry {
            Name = connectionName, Endpoint = endpoint, TransportType = transportType, UseOAuth = useOAuth, AuthName = authName
        };
        while (true) {
            var current = _connectionConfigs;
            var updated = current.SetItem(connectionName, newEntry);
            if (Interlocked.CompareExchange(ref _connectionConfigs, updated, current) == current) break;
        }
    }

    private async Task<string?> SyncRemoteToolsAsync(string connectionName, IMcpClient client, CancellationToken cancellationToken) {
        if (_deps.ToolRegistry is null) return null;
        _deps.ToolRegistry.RegisterRemoteClient(connectionName, client);
        var syncResult = await _deps.ToolRegistry.SyncRemoteToolsAsync(connectionName, cancellationToken).ConfigureAwait(false);
        if (syncResult.Success) return null;
        _logger?.LogWarning("MCP 服务器 '{ConnectionName}' 连接成功但同步工具失败: {Error}", connectionName, syncResult.ErrorMessage);
        _deps.TelemetryService.RecordError("mcp", $"MCP 服务器 '{connectionName}' 连接成功但同步工具失败: {syncResult.ErrorMessage}", new Dictionary<string, string> {
            ["operation"] = "mcp_connect", ["connection"] = connectionName, ["phase"] = "sync_tools",
        });
        return $"警告：连接已建立，但同步工具失败：{syncResult.ErrorMessage}。可重试 mcp_connect 重新同步，或用 mcp_list_tools 检查。";
    }

    /// <summary>
    /// 断开 MCP 服务器连接
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpDisconnect, "Disconnect from MCP server", "mcp")]
    public async Task<ToolResult> McpDisconnectAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        try {
            if (!_clients.TryGetValue(connection_name, out var client)) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
            }

            await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            _clients.TryRemove(connection_name, out _);
            while (true) {
                var current = _connectionConfigs;
                var updated = current.Remove(connection_name);
                if (Interlocked.CompareExchange(ref _connectionConfigs, updated, current) == current) break;
            }

            if (_deps.ToolRegistry is not null) {
                await _deps.ToolRegistry.UnregisterRemoteClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
            }

            if (!_isRestoring) {
                var persistWarning = await SaveStateAsync(cancellationToken).ConfigureAwait(false);
                if (persistWarning is not null) {
                    return ToolResultBuilder.Success()
                        .WithText($"{L.T(StringKey.Disconnected, connection_name)}{Environment.NewLine}警告：连接配置持久化失败：{persistWarning}")
                        .Build();
                }
            }

            return ToolResultBuilder.Success()
                .WithText(L.T(StringKey.Disconnected, connection_name))
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError(ex, L.T(StringKey.DisconnectFailedLog), connection_name);
            _deps.TelemetryService.RecordError("mcp", ex, new Dictionary<string, string> {
                ["operation"] = "mcp_disconnect",
                ["connection"] = connection_name,
                ["phase"] = "disconnect",
            });
            return ToolExceptionDiagnosticHelper.BuildErrorResult("mcp_disconnect", ex, _logger, "connection_name", connection_name);
        }
    }

    /// <summary>
    /// 禁用指定 MCP 服务器（持久化到磁盘），并断开当前活动连接
    /// </summary>
    [McpTool("mcp_disable_server", "Disable an MCP server (persisted to disk)", "mcp")]
    public async Task<ToolResult> McpDisableServerAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (_deps.ServerStateManager == null) {
            return ToolResultBuilder.Error().WithText("MCP 服务器状态管理器未配置").Build();
        }

        bool disabled;
        try {
            disabled = await _deps.ServerStateManager.DisableAsync(connection_name, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "禁用 MCP 服务器 {ServerName} 失败", connection_name);
            _deps.TelemetryService.RecordError("mcp", ex, new Dictionary<string, string> {
                ["operation"] = "mcp_disable_server",
                ["connection"] = connection_name,
                ["phase"] = "persist_state",
            });
            return ToolResultBuilder.Error().WithText($"禁用 MCP 服务器 '{connection_name}' 失败: {ex.Message}").Build();
        }

        var disconnectError = await DisconnectDisabledServerAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (disconnectError is not null) return disconnectError;

        if (!_isRestoring) {
            var persistWarning = await SaveStateAsync(cancellationToken).ConfigureAwait(false);
            if (persistWarning is not null) {
                var baseMessage = disabled
                    ? $"MCP 服务器 '{connection_name}' 已禁用并断开连接"
                    : $"MCP 服务器 '{connection_name}' 已处于禁用状态";
                return ToolResultBuilder.Success()
                    .WithText($"{baseMessage}{Environment.NewLine}警告：连接配置持久化失败：{persistWarning}")
                    .Build();
            }
        }

        return disabled
            ? ToolResultBuilder.Success().WithText($"MCP 服务器 '{connection_name}' 已禁用并断开连接").Build()
            : ToolResultBuilder.Success().WithText($"MCP 服务器 '{connection_name}' 已处于禁用状态").Build();
    }

    /// <summary>
    /// 断开已禁用服务器的当前活动连接并注销远程工具；失败时返回错误结果，成功返回 null
    /// </summary>
    private async Task<ToolResult?> DisconnectDisabledServerAsync(string connection_name, CancellationToken cancellationToken) {
        try {
            if (_clients.TryGetValue(connection_name, out var client)) {
                await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                _clients.TryRemove(connection_name, out _);
                while (true) {
                    var current = _connectionConfigs;
                    var updated = current.Remove(connection_name);
                    if (Interlocked.CompareExchange(ref _connectionConfigs, updated, current) == current) break;
                }

                if (_deps.ToolRegistry is not null) {
                    await _deps.ToolRegistry.UnregisterRemoteClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
                }
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "禁用 MCP 服务器 {ServerName} 时断开连接失败", connection_name);
            _deps.TelemetryService.RecordError("mcp", ex, new Dictionary<string, string> {
                ["operation"] = "mcp_disable_server",
                ["connection"] = connection_name,
                ["phase"] = "disconnect",
            });
            // 禁用标记已落盘，但当前会话连接仍未断开；必须把部分失败明确返回给 AI，不能只写日志却报成功
            return ToolResultBuilder.Error()
                .WithText($"MCP 服务器 '{connection_name}' 已标记为禁用，但断开当前连接失败: {ex.Message}。当前会话可能仍保持连接，请重试 mcp_disable_server 或重启 jcc。")
                .Build();
        }
        return null;
    }

    /// <summary>
    /// 启用指定 MCP 服务器（持久化到磁盘），启用后可使用 mcp_connect 重新连接
    /// </summary>
    [McpTool("mcp_enable_server", "Enable an MCP server (persisted to disk)", "mcp")]
    public async Task<ToolResult> McpEnableServerAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (_deps.ServerStateManager == null) {
            return ToolResultBuilder.Error().WithText("MCP 服务器状态管理器未配置").Build();
        }

        bool enabled;
        try {
            enabled = await _deps.ServerStateManager.EnableAsync(connection_name, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "启用 MCP 服务器 {ServerName} 失败", connection_name);
            _deps.TelemetryService.RecordError("mcp", ex, new Dictionary<string, string> {
                ["operation"] = "mcp_enable_server",
                ["connection"] = connection_name,
                ["phase"] = "persist_state",
            });
            return ToolResultBuilder.Error().WithText($"启用 MCP 服务器 '{connection_name}' 失败: {ex.Message}").Build();
        }

        return enabled
            ? ToolResultBuilder.Success().WithText($"MCP 服务器 '{connection_name}' 已启用，可使用 mcp_connect 重新连接").Build()
            : ToolResultBuilder.Success().WithText($"MCP 服务器 '{connection_name}' 已处于启用状态").Build();
    }

    /// <summary>
    /// 列出 MCP 服务器上的工具
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpListTools, "List tools on MCP server", "mcp")]
    public async Task<ToolResult> McpListToolsAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        var client = await GetClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (client == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
        }

        return await ToolResultBuilder.SafeExecuteAsync(async () => {
            var result = await client.ListToolsAsync(cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ListToolsFailed, result.ErrorMessage)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.McpServerToolsList, result.GetData().Count));
            response.AppendLine();

            for (var i = 0; i < result.GetData().Count; i++) {
                var tool = result.GetData()[i];
                response.AppendLine($"{i + 1}. {tool.Name}");
                if (!string.IsNullOrEmpty(tool.Description)) {
                    response.AppendLine($"   {L.T(StringKey.LabelDescription, tool.Description)}");
                }
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, _logger, L.T(StringKey.ListToolsFailedLog)).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 MCP 服务器上的工具
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpCallTool, "Call a tool on MCP server", "mcp")]
    public async Task<ToolResult> McpCallToolAsync(
        [McpToolParameter("Connection name")] string connection_name,
        [McpToolParameter("Tool name")] string tool_name,
        [McpToolParameter("Tool arguments (JSON object)", Required = false)] string? arguments_json = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        if (string.IsNullOrWhiteSpace(tool_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ToolNameCannotBeEmpty)).Build();
        }

        var client = await GetClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (client == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
        }

        return await ToolResultBuilder.SafeExecuteAsync(async () => {
            var (arguments, argumentError) = ParseToolArguments(arguments_json, connection_name, tool_name);
            if (argumentError is not null) return argumentError;

            var result = await client.CallToolAsync(tool_name, arguments, cancellationToken).ConfigureAwait(false);

            var builder = result.IsError ? ToolResultBuilder.Error() : ToolResultBuilder.Success();

            if (result.IsError) {
                builder.WithText(L.T(StringKey.ToolCallError));
                var errorText = result.Content.FirstOrDefault(c => c.Type == ToolContentType.Text)?.Text ?? "未知错误";
                _deps.TelemetryService.RecordError("mcp", $"MCP 工具调用失败: {connection_name}/{tool_name}: {errorText}", new Dictionary<string, string> {
                    ["operation"] = "mcp_call_tool",
                    ["connection"] = connection_name,
                    ["tool"] = tool_name,
                    ["phase"] = "tool_result",
                });
            } else {
                builder.WithText(L.T(StringKey.ToolCallSuccess));
            }

            var textContents = new List<string>();
            foreach (var content in result.Content) {
                if (content.Type == ToolContentType.Image && !string.IsNullOrEmpty(content.Data) && !string.IsNullOrEmpty(content.MimeType)) {
                    var imageData = await MaybeResizeImageAsync(content.Data, content.MimeType).ConfigureAwait(false);
                    builder.WithImage(imageData.base64, imageData.mediaType);
                } else if (content.Type == ToolContentType.Resource && !string.IsNullOrEmpty(content.Data) && !string.IsNullOrEmpty(content.MimeType)) {
                    var binaryText = await PersistBlobToTextBlockAsync(content.Data, content.MimeType, connection_name).ConfigureAwait(false);
                    textContents.Add(binaryText);
                } else if (!string.IsNullOrEmpty(content.Text)) {
                    textContents.Add(content.Text);
                }
            }

            if (textContents.Count > 0) {
                var wrappedResult = XmlTag.Wrap("mcp_result", $"\n{string.Join(Environment.NewLine, textContents)}\n",
                    ("connection", connection_name),
                    ("tool", tool_name),
                    ("is_error", result.IsError ? "true" : "false"));
                builder.WithText(wrappedResult);
            }

            return builder.Build();
        }, _logger, L.T(StringKey.CallToolFailedLog)).ConfigureAwait(false);
    }

    private (Dictionary<string, JsonElement>? Arguments, ToolResult? ErrorResult) ParseToolArguments(string? argumentsJson, string connectionName, string toolName) {
        Dictionary<string, JsonElement>? arguments = null;
        if (!string.IsNullOrEmpty(argumentsJson)) {
            arguments = LlmJsonHelper.Deserialize(argumentsJson, McpToolDispatchJsonContext.Default.DictionaryStringJsonElement, out var repairHint, _logger);
            if (arguments is null) {
                var detail = string.IsNullOrEmpty(repairHint) ? string.Empty : $"（{repairHint}）";
                var argumentError = $"tool 参数必须是合法 JSON 对象{detail}";
                _deps.TelemetryService.RecordError("mcp", argumentError, new Dictionary<string, string> {
                    ["operation"] = "mcp_call_tool",
                    ["connection"] = connectionName,
                    ["tool"] = toolName,
                    ["phase"] = "parse_arguments",
                });
                return (null, ToolResultBuilder.Error().WithText(argumentError).Build());
            }
            if (!string.IsNullOrEmpty(repairHint))
                _logger?.LogInformation("[McpClient] tool 参数 JSON 已修复: {RepairHint}", repairHint);
        }

        return (arguments, null);
    }

    /// <summary>
    /// 列出 MCP 服务器上的资源
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpListResources, "List resources on MCP server", "mcp")]
    public async Task<ToolResult> McpListResourcesAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        var client = await GetClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (client == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
        }

        return await ToolResultBuilder.SafeExecuteAsync(async () => {
            var result = await client.ListResourcesAsync(cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ListResourcesFailed, result.ErrorMessage)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.McpServerResourcesList, result.GetData().Count));
            response.AppendLine();

            for (var i = 0; i < result.GetData().Count; i++) {
                var resource = result.GetData()[i];
                response.AppendLine($"{i + 1}. {resource.Name}");
                response.AppendLine($"   {L.T(StringKey.LabelUri, resource.Uri)}");
                if (!string.IsNullOrEmpty(resource.Description)) {
                    response.AppendLine($"   {L.T(StringKey.LabelDescription, resource.Description)}");
                }
                if (!string.IsNullOrEmpty(resource.MimeType)) {
                    response.AppendLine($"   {L.T(StringKey.LabelMimeType, resource.MimeType)}");
                }
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, _logger, L.T(StringKey.ListResourcesFailedLog)).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取 MCP 服务器上的资源
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpReadResource, "Read a resource from MCP server", "mcp")]
    public async Task<ToolResult> McpReadResourceAsync(
        [McpToolParameter("Connection name")] string connection_name,
        [McpToolParameter("Resource URI")] string resource_uri,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        if (string.IsNullOrWhiteSpace(resource_uri)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ResourceUriCannotBeEmpty)).Build();
        }

        var client = await GetClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (client == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
        }

        return await ToolResultBuilder.SafeExecuteAsync(async () => {
            var result = await client.ReadResourceAsync(resource_uri, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ReadResourceFailed, result.ErrorMessage)).Build();
            }

            if (result.Data == null) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ResourceContentEmpty)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.LabelResource, result.Data.Uri));
            if (!string.IsNullOrEmpty(result.Data.MimeType)) {
                response.AppendLine(L.T(StringKey.LabelMimeType, result.Data.MimeType));
            }
            response.AppendLine();

            var resourceOpening = $"<mcp_resource uri=\"{XmlTag.EscapeAttribute(result.Data.Uri)}\" mime_type=\"{XmlTag.EscapeAttribute(result.Data.MimeType ?? string.Empty)}\">";

            if (!string.IsNullOrEmpty(result.Data.Text)) {
                response.AppendLine(resourceOpening);
                response.AppendLine(result.Data.Text);
                response.AppendLine("</mcp_resource>");
            } else if (!string.IsNullOrEmpty(result.Data.Blob)) {
                var mimeType = result.Data.MimeType;
                if (McpBinaryHelper.IsImageMimeType(mimeType)) {
                    response.AppendLine(resourceOpening);
                    response.AppendLine($"[Image content: {mimeType}]");
                    response.AppendLine("</mcp_resource>");
                    var builder = ToolResultBuilder.Success();
                    builder.WithText(response.ToString());
                    var imageData = await MaybeResizeImageAsync(result.Data.Blob ?? string.Empty, mimeType ?? "image/png").ConfigureAwait(false);
                    builder.WithImage(imageData.base64, imageData.mediaType);
                    return builder.Build();
                } else {
                    var binaryText = await PersistBlobToTextBlockAsync(result.Data.Blob ?? string.Empty, mimeType, connection_name).ConfigureAwait(false);
                    response.AppendLine(resourceOpening);
                    response.AppendLine(binaryText);
                    response.AppendLine("</mcp_resource>");
                }
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, _logger, L.T(StringKey.ReadResourceFailedLog)).ConfigureAwait(false);
    }

    /// <summary>
    /// 列出 MCP 服务器上的提示模板
    /// </summary>
    [McpTool(McpToolNameEnumConstants.McpListPrompts, "List prompt templates on MCP server", "mcp")]
    public async Task<ToolResult> McpListPromptsAsync(
        [McpToolParameter("Connection name")] string connection_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(connection_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNameCannotBeEmpty)).Build();
        }

        var client = await GetClientAsync(connection_name, cancellationToken).ConfigureAwait(false);
        if (client == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ConnectionNotFound, connection_name)).Build();
        }

        return await ToolResultBuilder.SafeExecuteAsync(async () => {
            var result = await client.ListPromptsAsync(cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                return ToolResultBuilder.Error().WithText(L.T(StringKey.ListPromptsFailed, result.ErrorMessage)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.McpServerPromptsList, result.GetData().Count));
            response.AppendLine();

            for (var i = 0; i < result.GetData().Count; i++) {
                var prompt = result.GetData()[i];
                response.AppendLine($"{i + 1}. {prompt.Name}");
                if (!string.IsNullOrEmpty(prompt.Description)) {
                    response.AppendLine($"   {L.T(StringKey.LabelDescription, prompt.Description)}");
                }
                if (prompt.Arguments?.Count > 0) {
                    response.AppendLine($"   {L.T(StringKey.LabelArguments, string.Join(", ", prompt.Arguments.Select(a => a.Name)))}");
                }
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, _logger, L.T(StringKey.ListPromptsFailedLog)).ConfigureAwait(false);
    }

    private async Task<IMcpClient?> GetClientAsync(string connectionName, CancellationToken cancellationToken) {
        await WaitForRestoreAsync().ConfigureAwait(false);
        _clients.TryGetValue(connectionName, out var client);
        return client;
    }

    /// <summary>
    /// 构造基础连接配置 — 展开 endpoint 环境变量 + 解析传输类型(纯计算,无副作用)
    /// </summary>
    internal static McpServerConnectionConfig BuildBaseConnectionConfig(string connectionName, string endpoint, string transportType) {
        var expandedEndpoint = endpoint.Contains('$') ? McpEnvExpander.ExpandEndpoint(endpoint) : endpoint;
        return new McpServerConnectionConfig {
            Name = connectionName,
            Endpoint = expandedEndpoint,
            TransportType = ParseTransportType(transportType)
        };
    }

    /// <summary>
    /// 按传输类型分派客户端工厂 — Stdio 直接构造,其余走 ClientFactory 或按类型实例化
    /// </summary>
    internal IMcpClient CreateClientByTransport(McpServerConnectionConfig config, string transportType) {
        if (config.TransportType == McpClientTransportType.Stdio) {
            return new McpStdioClient(config, logger: _logger);
        }
        if (_deps.ClientFactory is not null) {
            return _deps.ClientFactory.CreateClient(config, enableFallback: true, logger: _logger);
        }
        return config.TransportType switch {
            McpClientTransportType.Http => new McpHttpClient(config, logger: _logger),
            McpClientTransportType.WebSocket => new McpWebSocketClient(config, logger: _logger),
            _ => throw new NotSupportedException(L.T(StringKey.UnsupportedTransportType, transportType))
        };
    }

    /// <summary>
    /// 构造连接成功响应文本 — 拼接服务器信息与能力声明(纯计算,无副作用)
    /// </summary>
    internal static string BuildConnectResponse(string connectionName, IMcpClient client) {
        var response = new System.Text.StringBuilder();
        response.AppendLine(L.T(StringKey.ConnectedToMcpServer, connectionName));
        response.AppendLine(L.T(StringKey.LabelServer, client.ServerInfo?.Name ?? "Unknown"));
        response.AppendLine(L.T(StringKey.LabelVersion, client.ServerInfo?.Version ?? "Unknown"));

        if (client.ServerCapabilities?.Tools != null) {
            response.AppendLine(L.T(StringKey.SupportsTools));
        }

        if (client.ServerCapabilities?.Resources != null) {
            response.AppendLine(L.T(StringKey.SupportsResources));
        }

        if (client.ServerCapabilities?.Prompts != null) {
            response.AppendLine(L.T(StringKey.SupportsPrompts));
        }

        return response.ToString();
    }

    private static McpClientTransportType ParseTransportType(string transportType) {
        return transportType.ToLowerInvariant() switch {
            McpTransportTypeEnumConstants.Stdio => McpClientTransportType.Stdio,
            McpTransportTypeEnumConstants.Http => McpClientTransportType.Http,
            McpTransportTypeEnumConstants.WebSocket => McpClientTransportType.WebSocket,
            _ => throw new ArgumentException(L.T(StringKey.UnsupportedTransportType, transportType))
        };
    }

    /// <summary>
    /// 异步释放所有 MCP 客户端连接和恢复任务资源
    /// </summary>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _asyncDisposed, 1) != 0) return;

        _restoreCts?.Cancel();
        if (_restoreTask is not null) {
            try { await _restoreTask.ConfigureAwait(false); } catch (Exception ex) when (ex is not OperationCanceledException) { _logger?.LogWarning(ex, "等待 MCP 连接恢复任务结束时异常"); }
        }

        var tasks = _clients.Values.Select(client => client.DisposeAsync().AsTask());
        await Task.WhenAll(tasks).ConfigureAwait(false);
        _clients.Clear();
        Dispose();
    }

    /// <summary>释放资源 — 在未异步释放时释放客户端锁。</summary>
    public override void Dispose() {
        if (_asyncDisposed == 1) return;
        base.Dispose();
    }

    /// <summary>
    /// 将 base64 编码的二进制内容持久化到磁盘 — 对齐 TS persistBlobToTextBlock
    /// 图片走 base64 内联路径，非图片二进制走写盘路径
    /// </summary>
    private async Task<string> PersistBlobToTextBlockAsync(string base64Data, string? mimeType, string serverName) {
        try {
            var bytes = Convert.FromBase64String(base64Data);
            var sourceDescription = $"[MCP:{serverName}] ";

            if (_deps.OutputStorage is not null) {
                var persistId = McpBinaryHelper.GeneratePersistId(serverName);
                var result = await _deps.OutputStorage.PersistBinaryContent(bytes, mimeType, persistId).ConfigureAwait(false);
                if (result is not null) {
                    return McpBinaryHelper.GetBinaryBlobSavedMessage(result.Filepath, mimeType, result.Size, sourceDescription);
                }
            }

            // 回退：无持久化服务时输出 base64 长度信息
            return $"{sourceDescription}Binary content ({mimeType ?? "unknown type"}, {bytes.Length} bytes) - persistence service not available";
        } catch (FormatException ex) {
            _logger?.LogWarning(ex, "Failed to decode base64 binary content from MCP server {Server}", serverName);
            return $"[Binary content from {serverName}] Failed to decode: {ex.Message}";
        }
    }

    /// <summary>
    /// 对图片进行降采样 — 对齐 TS maybeResizeAndDownsampleImageBuffer
    /// 当图片超过大小限制时自动压缩/缩放
    /// </summary>
    private async Task<(string base64, string mediaType)> MaybeResizeImageAsync(string base64Data, string mimeType) {
        if (_deps.ImageResizer is null) {
            return (base64Data, mimeType);
        }

        try {
            var bytes = Convert.FromBase64String(base64Data);
            var extension = GetExtensionFromMimeType(mimeType);

            var result = await _deps.ImageResizer.ResizeAsync(bytes, bytes.Length, extension).ConfigureAwait(false);

            var resizedBase64 = Convert.ToBase64String(result.Buffer);
            return (resizedBase64, result.MediaType);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "Failed to resize MCP image, using original");
            return (base64Data, mimeType);
        }
    }

    private void RecordToolResultErrorTelemetry(
        string operation,
        ToolResult result,
        string? connectionName = null,
        string? toolName = null) {
        if (!result.IsError) {
            return;
        }

        var message = result.Content.FirstOrDefault(c => c.Type == ToolContentType.Text)?.Text ?? "未知错误";
        var tags = new Dictionary<string, string> {
            ["operation"] = operation,
            ["phase"] = "result",
        };
        if (!string.IsNullOrEmpty(connectionName)) {
            tags["connection"] = connectionName;
        }
        if (!string.IsNullOrEmpty(toolName)) {
            tags["tool"] = toolName;
        }

        _deps.TelemetryService.RecordError("mcp", message, tags);
    }

    private static string GetExtensionFromMimeType(string mimeType) {
        // 委托单数据源 MimeExtensionCatalog，未命中回退 png（图片场景默认）
        if (MimeExtensionCatalog.TryGetExtension(mimeType, out var ext))
            return ext;
        return "png";
    }
}