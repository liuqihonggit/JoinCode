namespace Services.SystemActuator;

/// <summary>
/// 系统执行器命令上下文 — 封装单次命令执行的全生命周期：进程启动、输出收集、超时/后台化/中断/杀死、CWD 追踪与异步释放
/// </summary>
public sealed class SystemActuatorCommandContext : ISystemActuatorCommandContext, ISystemActuatorLifecycle, IAsyncDisposable {
    private readonly Process _process;
    private readonly ProcessOutputCollector _outputCollector;
    private readonly CwdTracker _cwdTracker;
    private readonly CancellationTokenSource _processCts;
    private readonly ProcessCompletion _completion = new();
    private readonly SystemActuatorConfig _config;
    private readonly SystemActuatorRunState _run = new();
    private readonly System.Diagnostics.Stopwatch _stopwatch = new();

    private readonly ProcessTimers _timers = new();

    private static readonly int SizeWatchdogIntervalMs = FeatureFlagCatalog.GetInt("SystemActuatorCommandContext.SizeWatchdogIntervalMs"); // yaml默认 5_000

    /// <summary>任务唯一标识（自动生成）</summary>
    public TaskId TaskId { get; } = TaskId.From(TaskIdGenerator.GenerateTaskId(TaskType.LocalBash));
    /// <summary>命令当前状态</summary>
    public SystemActuatorCommandStatus Status => _run.Status;
    /// <summary>命令执行结果任务 — 前台等待用：进程退出、被杀死，或转后台时立刻完成</summary>
    public Task<SystemActuatorExecutionResult> ResultTask => _completion.Result.Task;
    /// <summary>
    /// 真实退出任务 — 只在进程真正退出或被杀死时完成，转后台不受影响
    /// 后台化之后前台等待已经结束，跟踪最终结果的观察者（注册表、通知、输出工具）必须等这个
    /// </summary>
    public Task<SystemActuatorExecutionResult> ExitTask => _completion.Exit.Task;
    /// <summary>原始命令字符串</summary>
    public string Command => _config.Command.Value;
    /// <summary>输出溢出文件路径 — 输出过大时溢出到磁盘的文件路径，未溢出时为 null</summary>
    public string? OutputFilePath => _outputCollector.SpillFilePath;
    /// <summary>是否允许自动后台化 — 超时或 Assistant 阻塞预算耗尽时自动转后台</summary>
    public bool ShouldAutoBackground { get; }

    /// <summary>命令被转后台时触发 — 参数为上下文与后台任务 ID</summary>
    public event Action<SystemActuatorCommandContext, string>? Backgrounded;

    /// <summary>订阅后台化事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeBackgrounded(Action<SystemActuatorCommandContext, string> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：执行上下文对外事件暂保留，内部统一以 token 订阅
        Backgrounded += handler;
        return new Unsubscriber(() => Backgrounded -= handler);
#pragma warning restore JCC9313
    }

    private SystemActuatorCommandContext(
        Process process,
        CommandLine command,
        DirectoryPath workingDirectory,
        Duration? timeout,
        bool shouldAutoBackground,
        ILogger? logger,
        IFileSystem fs,
        string? cwdFilePath,
        bool detached,
        SessionToolMap? toolMap = null,
        string? instanceKey = null,
        IActiveRuntimeClock? clock = null) {
        _process = process;
        _config = new SystemActuatorConfig {
            Command = command,
            WorkingDirectory = workingDirectory,
            Timeout = timeout,
            Logger = logger,
            Fs = fs,
            Detached = detached,
            ToolMap = toolMap,
            InstanceKey = instanceKey,
            Clock = clock,
            TimeoutStartActiveMs = (long)(clock?.Active.TotalMilliseconds ?? 0d),
        };
        _processCts = new CancellationTokenSource();
        _stopwatch.Start();
        ShouldAutoBackground = shouldAutoBackground;

        _outputCollector = new ProcessOutputCollector(fs, logger, TaskId);
        _cwdTracker = new CwdTracker(fs, logger, cwdFilePath, workingDirectory);

        process.OutputDataReceived += OnProcessOutputDataReceived;
        process.ErrorDataReceived += OnProcessErrorDataReceived;

        if (timeout is { } timeoutDuration && timeoutDuration.TotalMilliseconds > 0) {
            _timers.Timeout = new Timer(
                static state => HandleTimeout(state ?? throw new InvalidOperationException("Timer state is null.")),
                this,
                timeoutDuration.Value,
                Timeout.InfiniteTimeSpan);
        }

        _ = MonitorProcessExitAsync().WaitAsync(FeatureFlagCatalog.GetTimeSpan("SystemActuatorCommandContext.WaitTimeoutMs"), _processCts.Token).ConfigureAwait(false);

        StartSizeWatchdog();
    }

    /// <summary>
    /// 异步启动一个命令上下文 — 构建命令、注入环境变量、启动进程并开始输出收集
    /// </summary>
    /// <param name="request">启动请求 — 目标（命令/目录/fs/执行器）、执行控制（超时/后台化/沙箱）、运行时依赖（日志/map/代理/时钟）三组。</param>
    /// <returns>已启动的命令上下文</returns>
    public static async Task<SystemActuatorCommandContext> StartAsync(SystemActuatorStartRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        var (command, workingDirectory, fs, actuator) = request.Target;
        var (timeout, shouldAutoBackground, useSandbox, sandboxTmpDir) = request.Control;
        var (logger, toolMap, agentId, clock) = request.Deps;
        var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
        var options = new SystemActuatorExecOptions {
            SessionId = sessionId,
            UseSandbox = useSandbox,
            SandboxTmpDir = sandboxTmpDir,
        };

        var execResult = await actuator.BuildExecCommandAsync(command.Value, options).ConfigureAwait(false);
        var envOverrides = await actuator.GetEnvironmentOverridesAsync(command.Value).ConfigureAwait(false);

        var spawnArgs = actuator.GetSpawnArgs(execResult.CommandString);

        var psi = SystemActuatorBase.SharedBuilder.Build(new ProcessOptions {
            FileName = actuator.ShellPath,
            WorkingDirectory = workingDirectory.Value,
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
        var registeredInstanceKey = RegisterToolLifecycle(process, command, workingDirectory, toolMap, agentId);
        if (toolMap is not null && registeredInstanceKey is not null) {
            // 进程退出时按实例键注销（按名称注销会误删同命令的另一个实例）
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => toolMap.Unregister(registeredInstanceKey);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return new SystemActuatorCommandContext(
            process, command, workingDirectory, timeout,
            shouldAutoBackground, logger, fs, execResult.CwdFilePath, actuator.Detached,
            toolMap, registeredInstanceKey, clock);
    }

    private static string? RegisterToolLifecycle(
        Process process, CommandLine command, DirectoryPath workingDirectory, SessionToolMap? toolMap, AgentId? agentId) {
        if (toolMap is null) {
            return null;
        }

        var toolName = SessionToolMap.BuildToolName(command);
        var attributionSessionId = SubAgentContext.Current?.SessionId;
        var instanceKey = $"{toolName.Value}#{process.Id}";
        // DSG058：等待对象只在注册时提取一次 —— 摘要分组、闸门回执、完成通知共用同一份身份。
        // 提取失败返回 null 键，该条目在摘要里单独成行（宁可多一行，也不把两个目标错误合并）。
        var (waitSubject, waitKey) = WaitTarget.FromCommand(command.Value, workingDirectory.Value);
        toolMap.Register(new ToolLifecycleInfo(
            ToolName: toolName,
            ProcessId: process.Id,
            StartTime: DateTime.UtcNow,
            TimeoutDuration: FeatureFlagCatalog.GetTimeSpan("SystemActuatorCommandContext.TimeoutDurationMs"),
            WarningThreshold: FeatureFlagCatalog.GetTimeSpan("SystemActuatorCommandContext.WarningThresholdMs"),
            KillThreshold: FeatureFlagCatalog.GetTimeSpan("SystemActuatorCommandContext.KillThresholdMs"),
            AgentId: agentId) {
            SessionId = attributionSessionId,
            InstanceId = instanceKey,
            CommandSignature = Tools.Shell.ToolDurationHistory.Signature(command.Value, workingDirectory.Value),
            Subject = waitSubject,
            WaitKey = waitKey,
            Command = command.Value,
        });

        return instanceKey;
    }

    /// <summary>
    /// 将当前前台命令转后台 — 释放超时/Assistant 定时器，溢出输出到磁盘，清理 CWD 追踪文件
    /// 转后台即交权：前台等待（<see cref="ResultTask"/>）立刻以"已后台化"结果完成，进程继续跑，
    /// 真实退出结果走 <see cref="ExitTask"/>。ADR 0172：到期不再执刑，只交权。
    /// </summary>
    public bool Background(TaskId taskId) => BackgroundInternal(taskId, byUser: false);

    /// <summary>
    /// 转后台内部实现 — 区分触发来源（用户手动 / 执行层到期）
    /// </summary>
    /// <param name="taskId">后台任务 ID</param>
    /// <param name="byUser">是否由用户手动触发</param>
    /// <returns>成功转后台返回 true；命令非 Running 状态返回 false</returns>
    private bool BackgroundInternal(TaskId taskId, bool byUser) {
        if (_run.Status != SystemActuatorCommandStatus.Running) return false;

        _run.BackgroundTaskId = taskId;
        _run.Status = SystemActuatorCommandStatus.Backgrounded;
        _run.IsForeground = false;

        _timers.DisposeTimeoutAndAssistant();

        _outputCollector.SpillToDisk();
        _cwdTracker.CleanupCwdTrackingFile();

        _config.Logger?.LogInformation("命令已转后台: {TaskId}, 命令: {Command}", taskId, _config.Command);

        // ADR 0172 终止面：把句柄回填进生命周期条目，"到期待决"事件才能带上可兑换的 task_id
        if (_config.ToolMap is not null && _config.InstanceKey is not null)
            _config.ToolMap.TrySetBackgroundTaskId(_config.InstanceKey, taskId);

        // 前台等待立刻结束，交还句柄；进程仍在跑，最终结果由 ExitTask 承载
        _completion.Result.TrySetResult(new SystemActuatorExecutionResult {
            Stdout = _outputCollector.GetCurrentStdout(),
            Stderr = _outputCollector.GetCurrentStderr(),
            ExitCode = null,
            Interrupted = false,
            BackgroundTaskId = taskId,
            BackgroundedByUser = byUser,
            AssistantAutoBackgrounded = !byUser,
            ExecutionTime = _stopwatch.Elapsed,
        });

        Backgrounded?.Invoke(this, taskId.Value);

        return true;
    }

    /// <summary>
    /// 到期交权 — 生成后台任务 ID 并把命令转后台，不杀死进程
    /// </summary>
    /// <param name="byUser">是否由用户手动触发</param>
    /// <returns>成功转后台返回 true；命令已非 Running 状态返回 false</returns>
    public bool Detach(bool byUser = false) {
        if (_run.Status != SystemActuatorCommandStatus.Running) return false;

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
        _timers.SizeWatchdog = new Timer(static state => {
            var ctx = (SystemActuatorCommandContext)(state ?? throw new InvalidOperationException("Timer state is null."));
            try {
                if (ctx._run.Status is not (SystemActuatorCommandStatus.Running or SystemActuatorCommandStatus.Backgrounded)) return;

                var outputLength = ctx._outputCollector.GetCurrentStdoutLength();
                if (outputLength > SystemActuatorExecutionResult.MaxPersistedSizeBytes) {
                    ctx._config.Logger?.LogWarning("任务输出超过硬上限，强制杀死: {TaskId}, Size={Size}", ctx._run.BackgroundTaskId?.Value ?? ctx.TaskId.Value, outputLength);
                    ctx.Kill();
                }
            }
            catch (Exception ex) { ctx._config.Logger?.LogWarning(ex, "size watchdog timer 回调异常"); }
        }, this, TimeSpan.FromMilliseconds(SizeWatchdogIntervalMs), TimeSpan.FromMilliseconds(SizeWatchdogIntervalMs));
    }

    /// <summary>强制杀死进程树并将状态置为 Killed — 已非 Running/Backgrounded 状态时为空操作</summary>
    public void Kill() {
        if (_run.Status is not (SystemActuatorCommandStatus.Running or SystemActuatorCommandStatus.Backgrounded)) return;

        try { ProcessKillHelper.KillProcessTree(_process, _config.Logger); } catch (Exception ex) { _config.Logger?.LogWarning(ex, "杀进程树失败"); }

        _run.Status = SystemActuatorCommandStatus.Killed;
    }

    /// <summary>
    /// 中断当前前台命令 — 通过将其转后台实现（生成新任务 ID）
    /// </summary>
    /// <returns>成功转后台返回 true；命令非 Running 状态返回 false</returns>
    public bool Interrupt() {
        if (_run.Status != SystemActuatorCommandStatus.Running) return false;

        var taskId = TaskId;
        if (!BackgroundInternal(taskId, byUser: true)) return false;

        _config.Logger?.LogInformation("命令被 interrupt 转后台: {TaskId}, 命令: {Command}", taskId, _config.Command);
        return true;
    }

    /// <summary>
    /// 启动 Assistant 自动后台化定时器 — 当 ShouldAutoBackground 为 true 且命令在 Assistant 阻塞预算耗尽后仍 Running 时自动转后台
    /// </summary>
    public void StartAssistantAutoBackgroundTimer() {
        if (!ShouldAutoBackground || _run.Status != SystemActuatorCommandStatus.Running) return;

        _timers.Assistant = new Timer(
            static state => {
                var ctx = (SystemActuatorCommandContext)(state ?? throw new InvalidOperationException("Timer state is null."));
                try {
                    if (ctx._run.Status == SystemActuatorCommandStatus.Running && ctx._run.BackgroundTaskId is null) {
                        var taskId = ctx.TaskId;
                        if (ctx.Background(taskId)) {
                            ctx._config.Logger?.LogInformation("Assistant 自动后台化: {TaskId}, 命令: {Command}", taskId, ctx._config.Command);
                        }
                    }
                }
                catch (Exception ex) { ctx._config.Logger?.LogWarning(ex, "Assistant 自动后台化 timer 回调异常"); }
            },
            this,
            SystemActuatorBackgroundConstants.AssistantBlockingBudgetMs,
            Timeout.Infinite);
    }

    /// <summary>生命周期状态 — 由命令状态映射而来</summary>
    public SystemActuatorLifecycleState LifecycleState => _run.Status switch {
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
        if (_run.Status == SystemActuatorCommandStatus.Running) {
            var taskId = TaskId;
            Background(taskId);
        }

        if (_run.Status is SystemActuatorCommandStatus.Backgrounded && _outputCollector.SpillFilePath is null) {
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
            if (ctx._run.Status != SystemActuatorCommandStatus.Running) return;

            // ADR 0177: 睡眠/挂起不消耗命令超时预算 —— 唤醒后定时器会立刻回调，
            // 此时先按"活跃时长"重排剩余预算，避免把一条还在正常跑的命令瞬间转后台。
            var remaining = ctx.RemainingTimeoutBudget();
            if (remaining > TimeSpan.Zero) {
                ctx._timers.Timeout?.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            // 全前台（ADR 0253）：到期不交权 —— 恢复 ADR 0172 前语义，杀掉进程并让前台拿到失败结果。
            if (JccExecutionMode.ForegroundTools) {
                ctx.Kill();
                ctx._config.Logger?.LogInformation("全前台超时杀进程: 命令: {Command}", ctx._config.Command);
                return;
            }

            // ADR 0172: 到期只交权，不执刑 —— 进程继续跑，前台立刻拿到句柄，
            // 由主代理决定"继续等 / 追加预算 / 停止"，而不是执行层替它杀掉重跑。
            if (ctx.Detach()) {
                ctx._config.Logger?.LogInformation("超时转后台（不杀进程）: 命令: {Command}", ctx._config.Command);
            }
        }
        catch (Exception ex) { ctx._config.Logger?.LogWarning(ex, "timeout timer 回调异常"); }
    }

    /// <summary>
    /// 剩余超时预算（活跃口径）— 睡眠/挂起期间不推进（ADR 0177）
    /// <para>未注入活跃时钟时返回 <see cref="TimeSpan.Zero"/>，保持"到点即交权"的旧行为。</para>
    /// </summary>
    private TimeSpan RemainingTimeoutBudget() {
        if (_config.Timeout is not { } timeoutDuration || timeoutDuration.TotalMilliseconds <= 0 || _config.Clock is null)
            return TimeSpan.Zero;

        var active = _config.Clock.Active - TimeSpan.FromMilliseconds(_config.TimeoutStartActiveMs);
        return timeoutDuration.Value - active;
    }

    private async Task MonitorProcessExitAsync() {
        try {
            await _process.WaitForExitAsync(_processCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) { }

        if (_run.Status == SystemActuatorCommandStatus.Killed) {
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
            (persistedPath, persistedSize) = await OutputPersister.PersistLargeOutputAsync(stdout, _config.Fs, _config.Logger).ConfigureAwait(false);
            stdout = stdout[..Math.Min(stdout.Length, SystemActuatorExecutionResult.PreviewSizeBytes)];
        }

        var cwdWasReset = _run.IsForeground ? await _cwdTracker.TryUpdateCwdFromTrackingFileAsync().ConfigureAwait(false) : _cwdTracker.CleanupCwdTrackingFile();

        var result = SystemActuatorExecutionResult.SuccessResult(stdout, stderr, _process.ExitCode) with {
            ProcessId = _process.Id,
            PersistedOutputPath = persistedPath,
            PersistedOutputSize = persistedSize,
            BackgroundTaskId = _run.BackgroundTaskId,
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
        _completion.Exit.TrySetResult(result);
        _completion.Result.TrySetResult(result);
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
        if (Interlocked.Exchange(ref _run.IsDisposed, 1) != 0) return;

        _process.OutputDataReceived -= OnProcessOutputDataReceived;
        _process.ErrorDataReceived -= OnProcessErrorDataReceived;

        _timers.DisposeAll();
        _processCts.Cancel();
        _processCts.Dispose();

        try {
            if (!_process.HasExited) ProcessKillHelper.KillProcessTree(_process, _config.Logger);
        } catch (Exception ex) { _config.Logger?.LogDebug(ex, "DisposeAsync 时终止进程失败"); }

        _process.Dispose();

        await _outputCollector.DisposeAsync().ConfigureAwait(false);
        await _cwdTracker.DisposeAsync().ConfigureAwait(false);
    }
}
