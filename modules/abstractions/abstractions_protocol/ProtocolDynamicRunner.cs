namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 协议动态候选源执行器（ADR 0271 / TASK424 P4 / TASK425 P16）— L0 共享实现：
/// 白名单校验 + 无 shell 逐参数 + 超时强杀进程树 + 非 0 退出/解析失败降级为空候选。
/// 兄弟 exe 本地 <c>--jcc-complete</c> 与宿主跨 exe 补全共用同一执行器，不在应用层各写一份。
/// </summary>
public static class ProtocolDynamicRunner {
    private const int MaxCutoffMs = 30000;
    private const int DefaultCutoffMs = 2000;

    /// <summary>异步执行动态候选源（供协议补全异步入口 await 调用）。</summary>
    public static Task<CompletionOutcome> ResolveAsync(JccProtocol protocol, DynamicSource source) {
        var runner = (source.Runner ?? string.Empty).Trim();
        if (runner.Length == 0)
            return Task.FromResult(CompletionOutcome.DegradedOutcome("动态候选源缺少命令"));
        var baseName = System.IO.Path.GetFileName(runner);
        var allowed = protocol.Completion?.AllowedCommands ?? [];
        var permitted = allowed.Any(item =>
            string.Equals(item, baseName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item + ".exe", baseName, StringComparison.OrdinalIgnoreCase));
        if (!permitted)
            return Task.FromResult(CompletionOutcome.DegradedOutcome("动态候选源不在协议白名单: " + runner));

        var executable = IsCurrentExe(baseName) ? (Environment.ProcessPath ?? runner) : runner;
        var timeout = source.CutoffMs > 0 ? source.CutoffMs : (protocol.Completion?.DefaultCutoffMs ?? DefaultCutoffMs);
        timeout = Math.Clamp(timeout, 1, MaxCutoffMs);

        var info = new System.Diagnostics.ProcessStartInfo {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in source.Args ?? [])
            info.ArgumentList.Add(arg);

        return RunAsync(info, timeout, source.Parser);
    }

    /// <summary>
    /// 同步执行动态候选源（兄弟 exe 同步协议入口使用）。
    /// style-allow: sync-block — 命令行补全短进程内同步入口契约，异步值由 <see cref="ResolveAsync"/> 提供。
    /// </summary>
    public static CompletionOutcome Resolve(JccProtocol protocol, DynamicSource source) =>
        ResolveAsync(protocol, source).GetAwaiter().GetResult();

    private static async Task<CompletionOutcome> RunAsync(
        System.Diagnostics.ProcessStartInfo info, int cutoffMs, DynamicParser parser) {
        System.Diagnostics.Process? process = null;
        try {
            process = System.Diagnostics.Process.Start(info);
            if (process is null)
                return CompletionOutcome.DegradedOutcome("动态候选源启动失败: " + info.FileName);
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(cutoffMs);
            try {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                TryKill(process);
                return CompletionOutcome.DegradedOutcome("动态候选源超时 (" + cutoffMs + "ms)");
            }
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
                return CompletionOutcome.DegradedOutcome("动态候选源退出码 " + process.ExitCode);
            return Parse(parser, stdout);
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
            return CompletionOutcome.DegradedOutcome("动态候选源执行失败: " + ex.Message);
        } finally {
            process?.Dispose();
        }
    }

    private static bool IsCurrentExe(string baseName) {
        var current = Environment.ProcessPath is { } processPath ? System.IO.Path.GetFileName(processPath) : string.Empty;
        return string.Equals(baseName, "jcc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(baseName, "jcc.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(baseName, current, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryKill(System.Diagnostics.Process process) {
        try {
            process.Kill(entireProcessTree: true);
        } catch (InvalidOperationException ex) {
            Console.Error.WriteLine("动态候选源终止失败: " + ex.Message);
        }
    }

    private static CompletionOutcome Parse(DynamicParser parser, string output) {
        if (parser == DynamicParser.Json) {
            try {
                var values = RelaxedJsonSerializer.Deserialize<string[]>(output, JccProtocolJsonContext.Default);
                return values is null
                    ? CompletionOutcome.DegradedOutcome("动态候选源 JSON 解析为空")
                    : CompletionOutcome.Ok(values.Where(static v => !string.IsNullOrWhiteSpace(v)).Select(static v => v.Trim()));
            } catch (JsonException ex) {
                return CompletionOutcome.DegradedOutcome("动态候选源 JSON 解析失败: " + ex.Message);
            }
        }
        if (parser == DynamicParser.ObjectIds && output.TrimStart().StartsWith('{')) {
            try {
                var view = RelaxedJsonSerializer.Deserialize<ObjectListView>(output, JccProtocolJsonContext.Default);
                if (view is not null)
                    return CompletionOutcome.Ok(view.Items.Where(static i => !string.IsNullOrWhiteSpace(i.ObjectId)).Select(static i => i.ObjectId));
            } catch (JsonException ex) {
                // 非 JSON 输出时退回按行解析 objectId 列表。
                Console.Error.WriteLine("动态候选源 objectIds JSON 解析失败，退回按行解析: " + ex.Message);
            }
        }
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parser == DynamicParser.Csv) {
            return CompletionOutcome.Ok(lines.Select(static line => {
                var comma = line.IndexOf(',');
                return (comma >= 0 ? line[..comma] : line).Trim();
            }).Where(static v => v.Length > 0));
        }
        return CompletionOutcome.Ok(lines);
    }
}
