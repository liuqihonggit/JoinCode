namespace Guard.Tests.Security.Sandbox;

/// <summary>
/// TASK367：补齐 TASK366 未验证的 IPC 超时分支 — 用假卫星进程（不发执行响应）让宿主侧超时确定发生，
/// 验证「总开关+子开关」三档下 IPC 超时处置：开=杀卫星并 ForceStopped，关=旧语义 TimedOut 且不杀卫星。
/// </summary>
[Collection("sandbox-timeout-guard")]
public sealed class SandboxIpcTimeoutTests : IDisposable {
    private const string MasterEnv = "JCC_SANDBOX_TIMEOUT_GUARD";
    private const string AutoStopEnv = "JCC_SANDBOX_TIMEOUT_AUTO_STOP";
    private const string GraceEnv = "JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS";

    private readonly string? _oldMaster = Environment.GetEnvironmentVariable(MasterEnv);
    private readonly string? _oldAutoStop = Environment.GetEnvironmentVariable(AutoStopEnv);
    private readonly string? _oldGrace = Environment.GetEnvironmentVariable(GraceEnv);
    private int _disposed;

    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        Environment.SetEnvironmentVariable(MasterEnv, _oldMaster);
        Environment.SetEnvironmentVariable(AutoStopEnv, _oldAutoStop);
        Environment.SetEnvironmentVariable(GraceEnv, _oldGrace);
    }

    private static SandboxExecutionOptions OneSecondOptions() => new() {
        TimeoutPreset = SandboxExecutionTimeout.Custom,
        CustomTimeoutSeconds = 1,
    };

    private static async Task<(SandboxManager Manager, Core.Security.Sandbox.Ipc.SandboxIpcClient Client, FakeInteractiveProcess Process)> CreateIpcManagerAsync() {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.GetCurrentDirectory()).Returns(Path.GetTempPath());
        var fake = new FakeInteractiveProcess();
        var processService = new Mock<IProcessService>();
        processService.Setup(p => p.StartInteractiveAsync(It.IsAny<InteractiveProcessOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(fake);
        var client = new Core.Security.Sandbox.Ipc.SandboxIpcClient(processService.Object, fs.Object);
        await client.StartAsync("fake-satellite");
        var manager = new SandboxManager([], fs.Object, client);
        return (manager, client, fake);
    }

    [Fact]
    public async Task IpcTimeout_GuardOn_KillsSatelliteAndReturnsForceStopped() {
        Environment.SetEnvironmentVariable(MasterEnv, "1");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        Environment.SetEnvironmentVariable(GraceEnv, "60000");
        var (manager, client, fake) = await CreateIpcManagerAsync();
        await using var managerScope = manager;
        try {
            var result = await manager.ExecuteInSandboxAsync("echo hi", OneSecondOptions());

            result.State.Should().Be(SandboxExecutionState.ForceStopped);
            fake.KillCount.Should().Be(1, "开态 IPC 超时必须终止卫星进程，不能把命令留成孤儿");
            result.ErrorMessage.Should().Contain("已终止沙箱卫星进程");
        } finally {
            await client.DisposeAsync();
            await fake.DisposeAsync();
        }
    }

    [Fact]
    public async Task IpcTimeout_GuardOff_KeepsTimedOutWithoutKillingSatellite() {
        Environment.SetEnvironmentVariable(MasterEnv, "0");
        Environment.SetEnvironmentVariable(AutoStopEnv, "1");
        Environment.SetEnvironmentVariable(GraceEnv, "60000");
        var (manager, client, fake) = await CreateIpcManagerAsync();
        await using var managerScope = manager;
        try {
            var result = await manager.ExecuteInSandboxAsync("echo hi", OneSecondOptions());

            result.State.Should().Be(SandboxExecutionState.TimedOut, "TASK366 遗留 ⚠️ 关态分支：总开关关闭回退旧语义只告知超时");
            fake.KillCount.Should().Be(0, "关态不得终止卫星进程");
            result.ErrorMessage.Should().BeNull();
        } finally {
            await client.DisposeAsync();
            await fake.DisposeAsync();
        }
    }

    [Fact]
    public async Task IpcTimeout_AutoStopOff_KeepsTimedOutWithoutKillingSatellite() {
        Environment.SetEnvironmentVariable(MasterEnv, "1");
        Environment.SetEnvironmentVariable(AutoStopEnv, "0");
        Environment.SetEnvironmentVariable(GraceEnv, "60000");
        var (manager, client, fake) = await CreateIpcManagerAsync();
        await using var managerScope = manager;
        try {
            var result = await manager.ExecuteInSandboxAsync("echo hi", OneSecondOptions());

            result.State.Should().Be(SandboxExecutionState.TimedOut, "总开关开、子开关关时回退旧语义");
            fake.KillCount.Should().Be(0, "子开关关闭不得终止卫星进程");
            result.ErrorMessage.Should().BeNull();
        } finally {
            await client.DisposeAsync();
            await fake.DisposeAsync();
        }
    }

    /// <summary>
    /// 假卫星进程 — 标准输出永不主动回执行响应（宿主 1s 超时必然先到），
    /// 只在收到 shutdown 请求时回一条应答，保证 DisposeAsync 不空等 60s 客户端窗口。
    /// </summary>
    private sealed class FakeInteractiveProcess : IInteractiveProcess {
        private readonly QueueReadStream _stdout = new();
        private int _killCount;

        public FakeInteractiveProcess() {
            StandardInput = new StreamWriter(new RespondingStream(_stdout)) { AutoFlush = true };
            StandardOutput = new StreamReader(_stdout);
        }

        public int KillCount => Volatile.Read(ref _killCount);

        public StreamWriter StandardInput { get; }

        public StreamReader StandardOutput { get; }

        /// <summary>不存在的 PID：KillSatelliteProcess 走 System.Diagnostics 取句柄失败的 ArgumentException 分支，改调 Kill()。</summary>
        public int Id => 4_000_000;

        public bool HasExited { get; private set; }

        public int ExitCode => 0;

        public Task WaitForExitAsync(CancellationToken ct = default) => Task.CompletedTask;

        public void Kill() {
            Interlocked.Increment(ref _killCount);
            HasExited = true;
            _stdout.Complete();
        }

        public event EventHandler<string>? ErrorDataReceived { add { } remove { } }

        public ValueTask DisposeAsync() {
            StandardInput.Dispose();
            StandardOutput.Dispose();
            _stdout.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>把写入的 JSON 行转成假卫星应答 — 只回复 shutdown 请求，执行请求保持沉默。</summary>
    private sealed class RespondingStream : Stream {
        private readonly QueueReadStream _stdout;
        private string _pending = string.Empty;

        public RespondingStream(QueueReadStream stdout) => _stdout = stdout;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => OnText(System.Text.Encoding.UTF8.GetString(buffer, offset, count));

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
            OnText(System.Text.Encoding.UTF8.GetString(buffer.Span));
            return ValueTask.CompletedTask;
        }

        private void OnText(string text) {
            _pending += text;
            while (true) {
                var newline = _pending.IndexOf('\n');
                if (newline < 0)
                    return;
                var line = _pending[..newline].Trim();
                _pending = _pending[(newline + 1)..];
                if (!line.Contains("shutdown", StringComparison.OrdinalIgnoreCase))
                    continue;
                var match = System.Text.RegularExpressions.Regex.Match(
                    line, "\"RequestId\"\\s*:\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var requestId = match.Success ? match.Groups[1].Value : "0";
                var response = new JoinCode.Abstractions.Security.Sandbox.Ipc.SandboxIpcResponse {
                    Type = "shutdown_ack",
                    RequestId = RequestId.From(requestId),
                    Success = true,
                };
                var json = JsonSerializer.Serialize(response, JoinCode.Abstractions.Security.Sandbox.Ipc.SandboxIpcJsonContext.Default.SandboxIpcResponse);
                _stdout.Push(json + "\n");
            }
        }
    }

    /// <summary>可阻塞读取的标准输出流 — 无数据时挂起，Kill/Complete 后返回 EOF。</summary>
    private sealed class QueueReadStream : Stream {
        private readonly BlockingCollection<byte[]> _chunks = new();
        private byte[]? _current;
        private int _offset;

        public void Push(string text) => _chunks.Add(System.Text.Encoding.UTF8.GetBytes(text));

        public void Complete() {
            if (!_chunks.IsAddingCompleted)
                _chunks.CompleteAdding();
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => ReadCore(buffer.AsSpan(offset, count), CancellationToken.None);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.Run(() => ReadCore(buffer.AsSpan(offset, count), cancellationToken), cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Task.Run(() => ReadCore(buffer.Span, cancellationToken), cancellationToken));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) {
            if (disposing)
                _chunks.Dispose();
            base.Dispose(disposing);
        }

        private int ReadCore(Span<byte> buffer, CancellationToken ct) {
            while (true) {
                ct.ThrowIfCancellationRequested();
                if (_current is not null && _offset < _current.Length) {
                    var count = Math.Min(buffer.Length, _current.Length - _offset);
                    _current.AsSpan(_offset, count).CopyTo(buffer);
                    _offset += count;
                    return count;
                }
                try {
                    _current = _chunks.Take(ct);
                    _offset = 0;
                } catch (InvalidOperationException) {
                    return 0;
                }
            }
        }
    }
}