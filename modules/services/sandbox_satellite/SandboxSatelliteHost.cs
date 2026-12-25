namespace JoinCode.SandboxSatellite;


/// <summary>
/// 沙箱卫星进程宿主 — 通过 stdin/stdout IPC 接收沙箱执行请求，在隔离环境（Windows JobObject / Linux cgroup）中执行命令
/// </summary>
public sealed class SandboxSatelliteHost : IAsyncDisposable {
    private readonly IFileSystem _fs;
    private readonly CancellationTokenSource _cts = new();
    private WindowsJobObjectSandbox? _innerJobObject;
    private LinuxCgroupSandbox? _innerCgroup;
    private int _disposed;

    /// <summary>
    /// 构造函数 — 注入文件系统抽象
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    public SandboxSatelliteHost(IFileSystem fs) {
        _fs = fs;
    }

    /// <summary>
    /// 运行宿主 — 循环读取 stdin 的 IPC 请求行并分发处理，直到收到 shutdown 或 EOF
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task RunAsync(CancellationToken ct = default) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        var linkedCt = linkedCts.Token;

        try {
            while (!linkedCt.IsCancellationRequested) {
                var line = await Console.In.ReadLineAsync(linkedCt).ConfigureAwait(false);
                if (line is null) {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line)) {
                    continue;
                }

                await ProcessRequestAsync(line, linkedCt).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) {
        }
    }

    private async Task ProcessRequestAsync(string line, CancellationToken ct) {
        SandboxIpcRequest? request;
        try {
            request = RelaxedJsonSerializer.Deserialize(line, SandboxIpcJsonContext.Default.SandboxIpcRequest);
        } catch (Exception ex) {
            await WriteResponseAsync(new SandboxIpcResponse {
                Type = "error",
                RequestId = RequestId.Empty,
                Success = false,
                Error = $"Failed to parse request: {ex.Message}"
            }, ct).ConfigureAwait(false);
            return;
        }

        if (request is null) {
            return;
        }

        try {
            switch (request.Type) {
                case "execute":
                await HandleExecuteAsync(request, ct).ConfigureAwait(false);
                break;
                case "ping":
                await WriteResponseAsync(new SandboxIpcResponse {
                    Type = "pong",
                    RequestId = request.RequestId,
                    Success = true
                }, ct).ConfigureAwait(false);
                break;
                case "shutdown":
                _cts.Cancel();
                await WriteResponseAsync(new SandboxIpcResponse {
                    Type = "shutdown_ack",
                    RequestId = request.RequestId,
                    Success = true
                }, ct).ConfigureAwait(false);
                break;
                default:
                await WriteResponseAsync(new SandboxIpcResponse {
                    Type = "error",
                    RequestId = request.RequestId,
                    Success = false,
                    Error = $"Unknown request type: {request.Type}"
                }, ct).ConfigureAwait(false);
                break;
            }
        } catch (Exception ex) {
            await WriteResponseAsync(new SandboxIpcResponse {
                Type = "error",
                RequestId = request.RequestId,
                Success = false,
                Error = ex.Message
            }, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleExecuteAsync(SandboxIpcRequest request, CancellationToken ct) {
        var execRequest = RelaxedJsonSerializer.Deserialize(request.Payload ?? "", SandboxIpcJsonContext.Default.SandboxExecuteRequest);
        if (execRequest is null) {
            await WriteResponseAsync(new SandboxIpcResponse {
                Type = "execute_result",
                RequestId = request.RequestId,
                Success = false,
                Error = "Failed to parse execute request payload"
            }, ct).ConfigureAwait(false);
            return;
        }

        var psi = BuildStartInfo(execRequest);

        using var process = Process.Start(psi);
        if (process is null) {
            await WriteResponseAsync(new SandboxIpcResponse {
                Type = "execute_result",
                RequestId = request.RequestId,
                Success = false,
                Error = "Failed to start process"
            }, ct).ConfigureAwait(false);
            return;
        }

        await AssignProcessToSandboxAsync(process).ConfigureAwait(false);
        await WriteExecutionResultAsync(process, request, execRequest.TimeoutMs, ct).ConfigureAwait(false);
    }

    private System.Diagnostics.ProcessStartInfo BuildStartInfo(SandboxExecuteRequest execRequest) {
        var builder = new IO.ProcessService.ProcessStartInfoBuilder(new IO.ProcessService.ProcessEncodingProvider());
        return builder.Build(new ProcessOptions {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
            WorkingDirectory = execRequest.WorkingDirectory ?? _fs.GetCurrentDirectory(),
            ArgumentList = [
                OperatingSystem.IsWindows() ? "/c" : "-c",
                OperatingSystem.IsWindows()
                    ? execRequest.Command
                    : EscapeForSingleQuotedShell(execRequest.Command)
            ],
            EnvironmentVariables = execRequest.EnvironmentVariables ?? new Dictionary<string, string>(),
            SkipArgumentValidation = true,
        });
    }

    private async Task AssignProcessToSandboxAsync(Process process) {
        if (OperatingSystem.IsWindows()) {
            EnsureInnerJobObject();
            if (_innerJobObject is not null && !_innerJobObject.AssignProcess(process.Id)) {
                Console.Error.WriteLine($"[SandboxSatellite] 将子进程 {process.Id} 加入 JobObject 失败");
            }
        } else if (OperatingSystem.IsLinux()) {
            await EnsureInnerCgroup().ConfigureAwait(false);
            if (_innerCgroup is not null && !await _innerCgroup.AssignProcess(process.Id).ConfigureAwait(false)) {
                Console.Error.WriteLine($"[SandboxSatellite] 将子进程 {process.Id} 加入 cgroup 失败");
            }
        }
    }

    private static async Task WriteExecutionResultAsync(
        Process process, SandboxIpcRequest request, int timeoutMs, CancellationToken ct) {
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        var completed = process.WaitForExit(timeoutMs);
        if (!completed) {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        var result = new SandboxExecuteResponse {
            StandardOutput = stdout,
            StandardError = stderr,
            ExitCode = process.HasExited ? process.ExitCode : -1,
            Success = completed && process.ExitCode == 0,
            TimedOut = !completed
        };

        var resultJson = JsonSerializer.Serialize(result, SandboxIpcJsonContext.Default.SandboxExecuteResponse);

        await WriteResponseAsync(new SandboxIpcResponse {
            Type = "execute_result",
            RequestId = request.RequestId,
            Success = true,
            Payload = resultJson
        }, ct).ConfigureAwait(false);
    }

    private static async Task WriteResponseAsync(SandboxIpcResponse response, CancellationToken ct) {
        var json = JsonSerializer.Serialize(response, SandboxIpcJsonContext.Default.SandboxIpcResponse);
        await Console.Out.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false);
        await Console.Out.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string EscapeForSingleQuotedShell(string command) {
        if (command.Length == 0) {
            return "''";
        }

        var escaped = command.Replace("'", @"'\''");
        return $"'{escaped}'";
    }

    private void EnsureInnerJobObject() {
        if (_innerJobObject is not null) {
            return;
        }

        try {
            _innerJobObject = new WindowsJobObjectSandbox();
            _innerJobObject.CreateJobObject();
            Console.Error.WriteLine("[SandboxSatellite] 内部 JobObject 已创建，子进程将受 KILL_ON_JOB_CLOSE 管理");
        } catch (Exception ex) {
            Console.Error.WriteLine($"[SandboxSatellite] 创建内部 JobObject 失败: {ex.Message}");
            _innerJobObject = null;
        }
    }

    private async Task EnsureInnerCgroup() {
        if (_innerCgroup is not null) {
            return;
        }

        try {
            _innerCgroup = new LinuxCgroupSandbox();
            if (!await _innerCgroup.CreateCgroup().ConfigureAwait(false)) {
                Console.Error.WriteLine("[SandboxSatellite] 创建内部 cgroup 失败，子进程不受 cgroup 隔离");
                _innerCgroup = null;
            } else {
                Console.Error.WriteLine("[SandboxSatellite] 内部 cgroup 已创建，子进程将受 cgroup 管理");
            }
        } catch (Exception ex) {
            Console.Error.WriteLine($"[SandboxSatellite] 创建内部 cgroup 异常: {ex.Message}");
            _innerCgroup = null;
        }
    }

    /// <summary>
    /// 异步释放资源 — 取消运行循环、终止并释放内部 JobObject/cgroup
    /// </summary>
    /// <returns>表示异步释放操作的任务</returns>

    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        _cts.Cancel();

        if (_innerJobObject is not null) {
            try {
                _innerJobObject.TerminateAllProcesses();
                _innerJobObject.Dispose();
            } catch (Exception ex) {
                Console.Error.WriteLine($"[SandboxSatellite] 销毁内部 JobObject 异常: {ex.Message}");
            }

            _innerJobObject = null;
        }

        if (_innerCgroup is not null) {
            var cgroup = _innerCgroup;
            _innerCgroup = null;
            return new ValueTask(cgroup.DisposeAsync().AsTask().ContinueWith(t => {
                if (t.IsFaulted) Console.Error.WriteLine($"[SandboxSatellite] 销毁内部 cgroup 异常: {t.Exception.Message}");
            }, TaskContinuationOptions.ExecuteSynchronously));
        }

        return ValueTask.CompletedTask;
    }
}