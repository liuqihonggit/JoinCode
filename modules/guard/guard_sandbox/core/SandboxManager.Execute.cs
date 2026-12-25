namespace Core.Security.Sandbox;

public sealed partial class SandboxManager {
    /// <inheritdoc/>
    public async Task<AbstractionsSandboxExecutionResult> ExecuteInSandboxAsync(string command, SandboxExecutionOptions options, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(options);

        if (_ipcClient is not null && !_ipcClient.IsRunning) {
            try {
                await _ipcClient.StartAsync(ct: ct).ConfigureAwait(false);
                TryAssignSatelliteToJobObject();
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[SandboxManager] 卫星进程启动失败，回退到直接执行");
            }
        }

        if (_ipcClient is not null && _ipcClient.IsRunning) {
            return await ExecuteViaIpcAsync(command, options, ct).ConfigureAwait(false);
        }

        return await ExecuteDirectlyAsync(command, options, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 将卫星进程加入当前 JobObject（若处于进程沙箱中）
    /// </summary>
    private void TryAssignSatelliteToJobObject() {
        if (_ipcClient is not { } ipcClient
            || ipcClient.SatelliteProcessId is not int satellitePid
            || _lifecycleActor.ActiveProvider is not ProcessSandboxProvider psp
            || _lifecycleActor.ActiveSandboxId is null) {
            return;
        }

        if (psp.TryAssignProcessToJobObject(_lifecycleActor.ActiveSandboxId, satellitePid)) {
            _logger?.LogInformation("[SandboxManager] 卫星进程 {Pid} 已加入 JobObject", satellitePid);
        } else {
            _logger?.LogWarning("[SandboxManager] 将卫星进程 {Pid} 加入 JobObject 失败", satellitePid);
        }
    }

    /// <summary>
    /// 填充沙箱环境变量（JCC_SANDBOX_ROOT/NO_NETWORK/ALLOWED_PATHS）
    /// </summary>
    private static void PopulateSandboxEnvVars(Dictionary<string, string> envVars, ISandboxProvider provider, SandboxId sandboxId) {
        var sandboxInfo = provider.GetSandboxInfo(sandboxId);
        if (sandboxInfo is null) return;

        if (sandboxInfo.RestrictFileSystem) {
            envVars["JCC_SANDBOX_ROOT"] = sandboxInfo.RootPath;
        }
        if (sandboxInfo.RestrictNetwork) {
            envVars["JCC_SANDBOX_NO_NETWORK"] = "1";
        }
        if (sandboxInfo.AllowedPaths is not null) {
            envVars["JCC_SANDBOX_ALLOWED_PATHS"] = string.Join(Path.PathSeparator, sandboxInfo.AllowedPaths);
        }
    }

    private SandboxExecuteRequest BuildIpcRequest(string command, int timeoutMs) {
        var activeProvider = _lifecycleActor.ActiveProvider;
        var activeSandboxId = _lifecycleActor.ActiveSandboxId;

        var workingDir = activeProvider is not null && activeSandboxId is not null
            ? activeProvider.ResolvePath(".", activeSandboxId)
            : _fs.GetCurrentDirectory();

        var envVars = new Dictionary<string, string>();
        if (activeProvider is not null && activeSandboxId is not null) {
            PopulateSandboxEnvVars(envVars, activeProvider, activeSandboxId);
        }

        return new SandboxExecuteRequest {
            Command = command,
            WorkingDirectory = workingDir,
            TimeoutMs = timeoutMs,
            EnvironmentVariables = envVars.Count > 0 ? envVars : []
        };
    }

    private static AbstractionsSandboxExecutionResult BuildIpcStopResult(
        SandboxExecutionState state, ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout, string? errorMessage = null) {
        return new AbstractionsSandboxExecutionResult {
            State = state,
            ExecutionId = executionId,
            Elapsed = stopwatch.Elapsed,
            ConfiguredTimeout = configuredTimeout,
            ErrorMessage = errorMessage
        };
    }

    private async Task<AbstractionsSandboxExecutionResult> ExecuteViaIpcAsync(string command, SandboxExecutionOptions options, CancellationToken ct) {
        if (_ipcClient is not { } ipcClient) {
            throw new InvalidOperationException("[GRD002] IPC 客户端未初始化");
        }

        var executionId = ExecutionId.From(Guid.NewGuid().ToString("N")[..16]);
        var timeoutSeconds = options.GetTimeoutSeconds();
        var configuredTimeout = TimeSpan.FromSeconds(timeoutSeconds);
        var stopwatch = Stopwatch.StartNew();

        var request = BuildIpcRequest(command, (int)configuredTimeout.TotalMilliseconds);
        var ipcTask = ipcClient.ExecuteAsync(request, ct);

        try {
            var completedTask = await Task.WhenAny(ipcTask, Task.Delay(configuredTimeout, ct)).ConfigureAwait(false);

            if (completedTask == ipcTask) {
                try {
                    var response = await ipcTask.ConfigureAwait(false);
                    stopwatch.Stop();

                    return new AbstractionsSandboxExecutionResult {
                        State = response.TimedOut ? SandboxExecutionState.ForceStopped
                            : response.Success ? SandboxExecutionState.Completed
                            : SandboxExecutionState.Failed,
                        ExecutionId = executionId,
                        Stdout = response.StandardOutput,
                        Stderr = response.StandardError,
                        ExitCode = response.ExitCode,
                        Elapsed = stopwatch.Elapsed,
                        ConfiguredTimeout = configuredTimeout,
                        ErrorMessage = response.TimedOut ? "IPC 沙箱执行超时，命令已被卫星进程终止（IPC 模式不支持继续等待）" : null
                    };
                } catch (TimeoutException ex) {
                    // 客户端等待窗口先到期（卫星未响应）→ 与宿主超时同口径处置
                    _logger?.LogWarning(ex, "[SandboxManager] IPC 请求等待窗口到期 - ExecutionId: {Id}", executionId);
                }
            }

            if (ct.IsCancellationRequested) {
                stopwatch.Stop();
                return BuildIpcStopResult(SandboxExecutionState.ForceStopped, executionId, stopwatch, configuredTimeout, "外部取消请求，执行已终止");
            }

            stopwatch.Stop();
            return HandleIpcTimeout(ipcClient, executionId, stopwatch, configuredTimeout, timeoutSeconds);
        } catch (OperationCanceledException) {
            stopwatch.Stop();
            return BuildIpcStopResult(SandboxExecutionState.ForceStopped, executionId, stopwatch, configuredTimeout, "外部取消请求，执行已终止");
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SandboxManager] IPC执行异常，回退到直接执行");
            return await ExecuteDirectlyAsync(command, options, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// IPC 超时处置 — IPC 模式没有宿主侧进程句柄，无法逐条 wait/stop；
    /// 兜底开关开启时直接终止卫星进程（子树随 JobObject/cgroup 一并终止），否则保持旧语义只告知超时（TASK366）。
    /// </summary>
    private AbstractionsSandboxExecutionResult HandleIpcTimeout(
        SandboxIpcClient ipcClient, ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout, int timeoutSeconds) {
        if (JccFeatureFlags.SandboxTimeoutGuardEnabled && JccFeatureFlags.SandboxTimeoutAutoStopEnabled) {
            _logger?.LogWarning("[SandboxManager] IPC执行超时 - ExecutionId: {Id}, 超时: {Timeout}s, 终止沙箱卫星进程", executionId, timeoutSeconds);
            Diag.WriteLine($"[SANDBOX-AUTOSTOP] ipc executionId={executionId} satelliteKill=true");
            ipcClient.KillSatelliteProcess();
            return BuildIpcStopResult(SandboxExecutionState.ForceStopped, executionId, stopwatch, configuredTimeout,
                "IPC 沙箱执行超时，已终止沙箱卫星进程（命令随之终止）；IPC 模式不支持继续等待或续跑");
        }

        _logger?.LogWarning("[SandboxManager] IPC执行超时 - ExecutionId: {Id}, 超时: {Timeout}s, 命令仍在卫星进程中, 不中断", executionId, timeoutSeconds);
        return BuildIpcStopResult(SandboxExecutionState.TimedOut, executionId, stopwatch, configuredTimeout);
    }

    private async Task<AbstractionsSandboxExecutionResult> ExecuteDirectlyAsync(string command, SandboxExecutionOptions options, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(options);

        var executionId = ExecutionId.From(Guid.NewGuid().ToString("N")[..16]);
        var timeoutSeconds = options.GetTimeoutSeconds();
        var configuredTimeout = TimeSpan.FromSeconds(timeoutSeconds);
        var stopwatch = Stopwatch.StartNew();
        var activeProvider = _lifecycleActor.ActiveProvider;
        var activeSandboxId = _lifecycleActor.ActiveSandboxId;

        var activeResult = await TryExecuteInActiveSandboxAsync(
            activeProvider, activeSandboxId, executionId, command, configuredTimeout, stopwatch, ct).ConfigureAwait(false);
        if (activeResult is not null) {
            return activeResult;
        }

        var workingDir = activeProvider is not null && activeSandboxId is not null
            ? activeProvider.ResolvePath(".", activeSandboxId)
            : _fs.GetCurrentDirectory();
        var processStartInfo = BuildDirectProcessStartInfo(command, workingDir);
        var (process, launchError) = StartDirectProcess(processStartInfo, workingDir, executionId, stopwatch, configuredTimeout);
        if (launchError is { } startError) {
            return startError;
        }
        if (process is null) {
            return BuildDirectLaunchError(executionId, stopwatch, configuredTimeout, "进程未能启动");
        }

        var stdoutBuilder = new StringBuilder();
        var stderrBuilder = new StringBuilder();
        var (stdoutTask, stderrTask) = StartOutputPumps(process, stdoutBuilder, stderrBuilder, ct);
        SetExecution(executionId, new SandboxActiveExecution {
            ExecutionId = executionId,
            Process = process,
            StdoutBuilder = stdoutBuilder,
            StderrBuilder = stderrBuilder,
            Stopwatch = stopwatch,
            ConfiguredTimeout = configuredTimeout,
            OriginalCommand = command
        });

        var result = await AwaitDirectProcessAsync(
            process, stdoutBuilder, stderrBuilder, stdoutTask, stderrTask,
            executionId, timeoutSeconds, configuredTimeout, stopwatch, ct).ConfigureAwait(false);
        if (result.State == SandboxExecutionState.TimedOut) {
            // 超时后命令继续运行交由 AI 决策（wait/stop）；宽限期到期无人决策由兜底定时器强停（TASK366）。
            ArmAutoStop(executionId);
        }
        return result;
    }

    private async Task<AbstractionsSandboxExecutionResult?> TryExecuteInActiveSandboxAsync(
        ISandboxProvider? activeProvider,
        SandboxId? activeSandboxId,
        ExecutionId executionId,
        string command,
        TimeSpan configuredTimeout,
        Stopwatch stopwatch,
        CancellationToken ct) {
        if (activeProvider is null || activeSandboxId is null) {
            return null;
        }
        var sandboxInfo = activeProvider.GetSandboxInfo(activeSandboxId);
        if (sandboxInfo is not null && sandboxInfo.RestrictNetwork
            && !activeProvider.Capabilities.HasFlag(SandboxCapabilities.NetworkIsolation)) {
            _logger?.LogWarning("[SandboxManager] 网络隔离已请求但当前沙箱类型 {Type} 不支持内核级网络隔离，仅通过环境变量建议性限制", activeProvider.SandboxType.ToValue());
        }
        var providerResult = await activeProvider.ExecuteAsync(
            activeSandboxId, command, null, (int)configuredTimeout.TotalMilliseconds, ct).ConfigureAwait(false);
        if (providerResult is null) {
            return null;
        }
        stopwatch.Stop();
        var r = providerResult;
        return new AbstractionsSandboxExecutionResult {
            State = r.Success ? SandboxExecutionState.Completed
                : r.TimedOut ? SandboxExecutionState.TimedOut
                : SandboxExecutionState.Failed,
            ExecutionId = executionId,
            Stdout = r.StandardOutput,
            Stderr = r.StandardError,
            ExitCode = r.ExitCode,
            Elapsed = stopwatch.Elapsed,
            ConfiguredTimeout = configuredTimeout
        };
    }

    private static ProcessStartInfo BuildDirectProcessStartInfo(string command, string workingDir) {
        var builder = new IO.ProcessService.ProcessStartInfoBuilder(new IO.ProcessService.ProcessEncodingProvider());
        return builder.Build(new ProcessOptions {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
            ArgumentList = [OperatingSystem.IsWindows() ? "/c" : "-c", command],
            WorkingDirectory = workingDir,
            SkipArgumentValidation = true,
        });
    }

    private (Process? Process, AbstractionsSandboxExecutionResult? Error) StartDirectProcess(
        ProcessStartInfo processStartInfo, string workingDir, ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout) {
        try {
            var process = new Process { StartInfo = processStartInfo };
            process.Start();
            return (process, null);
        } catch (Exception ex) when (ex.Message.Contains("目录名称无效") || ex.Message.Contains("directory")) {
            _logger?.LogWarning("[SandboxManager] 工作目录无效 '{Dir}'，回退到临时目录", workingDir);
            processStartInfo.WorkingDirectory = Path.GetFullPath(Path.GetTempPath());
            try {
                var process = new Process { StartInfo = processStartInfo };
                process.Start();
                return (process, null);
            } catch (Exception ex2) {
                return (null, BuildDirectLaunchError(executionId, stopwatch, configuredTimeout, ex2.Message));
            }
        } catch (Exception ex) {
            return (null, BuildDirectLaunchError(executionId, stopwatch, configuredTimeout, ex.Message));
        }
    }

    private static AbstractionsSandboxExecutionResult BuildDirectLaunchError(ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout, string message) {
        return new AbstractionsSandboxExecutionResult {
            State = SandboxExecutionState.Failed,
            ExecutionId = executionId,
            Elapsed = stopwatch.Elapsed,
            ConfiguredTimeout = configuredTimeout,
            ErrorMessage = $"启动进程失败: {message}"
        };
    }

    private static (Task StdoutTask, Task StderrTask) StartOutputPumps(Process process, StringBuilder stdoutBuilder, StringBuilder stderrBuilder, CancellationToken ct) {
        var stdoutTask = Task.Run(() => {
            string? line;
            while ((line = process.StandardOutput.ReadLine()) is not null) {
                stdoutBuilder.AppendLine(line);
            }
        }, ct);
        var stderrTask = Task.Run(() => {
            string? line;
            while ((line = process.StandardError.ReadLine()) is not null) {
                stderrBuilder.AppendLine(line);
            }
        }, ct);
        return (stdoutTask, stderrTask);
    }

    private async Task<AbstractionsSandboxExecutionResult> AwaitDirectProcessAsync(
        Process process, StringBuilder stdoutBuilder, StringBuilder stderrBuilder, Task stdoutTask, Task stderrTask,
        ExecutionId executionId, int timeoutSeconds, TimeSpan configuredTimeout, Stopwatch stopwatch, CancellationToken ct) {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(configuredTimeout);
        var processTask = Task.Run(() => process.WaitForExit(), CancellationToken.None);

        try {
            var completedTask = await Task.WhenAny(processTask, Task.Delay(configuredTimeout, ct)).ConfigureAwait(false);
            if (completedTask == processTask) {
                await processTask.ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
                stopwatch.Stop();
                TryRemoveExecution(executionId);
                return BuildCompletedDirectResult(process, stdoutBuilder, stderrBuilder, executionId, stopwatch, configuredTimeout);
            }
            if (ct.IsCancellationRequested) {
                ForceStopExecution(executionId);
                return BuildForceStoppedDirectResult(stdoutBuilder, stderrBuilder, executionId, stopwatch, configuredTimeout);
            }
            _logger?.LogWarning("[SandboxManager] 执行超时 - ExecutionId: {Id}, 超时: {Timeout}s, 命令仍在运行, 不中断", executionId, timeoutSeconds);
            return new AbstractionsSandboxExecutionResult {
                State = SandboxExecutionState.TimedOut,
                ExecutionId = executionId,
                Stdout = stdoutBuilder.ToString(),
                Stderr = stderrBuilder.ToString(),
                Elapsed = stopwatch.Elapsed,
                ConfiguredTimeout = configuredTimeout
            };
        } catch (OperationCanceledException) {
            ForceStopExecution(executionId);
            return BuildForceStoppedDirectResult(stdoutBuilder, stderrBuilder, executionId, stopwatch, configuredTimeout);
        }
    }

    private static AbstractionsSandboxExecutionResult BuildCompletedDirectResult(
        Process process, StringBuilder stdoutBuilder, StringBuilder stderrBuilder, ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout) {
        return new AbstractionsSandboxExecutionResult {
            State = process.HasExited && process.ExitCode == 0
                ? SandboxExecutionState.Completed
                : SandboxExecutionState.Failed,
            ExecutionId = executionId,
            Stdout = stdoutBuilder.ToString(),
            Stderr = stderrBuilder.ToString(),
            ExitCode = process.HasExited ? process.ExitCode : null,
            Elapsed = stopwatch.Elapsed,
            ConfiguredTimeout = configuredTimeout
        };
    }

    private static AbstractionsSandboxExecutionResult BuildForceStoppedDirectResult(
        StringBuilder stdoutBuilder, StringBuilder stderrBuilder, ExecutionId executionId, Stopwatch stopwatch, TimeSpan configuredTimeout) {
        return new AbstractionsSandboxExecutionResult {
            State = SandboxExecutionState.ForceStopped,
            ExecutionId = executionId,
            Stdout = stdoutBuilder.ToString(),
            Stderr = stderrBuilder.ToString(),
            Elapsed = stopwatch.Elapsed,
            ConfiguredTimeout = configuredTimeout,
            ErrorMessage = "外部取消请求，执行已终止"
        };
    }
}
