namespace JoinCode.PerceptionDaemon;

/// <summary>单次 watch 条件评估结果。</summary>
internal readonly record struct WatchProbeResult(bool Met, string Reason);

/// <summary>
/// watch 只读探测 — 文件/进程/Git 条件；不接受任意 shell 命令，避免把感知进程变成执行面。
/// </summary>
internal sealed class PerceptionWatchProbe {
    private const int GitTimeoutMs = 2000;
    private const int GitOutputLimit = 256;
    private const int MinContentBuffer = 1024;

    private readonly IFileSystem _fs;

    /// <summary>注入文件系统抽象（测试可换内存实现）。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    internal PerceptionWatchProbe(IFileSystem fileSystem) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _fs = fileSystem;
    }

    /// <summary>投递时抓取基线（file_changed 文件戳 / git_head 当前 HEAD）。</summary>
    /// <param name="kind">条件类型。</param>
    /// <param name="target">目标。</param>
    /// <returns>基线文本；不适用或失败时为空串。</returns>
    internal string CaptureBaseline(string kind, string target) => kind switch {
        PerceptionDaemonWatchKinds.FileChanged => CaptureFileStamp(target),
        PerceptionDaemonWatchKinds.GitHead => RunGit(target, ["rev-parse", "HEAD"]) is { Ok: true } result ? result.Output : string.Empty,
        _ => string.Empty,
    };

    /// <summary>评估一次条件。</summary>
    /// <param name="kind">条件类型。</param>
    /// <param name="target">目标。</param>
    /// <param name="value">匹配文本（file_contains）。</param>
    /// <param name="baseline">投递时基线。</param>
    /// <param name="maxContentBytes">file_contains 最大读取字节数。</param>
    /// <returns>是否达标与原因码。</returns>
    internal WatchProbeResult Evaluate(string kind, string target, string value, string baseline, int maxContentBytes) => kind switch {
        PerceptionDaemonWatchKinds.FileExists => _fs.FileExists(target)
            ? new WatchProbeResult(true, "file-exists")
            : new WatchProbeResult(false, "file-missing"),
        PerceptionDaemonWatchKinds.FileChanged => EvaluateFileChanged(target, baseline),
        PerceptionDaemonWatchKinds.FileContains => EvaluateFileContains(target, value, maxContentBytes),
        PerceptionDaemonWatchKinds.ProcessAlive => IsProcessAlive(target)
            ? new WatchProbeResult(true, "process-alive")
            : new WatchProbeResult(false, "process-not-running"),
        PerceptionDaemonWatchKinds.GitHead => EvaluateGitHead(target, baseline),
        PerceptionDaemonWatchKinds.GitDirty => EvaluateGitDirty(target),
        PerceptionDaemonWatchKinds.HeartbeatStale => EvaluateHeartbeatStale(target, value),
        _ => new WatchProbeResult(false, "unsupported-kind"),
    };

    /// <summary>
    /// 心跳停滞评估（卡死看门狗，ADR 0269 二期）— 文件缺失或最近写入距今超过阈值毫秒即达标。
    /// 注意与 file_changed 语义相反：file_changed 等待「变化发生」，heartbeat_stale 等待「变化停止」。
    /// </summary>
    private WatchProbeResult EvaluateHeartbeatStale(string target, string value) {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var thresholdMs) || thresholdMs <= 0)
            return new WatchProbeResult(false, "invalid-threshold");
        if (!_fs.FileExists(target)) return new WatchProbeResult(true, "heartbeat-missing");
        try {
            var lastWrite = _fs.GetLastWriteTimeUtc(target);
            var staleMs = (long)(DateTime.UtcNow - lastWrite).TotalMilliseconds;
            return staleMs > thresholdMs
                ? new WatchProbeResult(true, $"stale:{staleMs}ms-threshold:{thresholdMs}ms")
                : new WatchProbeResult(false, "fresh");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return new WatchProbeResult(false, $"probe-error:{ex.GetType().Name}");
        }
    }

    private WatchProbeResult EvaluateFileChanged(string target, string baseline) {
        var stamp = CaptureFileStamp(target);
        if (stamp.Length == 0) return new WatchProbeResult(false, "file-missing");
        if (baseline.Length == 0) return new WatchProbeResult(true, "file-created");
        return string.Equals(stamp, baseline, StringComparison.Ordinal)
            ? new WatchProbeResult(false, "unchanged")
            : new WatchProbeResult(true, "file-changed");
    }

    private WatchProbeResult EvaluateFileContains(string target, string value, int maxContentBytes) {
        if (!_fs.FileExists(target)) return new WatchProbeResult(false, "file-missing");
        if (string.IsNullOrEmpty(value)) return new WatchProbeResult(false, "missing-value");
        try {
            using var stream = _fs.CreateStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var limit = Math.Max(MinContentBuffer, maxContentBytes);
            var buffer = new byte[limit];
            var read = stream.Read(buffer, 0, buffer.Length);
            var text = Encoding.UTF8.GetString(buffer, 0, read);
            return text.Contains(value, StringComparison.OrdinalIgnoreCase)
                ? new WatchProbeResult(true, "contains")
                : new WatchProbeResult(false, "not-contains");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return new WatchProbeResult(false, $"read-error:{ex.GetType().Name}");
        }
    }

    private WatchProbeResult EvaluateGitHead(string target, string baseline) {
        var result = RunGit(target, ["rev-parse", "HEAD"]);
        if (!result.Ok || result.Output.Length == 0) return new WatchProbeResult(false, "git-unavailable");
        if (baseline.Length == 0) return new WatchProbeResult(false, "git-baseline-missing");
        if (string.Equals(result.Output, baseline, StringComparison.OrdinalIgnoreCase))
            return new WatchProbeResult(false, "unchanged");
        var shortHead = result.Output[..Math.Min(8, result.Output.Length)];
        return new WatchProbeResult(true, $"git-head:{shortHead}");
    }

    private WatchProbeResult EvaluateGitDirty(string target) {
        var result = RunGit(target, ["status", "--porcelain"]);
        if (!result.Ok) return new WatchProbeResult(false, "git-unavailable");
        return result.Output.Length > 0
            ? new WatchProbeResult(true, "dirty")
            : new WatchProbeResult(false, "clean");
    }

    private string CaptureFileStamp(string target) {
        if (!_fs.FileExists(target)) return string.Empty;
        try {
            var length = _fs.GetFileLength(target);
            var ticks = _fs.GetLastWriteTimeUtc(target).Ticks;
            return string.Concat(length.ToString(CultureInfo.InvariantCulture), ":", ticks.ToString(CultureInfo.InvariantCulture));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            PerceptionDaemonLog.Write($"file stamp failed target={target}: {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }

    private static bool IsProcessAlive(string target) {
        var trimmed = (target ?? string.Empty).Trim();
        if (trimmed.Length == 0) return false;
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) {
            if (pid <= 0) return false;
            try {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) {
                PerceptionDaemonLog.Write($"process probe pid={pid} not running: {ex.GetType().Name}");
                return false;
            }
        }

        var name = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
        var processes = Process.GetProcessesByName(name);
        try {
            foreach (var process in processes) {
                try {
                    if (!process.HasExited) return true;
                } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
                    PerceptionDaemonLog.Write($"process scan skip exited={name}: {ex.GetType().Name}");
                }
            }
            return false;
        } finally {
            foreach (var process in processes) process.Dispose();
        }
    }

    private (bool Ok, string Output) RunGit(string directory, string[] arguments) {
        if (!_fs.DirectoryExists(directory)) return (false, string.Empty);
        var output = new StringBuilder();
        try {
            var startInfo = new ProcessStartInfo {
                FileName = "git",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            startInfo.ArgumentList.Add("-C");
            startInfo.ArgumentList.Add(directory);
            foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, eventArgs) => {
                if (eventArgs.Data is null) return;
                if (output.Length >= GitOutputLimit) return;
                if (output.Length > 0) output.Append('\n');
                output.Append(eventArgs.Data);
            };
            process.ErrorDataReceived += (_, eventArgs) => {
                if (!string.IsNullOrEmpty(eventArgs.Data)) PerceptionDaemonLog.Write($"git stderr: {Clip(eventArgs.Data, 120)}");
            };
            if (!process.Start()) return (false, string.Empty);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(GitTimeoutMs)) {
                try { process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
                    PerceptionDaemonLog.Write($"git kill failed: {ex.GetType().Name}");
                }
                process.WaitForExit();
                return (false, string.Empty);
            }
            process.WaitForExit();
            return process.ExitCode == 0 ? (true, output.ToString().Trim()) : (false, string.Empty);
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) {
            PerceptionDaemonLog.Write($"git probe failed dir={directory}: {ex.GetType().Name}: {ex.Message}");
            return (false, string.Empty);
        }
    }

    private static string Clip(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, Math.Max(1, max - 1)), "…");
}