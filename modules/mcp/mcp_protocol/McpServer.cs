namespace McpProtocol;

/// <summary>
/// MCP 协议服务端核心 — 处理 JSON-RPC 请求分发,管理资源/提示处理器,
/// 支持 stdio 行协议与 LSP 风格 Content-Length 框架协议两种传输形态。
/// </summary>
public class McpServer {
    private ImmutableHamT<string, IResourceHandler> _resources = ImmutableHamT<string, IResourceHandler>.Empty;
    private ImmutableHamT<string, IPromptHandler> _prompts = ImmutableHamT<string, IPromptHandler>.Empty;
    private readonly string _serverName;
    private readonly string _serverVersion;
    private readonly string? _instructions;
    private readonly TextReader? _inputReader;
    private readonly TextWriter? _outputWriter;
    private string _logLevel = "info";

    /// <summary>服务端通知接收事件 — 当客户端发送通知(无 Id 请求)时触发</summary>
    public event EventHandler<McpServerNotificationEventArgs>? NotificationReceived;

    /// <summary>
    /// 创建 MCP 服务端实例
    /// </summary>
    /// <param name="serverName">服务端名称,默认 "McpServer"</param>
    /// <param name="serverVersion">服务端版本,默认 "1.0.0"</param>
    /// <param name="instructions">服务端说明,作为 initialize 响应返回给客户端</param>
    public McpServer(string serverName = "McpServer", string? serverVersion = null, string? instructions = null) {
        _serverName = serverName;
        _serverVersion = serverVersion ?? "1.0.0";
        _instructions = instructions;
    }

    internal McpServer(string serverName, string? serverVersion, string? instructions, TextReader inputReader, TextWriter outputWriter)
        : this(serverName, serverVersion, instructions) {
        _inputReader = inputReader;
        _outputWriter = outputWriter;
    }

    /// <summary>
    /// 注册资源处理器 — 以资源 Uri 为键登记,后续 resources/read 请求按 Uri 派发
    /// </summary>
    /// <param name="handler">资源处理器实例</param>
    public void RegisterResourceHandler(IResourceHandler handler) {
        ArgumentNullException.ThrowIfNull(handler);
        while (true) {
            var current = _resources;
            var updated = current.SetItem(handler.Uri, handler);
            if (Interlocked.CompareExchange(ref _resources, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 注册提示处理器 — 以提示 Name 为键登记,后续 prompts/get 请求按 Name 派发
    /// </summary>
    /// <param name="handler">提示处理器实例</param>
    public void RegisterPromptHandler(IPromptHandler handler) {
        ArgumentNullException.ThrowIfNull(handler);
        while (true) {
            var current = _prompts;
            var updated = current.SetItem(handler.Name, handler);
            if (Interlocked.CompareExchange(ref _prompts, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 运行服务端主循环 — 从输入流逐行读取 JSON-RPC 消息,处理后写入输出流。
    /// 支持 stdio 行协议(直接 JSON)与 LSP 风格 Content-Length 框架协议两种形态。
    /// </summary>
    /// <param name="cancellationToken">取消令牌,触发后退出主循环</param>
    /// <returns>表示异步运行操作的任务</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default) {
        // Console 标准流生命周期 = 进程，不应释放（Dispose 会连带关闭底层 Console 流）。
        // reader/writer 仅作包装，故不用 using var。详见 ADR-0093 规则1例外。
        var reader = _inputReader ?? new StreamReader(Console.OpenStandardInput());
        // leave-open: Console 标准流不应释放(Dispose 会关闭底层 Console 流),详见 ADR-0093
        var writer = _outputWriter ?? new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };

        while (!cancellationToken.IsCancellationRequested) {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null) {
                break;
            }
            if (string.IsNullOrEmpty(line)) {
                await Task.Delay(FeatureFlagCatalog.GetTimeSpan("McpServer.DelayMs"), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var trimmedLine = line.TrimStart();

            if (trimmedLine.StartsWith("{")) {
                var response = await ProcessMessageAsync(trimmedLine, cancellationToken).ConfigureAwait(false);
                if (response != null) {
                    var responseJson = McpJsonSerializer.Serialize(response);
                    await writer.WriteLineAsync(responseJson).ConfigureAwait(false);
                    await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                continue;
            }

            if (!line.StartsWith(JsonRpc.ContentLengthPrefix)) continue;

            var contentLength = int.Parse(line.AsSpan(JsonRpc.ContentLengthPrefix.Length).Trim());
            await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);

            var buffer = System.Buffers.ArrayPool<char>.Shared.Rent(contentLength);
            try {
                var read = await reader.ReadAsync(buffer, 0, contentLength).ConfigureAwait(false);
                var json = new string(buffer, 0, read);

                var responseLsp = await ProcessMessageAsync(json, cancellationToken).ConfigureAwait(false);
                if (responseLsp != null) {
                    var responseJson = McpJsonSerializer.Serialize(responseLsp);
                    var responseBytes = System.Text.Encoding.UTF8.GetBytes(responseJson);
                    await writer.WriteLineAsync($"Content-Length: {responseBytes.Length}").ConfigureAwait(false);
                    await writer.WriteLineAsync().ConfigureAwait(false);
                    await writer.WriteAsync(responseJson).ConfigureAwait(false);
                    await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            } finally {
                System.Buffers.ArrayPool<char>.Shared.Return(buffer);
            }
        }
    }

    internal async Task<JsonRpcResponse?> ProcessMessageAsync(string json, CancellationToken cancellationToken) {
        JsonRpcRequest? request = null;
        try {
            request = McpJsonSerializer.DeserializeJsonRpcRequest(json);
            if (request == null) return null;

            if (request.Id.IsNull) {
                HandleNotification(request.Method, request.Params, cancellationToken);
                return null;
            }

            var response = new JsonRpcResponse { Id = request.Id };

            var method = McpMethodExtensions.FromValue(request.Method);
            switch (method) {
                case McpMethod.Initialize:
                response = response with { Result = JsonSerializer.SerializeToElement(HandleInitialize(), McpJsonContext.Default.InitializeResult) };
                break;

                case McpMethod.Ping:
                response = response with { Result = JsonSerializer.SerializeToElement(HandlePing(), McpJsonContext.Default.PingResult) };
                break;

                case McpMethod.ToolsList: {
                    var result = await HandleListToolsAsync().ConfigureAwait(false);
                    response = response with { Result = JsonSerializer.SerializeToElement(result, McpJsonContext.Default.ListToolsResult) };
                }
                break;

                case McpMethod.ToolsCall: {
                    var result = await HandleCallToolAsync(request.Params, cancellationToken).ConfigureAwait(false);
                    response = response with { Result = JsonSerializer.SerializeToElement(result, McpJsonContext.Default.CallToolResult) };
                }
                break;

                case McpMethod.ResourcesList:
                response = response with { Result = JsonSerializer.SerializeToElement(HandleListResources(), McpJsonContext.Default.McpResourcesListResponse) };
                break;

                case McpMethod.ResourcesRead: {
                    var result = await HandleReadResourceAsync(request.Params, cancellationToken).ConfigureAwait(false);
                    response = response with { Result = JsonSerializer.SerializeToElement(result, McpJsonContext.Default.McpResourceReadResponse) };
                }
                break;

                case McpMethod.PromptsList:
                response = response with { Result = JsonSerializer.SerializeToElement(HandleListPrompts(), McpJsonContext.Default.McpPromptsListResponse) };
                break;

                case McpMethod.PromptsGet: {
                    var result = await HandleGetPromptAsync(request.Params, cancellationToken).ConfigureAwait(false);
                    response = response with { Result = JsonSerializer.SerializeToElement(result, McpJsonContext.Default.McpPromptGetResponse) };
                }
                break;

                case McpMethod.LoggingSetLevel:
                response = response with { Result = JsonSerializer.SerializeToElement(HandleSetLogLevel(request.Params), McpJsonContext.Default.PingResult) };
                break;

                default:
                response = response with { Error = new JsonRpcError {
                    Code = McpProtocol.Contracts.ErrorCodes.MethodNotFound,
                    Message = $"Method not found: {request.Method}"
                } };
                break;
            }

            return response;
        } catch (Exception ex) {
            return new JsonRpcResponse {
                Id = request?.Id ?? JsonRpcId.Null,
                Error = new JsonRpcError {
                    Code = McpProtocol.Contracts.ErrorCodes.InternalError,
                    Message = $"Internal error: {ex.Message}"
                }
            };
        }
    }

    private void HandleNotification(string method, JsonElement? Params, CancellationToken cancellationToken) {
        NotificationReceived?.Invoke(this, new McpServerNotificationEventArgs {
            Method = method,
            Params = Params
        });

        var notificationMethod = McpMethodExtensions.FromValue(method);
        switch (notificationMethod) {
            case McpMethod.Initialized:
            break;

            case McpMethod.NotificationCancelled:
            break;

            case McpMethod.NotificationResourcesUpdated:
            break;

            case McpMethod.NotificationResourcesListChanged:
            break;

            case McpMethod.NotificationToolsListChanged:
            break;

            case McpMethod.NotificationPromptsListChanged:
            break;

            case McpMethod.NotificationMessage:
            break;

            default:
            break;
        }
    }

    private InitializeResult HandleInitialize() {
        return new InitializeResult {
            ProtocolVersion = McpProtocolVersion.Current,
            Capabilities = new ServerCapabilities {
                Tools = new ToolsCapability { ListChanged = false },
                Resources = _resources.Count > 0
                    ? new ResourcesCapability { Subscribe = false, ListChanged = false }
                    : null,
                Prompts = _prompts.Count > 0
                    ? new PromptsCapability { ListChanged = false }
                    : null,
                Logging = new LoggingCapability { Level = _logLevel }
            },
            ServerInfo = new Implementation {
                Name = _serverName,
                Version = _serverVersion
            },
            Instructions = _instructions
        };
    }

    private static PingResult HandlePing() {
        return new PingResult();
    }

    /// <summary>
    /// 处理 tools/list 请求 — 子类可 override 接入 IMcpToolRegistry 暴露真实工具
    /// </summary>
    protected virtual Task<ListToolsResult> HandleListToolsAsync() {
        return Task.FromResult(new ListToolsResult { Tools = [] });
    }

    /// <summary>
    /// 处理 tools/call 请求 — 子类可 override 接入 IMcpToolRegistry 执行真实工具
    /// </summary>
    protected virtual Task<CallToolResult> HandleCallToolAsync(JsonElement? paramsObj, CancellationToken cancellationToken) {
        var name = paramsObj != null
            ? McpJsonSerializer.DeserializeCallToolRequestParams(paramsObj.Value.GetRawText())?.Name ?? "<unknown>"
            : "<unknown>";
        return Task.FromResult(new CallToolResult {
            Content = [new McpToolContent { Text = $"Tool not found: {name}" }],
            IsError = true
        });
    }

    private McpResourcesListResponse HandleListResources() {
        var resources = _resources.Values.Select(h => new McpResource {
            Uri = h.Uri,
            Name = h.Name,
            Description = h.Description,
            MimeType = h.MimeType
        }).ToList();

        return new McpResourcesListResponse { Resources = resources };
    }

    private async Task<McpResourceReadResponse> HandleReadResourceAsync(JsonElement? paramsObj, CancellationToken cancellationToken) {
        if (paramsObj == null)
            return new McpResourceReadResponse();

        var readParams = McpJsonSerializer.DeserializeMcpResourceReadRequestParams(paramsObj.Value.GetRawText());

        if (readParams == null || string.IsNullOrEmpty(readParams.Uri))
            return new McpResourceReadResponse();

        if (!_resources.TryGetValue(readParams.Uri, out var handler))
            return new McpResourceReadResponse();

        try {
            var content = await handler.ReadAsync(cancellationToken).ConfigureAwait(false);
            return new McpResourceReadResponse { Contents = [content] };
        } catch {
            return new McpResourceReadResponse();
        }
    }

    private McpPromptsListResponse HandleListPrompts() {
        var prompts = _prompts.Values.Select(h => new McpPrompt {
            Name = h.Name,
            Description = h.Description,
            Arguments = h.Arguments ?? []
        }).ToList();

        return new McpPromptsListResponse { Prompts = prompts };
    }

    private async Task<McpPromptGetResponse> HandleGetPromptAsync(JsonElement? paramsObj, CancellationToken cancellationToken) {
        if (paramsObj == null)
            return new McpPromptGetResponse();

        var getParams = McpJsonSerializer.DeserializeMcpPromptGetRequestParams(paramsObj.Value.GetRawText());

        if (getParams == null || string.IsNullOrEmpty(getParams.Name))
            return new McpPromptGetResponse();

        if (!_prompts.TryGetValue(getParams.Name, out var handler))
            return new McpPromptGetResponse();

        try {
            var message = await handler.GetAsync(getParams.Arguments, cancellationToken).ConfigureAwait(false);
            return new McpPromptGetResponse {
                Description = message.Description,
                Messages = message.Messages
            };
        } catch {
            return new McpPromptGetResponse();
        }
    }

    private PingResult HandleSetLogLevel(JsonElement? paramsObj) {
        if (paramsObj is JsonElement element) {
            var setLevelParams = McpJsonSerializer.DeserializeLoggingSetLevelRequestParams(element.GetRawText());
            if (setLevelParams != null) {
                _logLevel = setLevelParams.Level;
            }
        }

        return new PingResult();
    }
}

/// <summary>
/// 服务端通知事件参数 — 携带通知方法名与参数
/// </summary>
public sealed class McpServerNotificationEventArgs : EventArgs {
    /// <summary>通知方法名(如 "notifications/cancelled")</summary>
    public required string Method { get; init; }
    /// <summary>通知参数的 JSON 元素,可为 null</summary>
    public JsonElement? Params { get; init; }
}