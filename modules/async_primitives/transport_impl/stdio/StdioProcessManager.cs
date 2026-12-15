namespace JoinCode.Transport;

/// <summary>
/// 管理CLI进程的stdin/stdout通信
/// 实现真实的双向对话
/// </summary>
public sealed partial class StdioProcessManager : IAsyncDisposable {
    private System.Diagnostics.Process? _process;
    private StreamWriter? _stdinWriter;
    private StreamReader? _stdoutReader;
    private StreamReader? _stderrReader;
    private readonly ILogger<StdioProcessManager>? _logger;
    private readonly BufferedChannel _outputChannel = new();
    private readonly BufferedChannel _errorChannel = new();
    private CancellationTokenSource? _readCts;
    private Task? _stdoutReadTask;
    private Task? _stderrReadTask;

    private readonly IClockService _clock;
    private int _disposed;

    /// <summary>
    /// 构造 Stdio 进程管理器
    /// </summary>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="clock">时钟服务（可选，默认系统时钟）</param>
    public StdioProcessManager(ILogger<StdioProcessManager>? logger = null, IClockService? clock = null) {
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <summary>
    /// 进程是否正在运行
    /// </summary>
    public bool IsRunning => _process?.HasExited == false;

    /// <summary>
    /// 启动CLI进程
    /// </summary>
    public async Task StartAsync(StdioProcessConfig config, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(config.ExecutablePath))
            throw new ArgumentException("可执行文件路径不能为空或空白", "config.ExecutablePath");
        var argsDisplay = config.ArgumentList is { Count: > 0 }
            ? string.Join(' ', config.ArgumentList)
            : config.Arguments;
        _logger?.LogInformation("[StdioManager] 启动进程: {Path} {Args}", config.ExecutablePath, argsDisplay);

        var builder = new IO.ProcessService.ProcessStartInfoBuilder(new IO.ProcessService.ProcessEncodingProvider());
        var startInfo = builder.BuildInteractive(new InteractiveProcessOptions {
            FileName = config.ExecutablePath,
            ArgumentList = config.ArgumentList ?? [],
            Arguments = config.Arguments,
            WorkingDirectory = config.WorkingDirectory ?? Path.GetDirectoryName(config.ExecutablePath) ?? Environment.CurrentDirectory,
            EnvironmentVariables = config.EnvironmentVariables ?? new Dictionary<string, string>(),
        });

        _process = new System.Diagnostics.Process { StartInfo = startInfo };
        _process.Start();

        _stdinWriter = _process.StandardInput;
        _stdoutReader = _process.StandardOutput;
        _stderrReader = _process.StandardError;

        _readCts = new CancellationTokenSource();
        _stdoutReadTask = Task.Run(() => ReadStdoutAsync(_readCts.Token), ct);
        _stderrReadTask = Task.Run(() => ReadStderrAsync(_readCts.Token), ct);

        await Task.Delay(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.DelayMs"), ct).ConfigureAwait(false);

        _logger?.LogInformation("[StdioManager] 进程已启动, PID: {Pid}", _process.Id);
    }

    /// <summary>
    /// 向进程发送消息
    /// </summary>
    public async Task SendAsync(string message, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(message);
        if (_stdinWriter == null)
            throw new InvalidOperationException("[TRN010] 进程未启动");

        _logger?.LogDebug("[StdioManager] 发送: {Message}", message.SafeTruncate(100));

        await _stdinWriter.WriteLineAsync(message.AsMemory(), ct).ConfigureAwait(false);
        await _stdinWriter.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 等待并读取输出，直到满足条件或超时
    /// </summary>
    public async Task<string> WaitForOutputAsync(
        Func<string, bool> predicate,
        TimeSpan? timeout = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(predicate);
        if (timeout.HasValue && timeout.Value < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout.Value, "超时时间不能为负数");
        timeout ??= FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.DurationMs");
        var startTime = _clock.GetUtcNow();

        while (_clock.GetUtcNow() - startTime < timeout) {
            ct.ThrowIfCancellationRequested();

            if (await _outputChannel.TryPredicateAsync(predicate, ct).ConfigureAwait(false)) {
                return await _outputChannel.GetAllAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration1Ms"), ct).ConfigureAwait(false);
            }

            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Delay1Ms"), ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"[TRN020] 等待输出超时 (>{timeout.Value.TotalSeconds}s)");
    }

    /// <summary>清空 stdout 缓冲区</summary>
    public Task ClearOutputAsync() =>
        _outputChannel.ClearAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration2Ms"));

    /// <summary>获取 stdout 全部内容（用换行符连接）</summary>
    public Task<string> GetOutputAsync() =>
        _outputChannel.GetAllAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration3Ms"));

    /// <summary>获取 stdout 自上次以来的增量内容</summary>
    public Task<string> GetOutputIncrementalAsync() =>
        _outputChannel.GetIncrementalAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration4Ms"));

    /// <summary>获取 stderr 全部内容（用换行符连接）</summary>
    public Task<string> GetErrorAsync() =>
        _errorChannel.GetAllAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration5Ms"));

    /// <summary>获取 stderr 自上次以来的增量内容</summary>
    public Task<string> GetErrorIncrementalAsync() =>
        _errorChannel.GetIncrementalAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration6Ms"));

    /// <summary>
    /// 等待并读取 stderr，直到满足条件或超时
    /// </summary>
    /// <param name="predicate">谓词函数</param>
    /// <param name="timeout">超时时间（可选，默认 30 秒）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>满足谓词时的 stderr 全部内容</returns>
    public async Task<string> WaitForErrorAsync(
        Func<string, bool> predicate,
        TimeSpan? timeout = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(predicate);
        if (timeout.HasValue && timeout.Value < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout.Value, "超时时间不能为负数");
        timeout ??= FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration7Ms");
        var startTime = _clock.GetUtcNow();

        while (_clock.GetUtcNow() - startTime < timeout) {
            ct.ThrowIfCancellationRequested();

            if (await _errorChannel.TryPredicateAsync(predicate, ct).ConfigureAwait(false)) {
                return await _errorChannel.GetAllAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Duration8Ms"), ct).ConfigureAwait(false);
            }

            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.Delay2Ms"), ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"[TRN021] 等待stderr输出超时 (>{timeout.Value.TotalSeconds}s)");
    }

    /// <summary>
    /// 停止进程
    /// </summary>
    public async Task StopAsync() {
        _logger?.LogInformation("[StdioManager] 停止进程");

        _readCts?.Cancel();

        _stdinWriter?.Close();

        if (_process != null && !_process.HasExited) {
            try {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            } catch (Exception ex) {
                System.Diagnostics.Debug.WriteLine($"停止进程时Kill失败: {ex.Message}");
            }
        }

        try {
            var stdoutTask = _stdoutReadTask;
            var stderrTask = _stderrReadTask;
            if (stdoutTask != null)
                await stdoutTask.ConfigureAwait(false);
            if (stderrTask != null)
                await stderrTask.ConfigureAwait(false);
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"等待读取任务退出时异常: {ex.Message}");
        }

        _process?.Dispose();
        _readCts?.Dispose();
        _process = null;
        _readCts = null;
        _outputChannel.Dispose();
        _errorChannel.Dispose();

        _logger?.LogInformation("[StdioManager] 进程已停止");
    }

    private async Task ReadStdoutAsync(CancellationToken ct) {
        if (_stdoutReader == null) return;

        try {
            while (!ct.IsCancellationRequested) {
                var line = await _stdoutReader.ReadLineAsync()
                    .WaitAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.WaitTimeoutMs"), ct)
                    .ConfigureAwait(false);
                if (line == null) break;

                await _outputChannel.AddAsync(line, ct).ConfigureAwait(false);
                _logger?.LogTrace("[StdioManager] stdout: {Line}", line.SafeTruncate(200));
            }
        } catch (OperationCanceledException) { } catch (TimeoutException) {
            _logger?.LogDebug("[StdioManager] stdout 读取超时，退出读取循环");
        } catch (Exception ex) {
            _logger?.LogError(ex, "[StdioManager] 读取stdout时出错");
        }
    }

    private async Task ReadStderrAsync(CancellationToken ct) {
        if (_stderrReader == null) return;

        try {
            while (!ct.IsCancellationRequested) {
                var line = await _stderrReader.ReadLineAsync()
                    .WaitAsync(FeatureFlagCatalog.GetTimeSpan("StdioProcessManager.WaitTimeout1Ms"), ct)
                    .ConfigureAwait(false);
                if (line == null) break;

                await _errorChannel.AddAsync(line, ct).ConfigureAwait(false);
                _logger?.LogTrace("[StdioManager] stderr: {Line}", line);
            }
        } catch (OperationCanceledException) { } catch (TimeoutException ex) {
            System.Diagnostics.Debug.WriteLine($"stderr读取超时，视为管道关闭: {ex.Message}");
        } catch (Exception ex) {
            _logger?.LogError(ex, "[StdioManager] 读取stderr时出错");
        }
    }

    /// <summary>
    /// 异步释放资源，停止进程
    /// </summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        return new ValueTask(StopAsync());
    }
}

/// <summary>
/// STDIO进程配置
/// </summary>
public sealed record StdioProcessConfig {
    /// <summary>可执行文件路径</summary>
    public required string ExecutablePath { get; init; }
    /// <summary>命令行参数字符串</summary>
    public string Arguments { get; init; } = "";
    /// <summary>
    /// 参数化启动列表 — 优先于 <see cref="Arguments"/>，消除字符串拼接注入风险
    /// </summary>
    public IReadOnlyList<string>? ArgumentList { get; init; }
    /// <summary>工作目录（可选）</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>环境变量字典（可选）</summary>
    public Dictionary<string, string>? EnvironmentVariables { get; init; }
}