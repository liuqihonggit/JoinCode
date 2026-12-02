namespace Services.SystemActuator;

/// <summary>
/// 系统执行器命令上下文 — 封装单次命令执行的全生命周期：进程启动、输出收集、超时/后台化/中断/杀死、CWD 追踪与异步释放
/// </summary>
public sealed class SystemActuatorCommandContext : ISystemActuatorCommandContext, ISystemActuatorLifecycle, IAsyncDisposable {
    private readonly Process _process;
    private readonly ProcessOutputCollector _outputCollector;
    private readonly CwdTracker _cwdTracker;
    private readonly CancellationTokenSource _processCts;
    private readonly TaskCompletionSource<SystemActuatorExecutionResult> _resultTcs = new();
    private readonly TaskCompletionSource<SystemActuatorExecutionResult> _exitTcs = new();
    private readonly System.Diagnostics.Stopwatch _stopwatch = new();
    private readonly string _command;
    private readonly string _workingDirectory;
    private readonly int? _timeoutMs;
    private readonly ILogger? _logger;
    private readonly IFileSystem _fs;
    private readonly bool _detached;
    private readonly SessionToolMap? _toolMap;
    private readonly string? _instanceKey;
    private readonly IActiveRuntimeClock? _clock;
    private readonly long _timeoutStartActiveMs;

    private int _isDisposed;
    private SystemActuatorCommandStatus _status = SystemActuatorCommandStatus.Running;
    private string? _backgroundTaskId;
    private Timer? _timeoutTimer;
    private Timer? _assistantTimer;
    private Timer? _sizeWatchdogTimer;
    private bool _isForeground = true;

    private const int SizeWatchdogIntervalMs = 5_000;

    /// <summary>任务唯一标识（自动生成）</summary>
    public string TaskId { get; } = TaskIdGenerator.GenerateTaskId(TaskType.LocalBash);
    /// <summary>命令当前状态</summary>
    public SystemActuatorCommandStatus Status => _status;
    /// <summary>命令执行结果任务 — 前台等待用：进程退出、被杀死，或转后台时立刻完成</summary>
    public Task<SystemActuatorExecutionResult> ResultTask => _resultTcs.Task;
    /// <summary>
    /// 真实退出任务 — 只在进程真正退出或被杀死时完成，转后台不受影响
    /// 后台化之后前台等待已经结束，跟踪最终结果的观察者（注册表、通知、输出工具）必须等这个
    /// </summary>
    public Task<SystemActuatorExecutionResult> ExitTask => _exitTcs.Task;
    /// <summary>原始命令字符串</summary>
    public string Command => _command;
    /// <summary>输出溢出文件路径 — 输出过大时溢出到磁盘的文件路径，未溢出时为 null</summary>
    public string? OutputFilePath => _outputCollector.SpillFilePath;
    /// <summary>是否允许自动后台化 — 超时或 Assistant 阻塞预算耗尽时自动转后台</summary>
    public bool ShouldAutoBackground { get; }

    /// <summary>命令被转后台时触发 — 参数为上下文与后台任务 ID</summary>
    public event Action<SystemActuatorCommandContext, string>? Backgrounded;

    private SystemActuatorCommandContext(
        Process process,
        string command,
        string workingDirectory,
        int? timeoutMs,
        bool shouldAutoBackground,
        ILogger? logger,
        IFileSystem fs,
        string? cwdFilePath,
        bool detached,
        SessionToolMap? toolMap = null,
        string? instanceKey = null,
        IActiveRuntimeClock? clock = null) {
        _process = process;
        _command = command;
        _workingDirectory = workingDirectory;
        _timeoutMs = timeoutMs;
        _logger = logger;
        _fs = fs;
        _detached = detached;
        _toolMap = toolMap;
        _instanceKey = instanceKey;
        _clock = clock;
        _timeoutStartActiveMs = (long)(clock?.Active.TotalMilliseconds ?? 0d);
        _processCts = new CancellationTokenSource();
        _stopwatch.Start();
        ShouldAutoBackground = shouldAutoBackground;

        _outputCollector = new ProcessOutputCollector(fs, logger, TaskId);
        _cwdTracker = new CwdTracker(fs, logger, cwdFilePath, workingDirectory);

        process.OutputDataReceived += OnProcessOutputDataReceived;
        process.ErrorDataReceived += OnProcessErrorDataReceived;

        if (timeoutMs.HasValue && timeoutMs.Value > 0) {
            _timeoutTimer = new Timer(
                static state => HandleTimeout(state ?? throw new InvalidOperationException("Timer state is null.")),
                this,
                timeoutMs.Value,
                Timeout.Infinite);
        }

        _ = MonitorProcessExitAsync().WaitAsync(TimeSpan.FromSeconds(10), _processCts.Token).ConfigureAwait(false);

        StartSizeWatchdog();
    }

    /// <summary>
    /// 异步启动一个命令上下文 — 构建命令、注入环境变量、启动进程并开始输出收集
    /// </summary>
    /// <param name="command">要执行的命令字符串</param>
    /// <param name="workingDirectory">工作目录</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="actuator">系统执行器实例</param>
    /// <param name="timeoutMs">超时毫秒数（null 或 ≤0 表示不超时）</param>
    /// <param name="shouldAutoBackground">是否允许超时自动后台化</param>
    /// <param name="useSandbox">是否使用沙箱</param>
    /// <param name="sandboxTmpDir">沙箱临时目录路径</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="toolMap">session 级别工具生命周期 map（ADR 0152，null 不注册）</param>
    /// <param name="agentId">启动此工具的子代理 ID（ADR 0152）</param>
    /// <param name="clock">活跃时钟 — 超时预算按活跃时长消耗，睡眠/挂起不计（ADR 0175）</param>
    /// <returns>已启动的命令上下文</returns>
    public static async Task<SystemActuatorCommandContext> StartAsync(
        string command,
        string workingDirectory,
        IFileSystem fs,
        ISystemActuator actuator,
        int? timeoutMs = null,
        bool shouldAutoBackground = true,
        bool useSandbox = false,
        string? sandboxTmpDir = null,
        ILogger? logger = null,
        SessionToolMap? toolMap = null,
        string? agentId = null,
        IActiveRuntimeClock? clock = null) {
        var sessionId = global::Core.Utils.SessionIdFactory.DefaultSessionId;
        var options = new SystemActuatorExecOptions {
            SessionId = sessionId,
            UseSandbox = useSandbox,
            SandboxTmpDir = sandboxTmpDir,
        };

        var execResult = await actuator.BuildExecCommandAsync(command, options).ConfigureAwait(false);
        var envOverrides = await actuator.GetEnvironmentOverridesAsync(command).ConfigureAwait(false);

        var spawnArgs = actuator.GetSpawnArgs(execResult.CommandString);

        var psi = SystemActuatorBase.SharedBuilder.Build(new ProcessOptions {
            FileName = actuator.ShellPath,
            WorkingDirectory = workingDirectory,
            ArgumentList = spawnArgs,
            StandardOutputEncoding = actuator.OutputEncoding,
            StandardErrorEncoding = actuator.ErrorEncoding,
            SkipArgumentValidation = true,
        });

        psi.RedirectStandardInput = true;

        if (actuator.Detached) {
            if (OperatingSystem.IsWindows()) {
                psi.WindowStyle = ProcessWindowStyle.Hidden;
            }
        }

        SubprocessEnvCleaner.ScrubProcessEnvironment(psi);

        foreach (var (key, value) in envOverrides)
            psi.EnvironmentVariables[key] = value;

        var process = new Process { StartInfo = psi };
        process.Start();

        // ADR 0152: 注册工具生命周期信息到 SessionToolMap
        // ADR 0171: 归因用会话 ID 取自当前子代理作用域（此处正处于工具执行 scope 内，AsyncLocal 有效），
        //           并生成实例键，使同一命令的并发实例在 map 中共存而不互相覆盖。
        string? registeredInstanceKey = null;
        if (toolMap is not null) {
            var toolName = SessionToolMap.BuildToolName(command);
            var attributionSessionId = SubAgentContext.Current?.SessionId;
            var instanceKey = $"{toolName}#{process.Id}";
            toolMap.Register(new ToolLifecycleInfo(
                ToolName: toolName,
                ProcessId: process.Id,
                StartTime: DateTime.UtcNow,
                TimeoutDuration: TimeSpan.FromMinutes(10),
                WarningThreshold: TimeSpan.FromSeconds(30),
                KillThreshold: TimeSpan.FromMinutes(5),
                AgentId: agentId) {
                SessionId = attributionSessionId,
                InstanceId = instanceKey,
                CommandSignature = Tools.Shell.ToolDurationHistory.Signature(command, workingDirectory),
            });
            registeredInstanceKey = instanceKey;

            // 进程退出时按实例键注销（按名称注销会误删同命令的另一个实例）
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => toolMap.Unregister(instanceKey);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return new SystemActuatorCommandContext(
            process, command, workingDirectory, timeoutMs,
            shouldAutoBackground, logger, fs, execResult.CwdFilePath, actuator.Detached,
            toolMap, registeredInstanceKey, clock);
    }

    /// <summary>
    /// 将当前前台命令转后台 — 释放超时/Assistant 定时器，溢出输出到磁盘，清理 CWD 追踪文件
    /// 转后台即交权：前台等待（<see cref="ResultTask"/>）立刻以"已后台化"结果完成，进程继续跑，
    /// 真实退出结果走 <see cref="ExitTask"/>。ADR 0172：到期不再执刑，只交权。
    /// </summary>
    public bool Background(string taskId) => BackgroundInternal(taskId, byUser: false);

    /// <summary>
    /// 转后台内部实现 — 区分触发来源（用户手动 / 执行层到期）
    /// </summary>
    /// <param name="taskId">后台任务 ID</param>
    /// <param name="byUser">是否由用户手动触发</param>
    /// <returns>成功转后台返回 true；命令非 Running 状态返回 false</returns>
    private bool BackgroundInternal(string taskId, bool byUser) {
        if (_status != SystemActuatorCommandStatus.Running) return false;

        _backgroundTaskId = taskId;
        _status = SystemActuatorCommandStatus.Backgrounded;
        _isForeground = false;

        _timeoutTimer?.Dispose();
        _timeoutTimer = null;
        _assistantTimer?.Dispose();
        _assistantTimer = null;

        _outputCollector.SpillToDisk();
        _cwdTracker.CleanupCwdTrackingFile();

        _logger?.LogInformation("命令已转后台: {TaskId}, 命令: {Command}", taskId, _command);

        // ADR 0172 终止面：把句柄回填进生命周期条目，"到期待决"事件才能带上可兑换的 task_id
        if (_toolMap is not null && _instanceKey is not null)
            _toolMap.TrySetBackgroundTaskId(_instanceKey, taskId);

        // 前台等待立刻结束，交还句柄；进程仍在跑，最终结果由 ExitTask 承载
        _resultTcs.TrySetResult(new SystemActuatorExecutionResult {
            Stdout = _outputCollector.GetCurrentStdout(),
            Stderr = _outputCollector.GetCurrentStderr(),
            ExitCode = null,
            Interrupted = false,
            BackgroundTaskId = taskId,
            BackgroundedByUser = byUser,
            AssistantAutoBackgrounded = !byUser,
            ExecutionTime = _stopwatch.Elapsed,
        });

        Backgrounded?.Invoke(this, taskId);

        return true;
    }

    /// <summary>
    /// 到期交权 — 生成后台任务 ID 并把命令转后台，不杀死进程
    /// </summary>
    /// <param name="byUser">是否由用户手动触发</param>
    /// <returns>成功转后台返回 true；命令已非 Running 状态返回 false</returns>
    public bool Detach(bool byUser = false) {
        if (_status != SystemActuatorCommandStatus.Running) return false;

        // 后台任务 ID 复用命令自身的 TaskId — 注册表按 context.TaskId 建索引，
        // 另生成一个 ID 会让 agent 拿到的句柄在注册表里查不到
        return BackgroundInternal(TaskId, byUser);
    }

    /// <summary>获取当前累积的标准输出（含已溢出到磁盘的内容）</summary>
    /// <returns>当前标准输出字符串</returns>
    public string GetCurrentStdout() => _outputCollector.GetCurrentStdout();
    /// <summary>获取当前累积的标准错误输出</summary>
    /// <returns>当前标准错误字符串</returns>
    public string GetCurrentStderr() => _outputCollector.GetCurrentStderr();

    private void StartSizeWatchdog() {
        _sizeWatchdogTimer = new Timer(static state => {
            var ctx = (SystemActuatorCommandContext)(state ?? throw new InvalidOperationException("Timer state is null."));
            try {
                if (ctx._status is not (SystemActuatorCommandStatus.Running or SystemActuatorCommandStatus.Backgrounded)) return;

                var outputLength = ctx._outputCollector.GetCurrentStdoutLength();
                if (outputLength > SystemActuatorExecutionResult.MaxPersistedSizeBytes) {
                    ctx._logger?.LogWarning("任务输出超过硬上限，强制杀死: {TaskId}, Size={Size}", ctx._backgroundTaskId ?? ctx.TaskId, outputLength);
                    ctx.Kill();
                }
            }
            catch (Exception ex) { ctx._logger?.LogWarning(ex, "size watchdog timer 回调异常"); }
        }, this, TimeSpan.FromMilliseconds(SizeWatchdogIntervalMs), TimeSpan.FromMilliseconds(SizeWatchdogIntervalMs));
    }

    /// <summary>强制杀死进程树并将状态置为 Killed — 已非 Running/Backgrounded 状态时为空操作</summary>
    public void Kill() {
        if (_status is not (SystemActuatorCommandStatus.Running or SystemActuatorCommandStatus.Backgrounded)) return;

        try { ProcessKillHelper.KillProcessTree(_process, _logger); } catch (Exception ex) { _logger?.LogWarning(ex, "杀进程树失败"); }

        _status = SystemActuatorCommandStatus.Killed;
    }

    /// <summary>
    /// 中断当前前台命令 — 通过将其转后台实现（生成新任务 ID）
    /// </summary>
    /// <returns>成功转后台返回 true；命令非 Running 状态返回 false</returns>
    public bool Interrupt() {
        if (_status != SystemActuatorCommandStatus.Running) return false;

        var taskId = TaskId;
        if (!BackgroundInternal(taskId, byUser: true)) return false;

        _logger?.LogInformation("命令被 interrupt 转后台: {TaskId}, 命令: {Command}", taskId, _command);
        return true;
    }

    /// <summary>
    /// 启动 Assistant 自动后台化定时器 — 当 ShouldAutoBackground 为 true 且命令在 Assistant 阻塞预算耗尽后仍 Running 时自动转后台
    /// </summary>
    public void StartAssistantAutoBackgroundTimer() {
        if (!ShouldAutoBackground || _status != SystemActuatorCommandStatus.Running) return;

        _assistantTimer = new Timer(
            static state => {
                var ctx = (SystemActuatorCommandContext)(state ?? throw new InvalidOperationException("Timer state is null."));
                try {
                    if (ctx._status == SystemActuatorCommandStatus.Running && ctx._backgroundTaskId is null) {
                        var taskId = ctx.TaskId;
                        if (ctx.Background(taskId)) {
                            ctx._logger?.LogInformation("Assistant 自动后台化: {TaskId}, 命令: {Command}", taskId, ctx._command);
                        }
                    }
                }
                catch (Exception ex) { ctx._logger?.LogWarning(ex, "Assistant 自动后台化 timer 回调异常"); }
            },
            this,
            SystemActuatorBackgroundConstants.AssistantBlockingBudgetMs,
            Timeout.Infinite);
    }

    /// <summary>生命周期状态 — 由命令状态映射而来</summary>
    public SystemActuatorLifecycleState LifecycleState => _status switch {
        SystemActuatorCommandStatus.Running => SystemActuatorLifecycleState.Active,
        SystemActuatorCommandStatus.Backgrounded => SystemActuatorLifecycleState.Backgrounded,
        SystemActuatorCommandStatus.Killed => SystemActuatorLifecycleState.Terminated,
        SystemActuatorCommandStatus.Completed => SystemActuatorLifecycleState.Completed,
        _ => SystemActuatorLifecycleState.Active,
    };

    /// <summary>
    /// 压缩命令上下文 — Running 状态先转后台；Backgrounded 状态下若输出过大且未溢出则溢出到磁盘并截断内存缓冲
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已完成的任务</returns>
    public Task CompactAsync(CancellationToken cancellationToken = default) {
        if (_status == SystemActuatorCommandStatus.Running) {
            var taskId = TaskId;
            Background(taskId);
        }

        if (_status is SystemActuatorCommandStatus.Backgrounded && _outputCollector.SpillFilePath is null) {
            var currentLen = _outputCollector.GetCurrentStdoutLength();
            if (currentLen > SystemActuatorExecutionResult.PreviewSizeBytes) _outputCollector.SpillToDisk();
            if (currentLen > SystemActuatorExecutionResult.PreviewSizeBytes && _outputCollector.SpillFilePath is null) {
                _outputCollector.TruncateStdout(SystemActuatorExecutionResult.PreviewSizeBytes);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 终止命令 — 等价于调用 Kill()
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已完成的任务</returns>
    public Task TerminateAsync(CancellationToken cancellationToken = default) {
        Kill();
        return Task.CompletedTask;
    }

    private static void HandleTimeout(object state) {
        var ctx = (SystemActuatorCommandContext)state;
        try {
            if (ctx._status != SystemActuatorCommandStatus.Running) return;

            // ADR 0175: 睡眠/挂起不消耗命令超时预算 —— 唤醒后定时器会立刻回调，
            // 此时先按"活跃时长"重排剩余预算，避免把一条还在正常跑的命令瞬间转后台。
            var remaining = ctx.RemainingTimeoutBudget();
            if (remaining > TimeSpan.Zero) {
                ctx._timeoutTimer?.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            // ADR 0172: 到期只交权，不执刑 —— 进程继续跑，前台立刻拿到句柄，
            // 由主代理决定"继续等 / 追加预算 / 停止"，而不是执行层替它杀掉重跑。
            if (ctx.Detach()) {
                ctx._logger?.LogInformation("超时转后台（不杀进程）: 命令: {Command}", ctx._command);
            }
        }
        catch (Exception ex) { ctx._logger?.LogWarning(ex, "timeout timer 回调异常"); }
    }

    /// <summary>
    /// 剩余超时预算（活跃口径）— 睡眠/挂起期间不推进（ADR 0175）
    /// <para>未注入活跃时钟时返回 <see cref="TimeSpan.Zero"/>，保持"到点即交权"的旧行为。</para>
    /// </summary>
    private TimeSpan RemainingTimeoutBudget() {
        if (_timeoutMs is not { } ms || ms <= 0 || _clock is null)
            return TimeSpan.Zero;

        var active = _clock.Active - TimeSpan.FromMilliseconds(_timeoutStartActiveMs);
        return TimeSpan.FromMilliseconds(ms) - active;
    }

    private async Task MonitorProcessExitAsync() {
        try {
            await _process.WaitForExitAsync(_processCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) { }

        if (_status == SystemActuatorCommandStatus.Killed) {
            CompleteExit(SystemActuatorExecutionResult.FailureResult(
                "Process killed",
                _outputCollector.GetCurrentStdout(),
                _outputCollector.GetCurrentStderr()) with { ExecutionTime = _stopwatch.Elapsed });
            return;
        }

        var stdout = _outputCollector.GetCurrentStdout();
        var stderr = _outputCollector.GetCurrentStderr();

        string? persistedPath = null;
        long? persistedSize = null;
        if (stdout.Length > SystemActuatorExecutionResult.MaxInlineOutputChars) {
            (persistedPath, persistedSize) = await OutputPersister.PersistLargeOutputAsync(stdout, _fs, _logger).ConfigureAwait(false);
            stdout = stdout[..Math.Min(stdout.Length, SystemActuatorExecutionResult.PreviewSizeBytes)];
        }

        var cwdWasReset = _isForeground ? await _cwdTracker.TryUpdateCwdFromTrackingFileAsync().ConfigureAwait(false) : _cwdTracker.CleanupCwdTrackingFile();

        var result = SystemActuatorExecutionResult.SuccessResult(stdout, stderr, _process.ExitCode) with {
            ProcessId = _process.Id,
            PersistedOutputPath = persistedPath,
            PersistedOutputSize = persistedSize,
            BackgroundTaskId = _backgroundTaskId,
            CwdWasReset = cwdWasReset,
            ExecutionTime = _stopwatch.Elapsed,
        };

        CompleteExit(result);
    }

    /// <summary>
    /// 真实退出时完成两个任务源 — ExitTask 必然完成；ResultTask 若已被后台化抢先完成则保持不动
    /// </summary>
    /// <param name="result">进程退出结果</param>
    private void CompleteExit(SystemActuatorExecutionResult result) {
        _exitTcs.TrySetResult(result);
        _resultTcs.TrySetResult(result);
    }

    private void OnProcessOutputDataReceived(object sender, DataReceivedEventArgs e) {
        if (e.Data != null) _outputCollector.OnOutputDataReceived(e.Data);
    }

    private void OnProcessErrorDataReceived(object sender, DataReceivedEventArgs e) {
        if (e.Data != null) _outputCollector.OnErrorDataReceived(e.Data);
    }

    /// <summary>
    /// 异步释放资源 — 释放定时器、取消令牌、杀死未退出进程、释放输出收集器与 CWD 追踪器
    /// </summary>
    /// <returns>表示异步释放操作的任务</returns>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;

        _process.OutputDataReceived -= OnProcessOutputDataReceived;
        _process.ErrorDataReceived -= OnProcessErrorDataReceived;

        _timeoutTimer?.Dispose();
        _assistantTimer?.Dispose();
        _sizeWatchdogTimer?.Dispose();
        _timeoutTimer = null;
        _assistantTimer = null;
        _sizeWatchdogTimer = null;
        _processCts.Cancel();
        _processCts.Dispose();

        try {
            if (!_process.HasExited) ProcessKillHelper.KillProcessTree(_process, _logger);
        } catch (Exception ex) { _logger?.LogDebug(ex, "DisposeAsync 时终止进程失败"); }

        _process.Dispose();

        await _outputCollector.DisposeAsync().ConfigureAwait(false);
        await _cwdTracker.DisposeAsync().ConfigureAwait(false);
    }
}