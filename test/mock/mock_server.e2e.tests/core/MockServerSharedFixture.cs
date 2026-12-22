namespace MockServer.E2E.Tests.Core;

/// <summary>
/// 共享 MockServer 进程的 xUnit ICollectionFixture — 所有 E2E 测试复用同一个 MockServer 进程和端口。
/// 每个测试前通过 ReplaceScriptAsync 加载自己的脚本,避免每个测试启动/关闭进程的开销和端口浪费。
/// 同一 Collection 内的测试串行执行(xUnit 默认),保证脚本不被并发消费干扰。
/// </summary>
public sealed class MockServerSharedFixture : IAsyncLifetime {
    private readonly IFileSystem _fs;
    private Process? _mockServerProcess;
    private int _port;
    private readonly SemaphoreSlim _replaceLock = new(1, 1);
    private DataReceivedEventHandler? _onOutput;
    private DataReceivedEventHandler? _onError;

    /// <summary>共享 MockServer 的基础 URL (http://localhost:{port})。</summary>
    public string BaseUrl => $"http://localhost:{_port}";

    /// <summary>共享 MockServer 的端口。</summary>
    public int Port => _port;

    /// <summary>是否已初始化成功。</summary>
    public bool IsReady => _mockServerProcess is not null && !_mockServerProcess.HasExited && _port > 0;

    public MockServerSharedFixture() {
        _fs = new IO.FileSystem.PhysicalFileSystem();
    }

    public async Task InitializeAsync() {
        var exe = ResolveMockServerPath();
        var configPath = await WriteEmptyConfigAsync();

        var startInfo = new ProcessStartInfo {
            FileName = exe,
            Arguments = $"--config \"{configPath}\" --port 0 --no-open-browser",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory
        };

        _mockServerProcess = new Process { StartInfo = startInfo };
        var readyTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string readyMarker = "[OpenAI.MockServer] Server started, URL=";

        _onOutput = (_, e) => {
            if (string.IsNullOrEmpty(e.Data)) return;
            // 诊断开关：JCC_E2E_MOCK_LOG=1 时把 MockServer 的请求/脚本替换日志转发到测试输出，
            // 用于定位「MockServer 脚本轮次与 jcc 请求错位」类问题。默认关闭避免日志膨胀。
            if (Environment.GetEnvironmentVariable("JCC_E2E_MOCK_LOG") == "1")
                Console.WriteLine($"[MockServer:OUT] {e.Data}");
            var idx = e.Data.IndexOf(readyMarker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) {
                var urlPart = e.Data[(idx + readyMarker.Length)..].Trim();
                var match = Regex.Match(urlPart, @":(\d+)/?");
                if (match.Success && int.TryParse(match.Groups[1].Value, out var port))
                    readyTcs.TrySetResult(port);
            }
        };
        _onError = (_, e) => {
            if (!string.IsNullOrEmpty(e.Data))
                Console.Error.WriteLine($"[MockServer] {e.Data}");
        };

        _mockServerProcess.OutputDataReceived += _onOutput;
        _mockServerProcess.ErrorDataReceived += _onError;

        if (!_mockServerProcess.Start())
            throw new InvalidOperationException("[GEN040] 无法启动共享 MockServer 进程");

        _mockServerProcess.BeginOutputReadLine();
        _mockServerProcess.BeginErrorReadLine();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try {
            _port = await readyTcs.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        } catch (OperationCanceledException) {
            throw new InvalidOperationException("[GEN041] 等待共享 MockServer 就绪超时(60s)");
        }
    }

    /// <summary>
    /// 动态替换 MockServer 脚本 — 通过 POST /__control__/replace_script 端点加载新脚本。
    /// 线程安全:用 SemaphoreSlim 串行化替换操作,避免并发替换竞争。
    /// </summary>
    public async Task ReplaceScriptAsync(string configJson, CancellationToken ct = default) {
        if (!IsReady)
            throw new InvalidOperationException("[GEN042] 共享 MockServer 未就绪");

        await _replaceLock.WaitAsync(ct).ConfigureAwait(true);
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var content = new StringContent(configJson, Encoding.UTF8, "application/json");
            var response = await http.PostAsync($"{BaseUrl}/__control__/replace_script", content, ct).ConfigureAwait(true);
            response.EnsureSuccessStatusCode();
        } finally {
            _replaceLock.Release();
        }
    }

    public async Task DisposeAsync() {
        if (_mockServerProcess is not null) {
            if (_onOutput is not null)
                _mockServerProcess.OutputDataReceived -= _onOutput;
            if (_onError is not null)
                _mockServerProcess.ErrorDataReceived -= _onError;

            if (!_mockServerProcess.HasExited) {
                try {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                    await http.GetAsync($"{BaseUrl}/shutdown", CancellationToken.None).ConfigureAwait(true);
                } catch (Exception ex) {
                    Console.Error.WriteLine($"[MockServer] shutdown 失败: {ex.Message}");
                    try { KillMockServerProcess(); } catch (Exception ex2) {
                        Console.Error.WriteLine($"[MockServer] kill 失败: {ex2.Message}");
                    }
                }
                _mockServerProcess.WaitForExit(5000);
            }
            _mockServerProcess.Dispose();
        }
        _replaceLock.Dispose();
    }

    private void KillMockServerProcess() {
        if (_mockServerProcess is not null && !_mockServerProcess.HasExited)
            _mockServerProcess.Kill(entireProcessTree: true);
    }

    private async Task<string> WriteEmptyConfigAsync() {
        var configDir = _fs.CombinePath(Path.GetTempPath(), $"jcc_shared_mock_{Guid.NewGuid():N}");
        _fs.CreateDirectory(configDir);
        var configPath = _fs.CombinePath(configDir, "mockserver.json");
        var configJson = """
        {
          "port": 0,
          "default_response": "(shared mock server - script not loaded)",
          "scripted_turns": []
        }
        """;
        await _fs.WriteAllTextAsync(configPath, configJson).ConfigureAwait(true);
        return configPath;
    }

    private string ResolveMockServerPath() {
        var dir = AppContext.BaseDirectory;
        while (dir is not null) {
            var candidate = _fs.CombinePath(dir, "artifacts", "bin", "OpenAI.MockServer");
            if (_fs.DirectoryExists(candidate)) {
                var exeName = OperatingSystem.IsWindows() ? "JoinCode.OpenAI.MockServer.exe" : "JoinCode.OpenAI.MockServer";
                var exe = _fs.GetFiles(candidate, exeName, SearchOption.AllDirectories)
                    .OrderByDescending(p => p.Contains("Release"))
                    .FirstOrDefault();
                if (exe is null)
                    throw new FileNotFoundException("MockServer exe 未编译", candidate);
                return exe;
            }
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }
        throw new InvalidOperationException("未找到 artifacts/bin/OpenAI.MockServer 目录");
    }
}

/// <summary>
/// xUnit 集合定义 — 每个 Collection 拥有独立的 MockServerSharedFixture 实例（独立进程/端口）。
/// <para>
/// xUnit 的并行单位是 Collection：同一 Collection 内的测试类严格串行。
/// 全量 E2E 曾有 300+ 用例挤在单个 Collection 里串行执行，单次全量需要数十分钟。
/// 按用例量拆成多个 Collection 后，xUnit 可在 maxParallelThreads 范围内并行调度，
/// 每个 Collection 各自启动一个 MockServer 进程（端口 0 自动分配），脚本状态互不干扰。
/// </para>
/// </summary>
[CollectionDefinition("MockServerShared")]
public sealed class MockServerSharedCollection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 2 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared2")]
public sealed class MockServerShared2Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 3 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared3")]
public sealed class MockServerShared3Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 4 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared4")]
public sealed class MockServerShared4Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 5 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared5")]
public sealed class MockServerShared5Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 6 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared6")]
public sealed class MockServerShared6Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 7 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared7")]
public sealed class MockServerShared7Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 8 — 独立 MockServer 实例。</summary>
[CollectionDefinition("MockServerShared8")]
public sealed class MockServerShared8Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 9 — DualRole 对话 A 组，共享 MockServer 省去逐用例进程启动/关闭。</summary>
[CollectionDefinition("MockServerShared9")]
public sealed class MockServerShared9Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>并行分组 10 — DualRole 对话 B 组，共享 MockServer 省去逐用例进程启动/关闭。</summary>
[CollectionDefinition("MockServerShared10")]
public sealed class MockServerShared10Collection : ICollectionFixture<MockServerSharedFixture> { }

/// <summary>
/// 子代理事件集合 — 组内串行、与其他 Collection 并行。
/// <para>
/// 该集合的测试在进程内创建 GUI 引擎会话并修改进程级环境变量，组内必须串行；
/// 但每个用例的 EnvVarScope 已补齐 JCC_SKIP_* / JCC_APP_DATA_FOLDER / JCC_PLUGINS_FILE，
/// 子进程 E2E 的 JccEnvBuilder 又逐项显式覆盖同名变量，因此与其他 Collection 并行不再相互污染。
/// 原 DisableParallelization=true 让 46s 的子代理用例成为全量套件的独占尾巴，现放开。
/// </para>
/// </summary>
[CollectionDefinition("SubAgentEventSerial")]
public sealed class SubAgentEventSerialCollection { }
