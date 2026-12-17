
namespace McpClient;

/// <summary>
/// MCP Stdio 客户端 - 通过标准输入输出与 MCP 服务器通信
/// </summary>
public sealed class McpStdioClient : McpClientBase {
    private readonly McpServerConnectionConfig _config;
    private readonly ITelemetryService? _telemetryService;
    private readonly IClockService _clock;
    private readonly IProcessService? _processService;
    private IInteractiveProcess? _interactiveProcess;
    private StreamWriter? _stdinWriter;
    private StreamReader? _stdoutReader;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private ITelemetrySpan? _connectionSpan;
    private Channel<string>? _writeChannel;
    private CancellationTokenSource? _writeCts;
    private Task? _writeConsumerTask;

    /// <summary>
    /// 构造 McpStdioClient 实例。
    /// </summary>
    /// <param name="config">服务器连接配置,Endpoint 指定可执行命令行。</param>
    /// <param name="options">客户端选项,为 null 时使用默认值。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="telemetryService">遥测服务,用于记录连接与请求指标。</param>
    /// <param name="clock">时钟服务,为 null 时使用系统时钟。</param>
    /// <param name="processService">进程服务,为 null 时使用默认工厂创建。</param>
    public McpStdioClient(McpServerConnectionConfig config, McpClientOptions? options = null, ILogger? logger = null, ITelemetryService? telemetryService = null, IClockService? clock = null, IProcessService? processService = null)
        : base(options ?? new McpClientOptions(), logger) {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _telemetryService = telemetryService;
        _clock = clock ?? SystemClockService.Instance;
        _processService = processService;
        ServerName = _config.Name;
    }

    /// <summary>
    /// 异步连接到 MCP 服务器 — 启动子进程、建立读写循环并执行 MCP 握手。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表示异步连接操作的任务。</returns>
    public override async Task ConnectAsync(CancellationToken cancellationToken = default) {
        if (IsConnected) {
            _logger?.LogWarning("MCP 客户端已连接");
            return;
        }

        _logger?.LogInformation("正在连接到 MCP 服务器: {ServerName}", _config.Name);

        _connectionSpan = _telemetryService?.StartSpan($"mcp.connect.{_config.Name}", TelemetrySpanKind.Client);
        _connectionSpan?.SetTag("mcp.server.name", _config.Name);
        _connectionSpan?.SetTag("mcp.server.endpoint", _config.Endpoint);

        var envVars = _config.Environment != null
            ? McpEnvExpander.ExpandEnvironmentValues(_config.Environment)
            : null;

        try {
            await StartProcessAndLoopsAsync(envVars, cancellationToken).ConfigureAwait(false);

            await PerformHandshakeAsync(cancellationToken).ConfigureAwait(false);

            IsConnected = true;
            _connectionSpan?.SetStatus(TelemetryStatusCode.Ok);
            _logger?.LogInformation("MCP 客户端连接成功");

            if (_telemetryService != null) {
                var connectCounter = _telemetryService.GetCounter("mcp.client.connects", "count", "MCP client connection count");
                connectCounter.Add(1, new Dictionary<string, string> { ["server"] = _config.Name });
            }
        } catch (Exception ex) {
            await HandleConnectFailureAsync(ex).ConfigureAwait(false);
            throw;
        }
    }

    private async Task StartProcessAndLoopsAsync(Dictionary<string, string>? envVars, CancellationToken cancellationToken) {
        var effectiveProcessService = _processService ?? IO.ProcessService.ProcessServiceFactory.Create();
        var (fileName, arguments) = ParseEndpoint(_config.Endpoint);
        var opts = new InteractiveProcessOptions {
            FileName = fileName,
            Arguments = arguments,
            EnvironmentVariables = envVars ?? new Dictionary<string, string>(),
            RedirectStandardError = true,
        };

        _interactiveProcess = await effectiveProcessService.StartInteractiveAsync(opts, cancellationToken).ConfigureAwait(false);
        _interactiveProcess.ErrorDataReceived += OnInteractiveErrorDataReceived;

        _stdinWriter = _interactiveProcess.StandardInput;
        _stdoutReader = _interactiveProcess.StandardOutput;

        _readCts = new CancellationTokenSource();
        _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token), _readCts.Token);

        _writeChannel = Channel.CreateBounded<string>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.Wait });
        _writeCts = new CancellationTokenSource();
        _writeConsumerTask = Task.Run(() => WriteLoopAsync(_writeCts.Token), _writeCts.Token);
    }

    private async Task HandleConnectFailureAsync(Exception ex) {
        _logger?.LogError(ex, "连接 MCP 服务器失败");
        _connectionSpan?.SetStatus(TelemetryStatusCode.Error, ex.Message);
        _connectionSpan?.RecordException(ex);
        if (_connectionSpan is not null) {
            await _connectionSpan.DisposeAsync().ConfigureAwait(false);
            _connectionSpan = null;
        }

        if (_telemetryService != null) {
            var errorCounter = _telemetryService.GetCounter("mcp.client.connect.errors", "count", "MCP client connection error count");
            errorCounter.Add(1, new Dictionary<string, string> { ["server"] = _config.Name });
        }

        await CleanupAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 解析 endpoint 为 FileName + Arguments — 支持带参数的命令行（如 "node script.js"）。
    /// 如果 endpoint 以引号开头，取引号内为 FileName，引号后为 Arguments；否则按第一个空格拆分。
    /// </summary>
    internal static (string FileName, string Arguments) ParseEndpoint(string endpoint) {
        if (string.IsNullOrWhiteSpace(endpoint))
            return (endpoint, string.Empty);

        if (endpoint[0] == '"') {
            var closingQuote = endpoint.IndexOf('"', 1);
            if (closingQuote > 0) {
                var fileName = endpoint[1..closingQuote];
                var arguments = closingQuote + 1 < endpoint.Length
                    ? endpoint[(closingQuote + 1)..].TrimStart()
                    : string.Empty;
                return (fileName, arguments);
            }
        }

        var firstSpace = endpoint.IndexOf(' ');
        if (firstSpace <= 0)
            return (endpoint, string.Empty);

        return (endpoint[..firstSpace], endpoint[(firstSpace + 1)..]);
    }

    /// <summary>
    /// 异步断开与 MCP 服务器的连接 — 清理读写循环、子进程与所有资源。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表示异步断开操作的任务。</returns>
    public override async Task DisconnectAsync(CancellationToken cancellationToken = default) {
        if (!IsConnected) {
            return;
        }

        _logger?.LogInformation("正在断开 MCP 客户端连接...");

        await CleanupAsync().ConfigureAwait(false);
        IsConnected = false;

        _connectionSpan?.SetStatus(TelemetryStatusCode.Ok);
        if (_connectionSpan is not null) {
            await _connectionSpan.DisposeAsync().ConfigureAwait(false);
            _connectionSpan = null;
        }

        _logger?.LogInformation("MCP 客户端已断开连接");
    }

    private async Task CleanupAsync(CancellationToken cancellationToken = default) {
        _readCts?.Cancel();
        _writeCts?.Cancel();
        _writeChannel?.Writer.TryComplete();

        if (_readTask != null) {
            try {
                await _readTask.WaitAsync(FeatureFlagCatalog.GetTimeSpan("McpStdioClient.WaitTimeoutMs"), cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogDebug("等待读取任务完成时出错: {Error}", ex.Message);
            }
        }

        if (_writeConsumerTask != null) {
            try {
                await _writeConsumerTask.WaitAsync(FeatureFlagCatalog.GetTimeSpan("McpStdioClient.WaitTimeout1Ms"), cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogDebug("等待写消费者任务完成时出错: {Error}", ex.Message);
            }
        }

        if (_interactiveProcess != null) {
            _interactiveProcess.ErrorDataReceived -= OnInteractiveErrorDataReceived;
            await _interactiveProcess.DisposeAsync().ConfigureAwait(false);
            _interactiveProcess = null;
        }

        _stdinWriter?.Dispose();
        _stdoutReader?.Dispose();

        _readCts?.Dispose();
        _writeCts?.Dispose();
        _readCts = null;
        _writeCts = null;

        await CancelPendingRequestsAsync(cancellationToken).ConfigureAwait(false);
    }

    private void OnInteractiveErrorDataReceived(object? sender, string data) {
        if (!string.IsNullOrEmpty(data)) {
            _logger?.LogError("MCP 服务器错误输出: {Error}", data);
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken) {
        try {
            while (!cancellationToken.IsCancellationRequested && _stdoutReader != null) {
                var line = await _stdoutReader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line == null) {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line)) {
                    continue;
                }

                _logger?.LogDebug("收到消息: {Message}", line);

                try {
                    var message = McpMessageExtensions.FromJson(line);
                    await ProcessMessageAsync(message, cancellationToken).ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger?.LogError(ex, "解析消息失败: {Message}", line);
                }
            }
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogError(ex, "读取循环异常");
        }

        if (IsConnected && !cancellationToken.IsCancellationRequested) {
            _logger?.LogWarning("MCP Stdio 服务器进程意外退出: {ServerName}", _config.Name);
            OnConnectionLost(new McpConnectionLostEventArgs {
                ServerName = _config.Name,
                TransportType = "stdio"
            });
        }
    }

    /// <summary>
    /// 写消费者循环 — 单消费者从 Channel 串行写 stdin,消除持锁 await IO 死锁风险(P3)
    /// </summary>
    private async Task WriteLoopAsync(CancellationToken cancellationToken) {
        try {
            if (_writeChannel is null) return;
            await foreach (var json in _writeChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
                if (_stdinWriter is null) break;
                await _stdinWriter.WriteLineAsync(json).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) { } catch (ChannelClosedException) { _logger?.LogDebug("MCP Stdio 写通道已关闭"); } catch (Exception ex) {
            _logger?.LogError(ex, "MCP Stdio 写循环异常");
        }
    }

    private async Task ProcessMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken) {
        switch (message) {
            case JsonRpcResponse response:
            await ProcessResponseAsync(response, cancellationToken).ConfigureAwait(false);
            break;

            case JsonRpcNotification notification:
            ProcessNotification(notification);
            break;

            case JsonRpcRequest request:
            await HandleServerRequestAsync(request, cancellationToken).ConfigureAwait(false);
            break;
        }
    }

    private void ProcessNotification(JsonRpcNotification notification) {
        _logger?.LogDebug("收到通知: {Method}", notification.Method);

        OnNotificationReceived(new McpNotificationReceivedEventArgs {
            Method = notification.Method,
            Params = notification.Params
        });
    }

    /// <summary>异步发送 JSON-RPC 请求 — 通过写通道排队发送,等待响应或超时,并记录遥测指标。</summary>
    /// <param name="request">JSON-RPC 请求对象。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>服务器返回的 JSON-RPC 响应。</returns>
    protected override async Task<JsonRpcResponse> SendRequestAsync(JsonRpcRequest request, CancellationToken cancellationToken) {
        if (_stdinWriter == null || _writeChannel is not { } writeChannel) {
            throw new InvalidOperationException(McpErrorMessages.NotConnectedToServer);
        }

        await using var requestSpan = _telemetryService?.StartSpan($"mcp.request.{request.Method}", TelemetrySpanKind.Client, _connectionSpan);
        requestSpan?.SetTag("mcp.request.method", request.Method);
        requestSpan?.SetTag("mcp.request.id", request.Id.ToString());
        var requestStart = _clock.GetUtcNowOffset();

        var tcs = TcsFactory.Create<JsonRpcResponse>();
        var requestId = request.GetIdAsInt();

        await _requestRegistry.RegisterAsync(requestId, tcs, cancellationToken).ConfigureAwait(false);

        try {
            var json = request.ToJson();
            _logger?.LogDebug("发送请求: {Json}", json);

            await writeChannel.Writer.WriteAsync(json, cancellationToken).ConfigureAwait(false);

            using var cts = TimeoutHelper.CreateLinkedTimeout(cancellationToken, TimeSpan.FromSeconds(_options.RequestTimeoutSeconds));

            var response = await tcs.Task.WaitAsync(cts.Token).ConfigureAwait(false);

            requestSpan?.SetStatus(response.Error != null ? TelemetryStatusCode.Error : TelemetryStatusCode.Ok);
            RecordRequestMetrics(request.Method, requestStart);

            return response;
        } catch (Exception ex) {
            await _requestRegistry.RemoveAsync(requestId, cancellationToken).ConfigureAwait(false);

            requestSpan?.SetStatus(TelemetryStatusCode.Error, ex.Message);
            requestSpan?.RecordException(ex);
            RecordRequestMetrics(request.Method, requestStart, isError: true);

            throw;
        }
    }

    /// <summary>异步发送 JSON-RPC 通知 — 通过写通道排队发送,无需响应。</summary>
    /// <param name="notification">JSON-RPC 通知对象。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表示异步操作的任务。</returns>
    protected override async Task SendNotificationAsync(JsonRpcNotification notification, CancellationToken cancellationToken) {
        if (_stdinWriter == null || _writeChannel is not { } writeChannel) {
            throw new InvalidOperationException(McpErrorMessages.NotConnectedToServer);
        }

        var json = notification.ToJson();
        _logger?.LogDebug("发送通知: {Json}", json);

        await writeChannel.Writer.WriteAsync(json, cancellationToken).ConfigureAwait(false);
    }

    private void RecordRequestMetrics(string method, DateTimeOffset startTime, bool isError = false) {
        var durationMs = (_clock.GetUtcNowOffset() - startTime).TotalMilliseconds;
        var tags = new Dictionary<string, string> { ["method"] = method, ["error"] = isError.ToString() };
        _telemetryService?.RecordHistogram("mcp.request.duration", durationMs, tags, "ms", "MCP request duration");
        _telemetryService?.RecordCount("mcp.request.count", tags, "count", "MCP request count");
    }

    /// <summary>
    /// 异步释放客户端资源 — 异步断开连接、异步释放遥测 span 与请求注册表。
    /// </summary>
    /// <returns>表示异步释放操作的任务。</returns>
    public override async ValueTask DisposeAsync() {
        await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        if (_connectionSpan is not null) {
            await _connectionSpan.DisposeAsync().ConfigureAwait(false);
            _connectionSpan = null;
        }
        await base.DisposeAsync().ConfigureAwait(false);
    }
}