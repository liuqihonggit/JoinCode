namespace IO.ProcessService;

/// <summary>
/// 物理进程服务 — 委托给 System.Diagnostics.Process
/// 内部强制先读 stdout/stderr 再 WaitForExit，消除 JCC3003 死锁风险
/// </summary>
public sealed class PhysicalProcessService : IProcessService {
    private readonly ILogger<PhysicalProcessService>? _logger;
    private readonly ProcessStartInfoBuilder _builder;

    /// <summary>
    /// 构造物理进程服务
    /// </summary>
    /// <param name="builder">进程启动信息构建器</param>
    /// <param name="logger">日志记录器（可选）</param>
    public PhysicalProcessService(
        ProcessStartInfoBuilder builder,
        ILogger<PhysicalProcessService>? logger = null) {
        _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<ProcessResult> ExecuteAsync(ProcessOptions options, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(options);

        var psi = _builder.Build(options);

        var argsDisplay = ComputeArgsDisplay(options.ArgumentList, options.Arguments);
        _logger?.LogDebug("[Process] 执行: {FileName} {Arguments}", options.FileName, argsDisplay);

        using var process = StartProcess(psi, options.FileName);

        // TASK071-D1 — 写入 stdin（对齐基准 hooks.ts stdin.write(jsonInput) + stdin.end()）
        if (options.StandardInput is not null) {
            await process.StandardInput.WriteAsync(options.StandardInput.AsMemory(), ct).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            process.StandardInput.Close();
        }

        var sw = Stopwatch.StartNew();

        var stdoutTask = options.RedirectStandardOutput
            ? process.StandardOutput.ReadToEndAsync(ct)
            : Task.FromResult(string.Empty);
        var stderrTask = options.RedirectStandardError
            ? process.StandardError.ReadToEndAsync(ct)
            : Task.FromResult(string.Empty);

        if (await WaitForExitAsync(process, options.TimeoutMs, ct).ConfigureAwait(false))
            return CreateTimeoutResult(sw.Elapsed);

        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);

        _logger?.LogDebug("[Process] 完成: PID={Id}, exitCode={ExitCode}, time={Ms}ms", process.Id, process.ExitCode, sw.ElapsedMilliseconds);

        return new ProcessResult {
            ExitCode = process.ExitCode,
            StandardOutput = await stdoutTask.ConfigureAwait(false),
            StandardError = await stderrTask.ConfigureAwait(false),
            ExecutionTime = sw.Elapsed
        };
    }

    private System.Diagnostics.Process StartProcess(System.Diagnostics.ProcessStartInfo psi, string fileName) {
        System.Diagnostics.Process? startedProcess;
        try {
            startedProcess = System.Diagnostics.Process.Start(psi);
        } catch (Exception startEx) {
            _logger?.LogDebug(startEx, "[Process] 启动失败: {FileName}", fileName);
            throw;
        }
        return startedProcess ?? throw new InvalidOperationException($"[INF014] 无法启动进程: {fileName}");
    }

    private async Task<bool> WaitForExitAsync(System.Diagnostics.Process process, int? timeoutMs, CancellationToken ct) {
        if (timeoutMs is > 0) {
            using var cts = TimeoutHelper.CreateLinkedTimeout(ct, TimeSpan.FromMilliseconds(timeoutMs.Value));
            try {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                _logger?.LogDebug("[Process] 超时, 终止 PID={Id}", process.Id);
                process.Kill();
                return true;
            }
        } else {
            try {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                try { process.Kill(); } catch (Exception killEx) { _logger?.LogDebug(killEx, "[Process] 取消后杀进程失败: PID={Id}", process.Id); }
                throw;
            }
        }
        return false;
    }

    /// <inheritdoc/>
    public Task<IInteractiveProcess> StartInteractiveAsync(InteractiveProcessOptions options, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(options);

        var psi = _builder.BuildInteractive(options);

        var argsDisplay = ComputeArgsDisplay(options.ArgumentList, options.Arguments);
        _logger?.LogDebug("[Process] 启动交互式进程: {FileName} {Arguments}", options.FileName, argsDisplay);

        var process = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException($"[INF015] 无法启动交互式进程: {options.FileName}");

        if (options.RedirectStandardError)
            process.BeginErrorReadLine();

        var interactive = new PhysicalInteractiveProcess(process, _logger);
        return Task.FromResult<IInteractiveProcess>(interactive);
    }

    /// <inheritdoc/>
    public async Task<bool> OpenAsync(string path, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try {
            using var process = System.Diagnostics.Process.Start(_builder.BuildShellOpen(path));
            return process != null;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[Process] 打开失败: {Path}", path);
            return false;
        }
    }

    /// <inheritdoc/>
    public async Task<string?> FindExecutableAsync(string name, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var cmd = OperatingSystem.IsWindows() ? "where" : "which";
        try {
            var result = await ExecuteAsync(new ProcessOptions {
                FileName = cmd,
                Arguments = name,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                TimeoutMs = 5000
            }, ct).ConfigureAwait(false);

            if (!result.Success) return null;

            var output = result.StandardOutput.Trim();

            if (OperatingSystem.IsWindows()) {
                var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(static line => line.Trim())
                    .Where(static line => line.Length > 0 && !line.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                // CreateProcess 只能直接启动 .exe；where 会同时列出无扩展名脚本（npm）与 .cmd 垫片，
                // 优先返回可直接启动的形态，找不到再退回 .cmd/.bat（由调用方决定是否需要 ComSpec）
                return lines.FirstOrDefault(static line => line.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    ?? lines.FirstOrDefault(static line => line.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || line.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
                    ?? lines.FirstOrDefault();
            }

            return string.IsNullOrWhiteSpace(output) ? null : output.Split('\n')[0].Trim();
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "[Process] 查找可执行文件失败: {Name}", name);
            return null;
        }
    }

    /// <inheritdoc/>
    public bool IsProcessRunning(string processName) {
        try {
            return System.Diagnostics.Process.GetProcessesByName(processName).Length > 0;
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "[Process] 检查进程运行状态失败: {ProcessName}", processName);
            return false;
        }
    }

    /// <summary>
    /// 计算参数显示字符串:ArgumentList 非空时用空格 join,否则回退到 Arguments。
    /// <para>纯计算:ExecuteAsync 和 StartInteractiveAsync 共用,消除重复(对齐 AGENTS.md "提取重复为 LINQ 链式")。</para>
    /// </summary>
    /// <param name="argumentList">参数化列表(优先)。</param>
    /// <param name="arguments">参数字符串(回退)。</param>
    /// <returns>用于日志显示的参数字符串。</returns>
    internal static string ComputeArgsDisplay(IReadOnlyList<string> argumentList, string arguments) {
        return argumentList is { Count: > 0 }
            ? string.Join(' ', argumentList)
            : arguments;
    }

    /// <summary>
    /// 构造超时结果:ExitCode=-1,StandardError="进程执行超时"。
    /// <para>纯计算:ExecuteAsync 超时分支共用,便于独立测试超时结果结构。</para>
    /// </summary>
    /// <param name="elapsed">已执行时长。</param>
    /// <returns>超时 ProcessResult。</returns>
    internal static ProcessResult CreateTimeoutResult(TimeSpan elapsed) {
        return new ProcessResult {
            ExitCode = -1,
            StandardOutput = string.Empty,
            StandardError = "进程执行超时",
            ExecutionTime = elapsed
        };
    }

    /// <summary>
    /// 物理交互式进程实现 — 包装 System.Diagnostics.Process，提供标准输入/输出流和错误数据事件
    /// </summary>
    private sealed class PhysicalInteractiveProcess : IInteractiveProcess {
        private readonly System.Diagnostics.Process _process;
        private readonly ILogger? _logger;

        /// <summary>
        /// 构造物理交互式进程包装
        /// </summary>
        /// <param name="process">底层进程实例</param>
        /// <param name="logger">日志记录器（可选）</param>
        public PhysicalInteractiveProcess(System.Diagnostics.Process process, ILogger? logger) {
            _process = process;
            _logger = logger;
            // 用 Console 编码对齐系统代码页 — 中文 Windows 默认 GBK/CP936，chcp 65001 后 UTF-8
            StandardInput = new StreamWriter(_process.StandardInput.BaseStream, Console.InputEncoding) { AutoFlush = true };
            StandardOutput = new StreamReader(_process.StandardOutput.BaseStream, Console.OutputEncoding);
            _process.ErrorDataReceived += OnProcessErrorData;
        }

        private void OnProcessErrorData(object? sender, System.Diagnostics.DataReceivedEventArgs e) {
            if (e.Data != null) ErrorDataReceived?.Invoke(this, e.Data);
        }

        /// <inheritdoc/>
        public StreamWriter StandardInput { get; }

        /// <inheritdoc/>
        public StreamReader StandardOutput { get; }

        /// <inheritdoc/>
        public int Id => _process.Id;

        /// <inheritdoc/>
        public bool HasExited {
            get {
                try { return _process.HasExited; } catch { return true; }
            }
        }

        /// <inheritdoc/>
        public int ExitCode => _process.HasExited ? _process.ExitCode : -1;

        /// <inheritdoc/>
        public event EventHandler<string>? ErrorDataReceived;

        /// <inheritdoc/>
        public Task WaitForExitAsync(CancellationToken ct = default)
            => _process.WaitForExitAsync(ct);

        /// <inheritdoc/>
        public void Kill() {
            try { _process.Kill(); } catch (Exception ex) { _logger?.LogDebug(ex, "[Process] 终止进程失败: PID={Id}", _process.Id); }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() {
            try {
                if (!_process.HasExited)
                    _process.Kill();
            } catch (Exception ex) { _logger?.LogDebug(ex, "[Process] Dispose时终止进程失败: PID={Id}", _process.Id); }

            StandardInput.Dispose();
            StandardOutput.Dispose();
            _process.ErrorDataReceived -= OnProcessErrorData;
            _process.Dispose();

            return ValueTask.CompletedTask;
        }
    }
}