namespace JoinCode.App.Protocol;

/// <summary>
/// 跨 exe 协议发现执行器（ADR 0271 / TASK424 P7）— 只探测 jcc.yaml `discovery.exes` 声明的
/// 同目录兄弟 exe，无 shell 执行 `--jcc-schema`，超时/非 0/解析失败只降级为不可用项不抛错。
/// </summary>
internal static class ProtocolDiscoveryRunner {
    private const int ProbeCutoffMs = 2500;

    /// <summary>枚举全部声明的兄弟 exe 并汇总协议摘要（按 hosting 协议声明顺序）。</summary>
    public static async Task<PeerExeView[]> DiscoverAsync(JccProtocol host) {
        var names = host.Discovery?.Exes ?? [];
        var peers = new PeerExeView[names.Length];
        for (var i = 0; i < names.Length; i++) {
            var probe = await ProbeAsync(host, names[i]).ConfigureAwait(false);
            peers[i] = probe.View;
        }
        return peers;
    }

    /// <summary>按名称加载目标 exe 协议（仅允许 discovery.exes 声明项）；不可用返回 null。</summary>
    public static async Task<JccProtocol?> LoadPeerProtocolAsync(JccProtocol host, string peerKey) {
        var probe = await ProbeAsync(host, peerKey).ConfigureAwait(false);
        return probe.Item2;
    }

    private static async Task<(PeerExeView View, JccProtocol? Protocol)> ProbeAsync(JccProtocol host, string peerKey) {
        var declared = (host.Discovery?.Exes ?? []).Any(item => string.Equals(item, peerKey, StringComparison.OrdinalIgnoreCase));
        if (!declared)
            return (ProtocolDiscoveryProjector.Unavailable(peerKey, string.Empty, "未在 discovery.exes 声明"), null);
        var binaryFile = ResolveBinaryPath(peerKey);
        if (binaryFile is null)
            return (ProtocolDiscoveryProjector.Unavailable(peerKey, string.Empty, "可执行文件不存在"), null);
        var run = await RunSchemaAsync(binaryFile).ConfigureAwait(false);
        if (run.Error is not null)
            return (ProtocolDiscoveryProjector.Unavailable(peerKey, binaryFile, run.Error), null);
        try {
            var protocol = JccProtocolJson.Parse(run.StandardOut);
            return (ProtocolDiscoveryProjector.FromProtocol(protocol, binaryFile), protocol);
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
            return (ProtocolDiscoveryProjector.Unavailable(peerKey, binaryFile, "协议 JSON 解析失败: " + ex.Message), null);
        }
    }

    private static string? ResolveBinaryPath(string binaryName) {
        var directory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        var fileName = OperatingSystem.IsWindows() ? binaryName + ".exe" : binaryName;
        var candidate = Path.Combine(directory, fileName);
        return File.Exists(candidate) ? candidate : null;
    }

    private static async Task<ProbeOutput> RunSchemaAsync(string binaryFile) {
        var info = new ProcessStartInfo {
            FileName = binaryFile,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add(ProtocolEntry.SchemaFlag);
        var process = new Process { StartInfo = info };
        try {
            if (!process.Start())
                return ProbeOutput.Failed("目标 exe 启动失败");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(ProbeCutoffMs);
            try {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                TryKill(process);
                return ProbeOutput.Failed("读取目标协议超时");
            }
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return process.ExitCode == 0
                ? new ProbeOutput { StandardOut = stdout, StandardError = stderr }
                : ProbeOutput.Failed($"目标 exe --jcc-schema exit={process.ExitCode}: {FirstLine(stderr)}");
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) {
            return ProbeOutput.Failed("目标 exe 读取协议失败: " + ex.Message);
        } finally {
            process.Dispose();
        }
    }

    private static string FirstLine(string text) {
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return line.Length <= 160 ? line : line[..160];
    }

    private static void TryKill(Process process) {
        try {
            process.Kill(entireProcessTree: true);
        } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
            Console.Error.WriteLine("目标 exe 超时终止失败: " + ex.Message);
        }
    }

    private sealed class ProbeOutput {
        /// <summary>目标 exe 标准输出。</summary>
        public string StandardOut { get; init; } = "";

        /// <summary>目标 exe 标准错误。</summary>
        public string StandardError { get; init; } = "";

        /// <summary>读取失败原因（成功时为 null）。</summary>
        public string? Error { get; init; }

        /// <summary>构造失败输出。</summary>
        /// <param name="error">失败原因。</param>
        public static ProbeOutput Failed(string error) => new() { Error = error };
    }
}
