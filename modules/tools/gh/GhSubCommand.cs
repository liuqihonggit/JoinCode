namespace JoinCode.Gh;

internal static class GhSubCommand {
    /// <summary>
    /// 按工具名直调的选项 —— 给 CLI 节点 exe（jcc-tool-github）用。
    /// <para>存在理由：节点侧的工具名是 <c>gh_issue_list</c>，而本 exe 走 gh 风格的
    /// <c>issue list</c> 解析。若让节点侧自己把名字拆成 group/action，就得复制一份组名表，
    /// 迟早和这里的 KnownGroups 漂移；直调入口让两边共用同一个 GhDispatcher。</para>
    /// </summary>
    internal const string CallToolOption = "--call-tool";

    public static async Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        // 包装器版本: jcc gh --version — 不是 gh 分组，直接返回版本与用法提示
        if (Array.IndexOf(args, "--version") >= 0) {
            var version = typeof(GhSubCommand).Assembly.GetName().Version?.ToString(3) ?? "unknown";
            TerminalHelper.WriteLine($"jcc gh (jcc-gh) {version}");
            TerminalHelper.WriteLine("提示: 可用分组见 jcc gh --help；工具参数见 jcc gh <分组> <action> --help");
            return 0;
        }

        var hasHelp = Array.IndexOf(args, CliArgCliOptionConstants.HelpLongName) >= 0
                    || Array.IndexOf(args, CliArgCliOptionConstants.HelpShortName) >= 0;
        if (hasHelp) {
            var group = FlatSubCommandRouter.GetPositional(args, 0);
            var action = group is not null ? FlatSubCommandRouter.GetPositional(args, 1) : null;
            if (group is not null && action is not null)
                return RenderToolHelp(group, action);
            if (string.Equals(group, "api", StringComparison.OrdinalIgnoreCase))
                return RenderToolHelp("api", "");
            if (group is not null && GhCommandResolver.IsSingleLevelGroup(group))
                return RenderToolHelp(group, "");
            if (group is not null)
                return RenderGroupHelp(group);
            TerminalHelper.WriteLine(GhCommandResolver.Usage);
            return 0;
        }

        var callToolIndex = Array.IndexOf(args, CallToolOption);
        if (callToolIndex > 0) return await CallToolAsync(args, callToolIndex, ct).ConfigureAwait(false);

        var noCache = Array.IndexOf(args, "--no-cache") >= 0;
        var cleanArgs = noCache ? args.Where(a => !string.Equals(a, "--no-cache", StringComparison.Ordinal)).ToArray() : args;
        var resolved = GhCommandResolver.Resolve(cleanArgs, out var resolveError);
        if (resolved is null) {
            TerminalHelper.WriteError(resolveError ?? "gh 命令解析失败");
            return 1;
        }

        if (!ToolName.TryParse(resolved.ToolName, out var resolvedToolName) || !GhDispatcher.ContainsTool(resolvedToolName)) {
            TerminalHelper.WriteError(ToolNotFoundMessage(resolved));
            return 1;
        }

        var parameters = GhDispatcher.GetParams(resolvedToolName);
        var bound = GhArgsBinder.Bind(resolved.Tail, parameters, resolved.ToolName, out var bindError);
        if (bound is null) {
            TerminalHelper.WriteError(bindError ?? "gh 参数绑定失败");
            return 1;
        }

        if (resolved.Json && !bound.ContainsKey("verbosity")) bound["verbosity"] = "2";
        return await InvokeAndOutputAsync(resolved.ToolName, bound, resolved.Json, noCache, ct).ConfigureAwait(false);
    }

    /// <summary>按工具名直接分发 —— 跳过 gh 风格命令解析，参数按同一份 schema 绑定。</summary>
    private static async Task<int> CallToolAsync(string[] args, int index, CancellationToken ct) {
        if (index + 1 >= args.Length) {
            TerminalHelper.WriteError($"{CallToolOption} 需要一个工具名，例如: {CallToolOption} gh_issue_list --repo owner/name");
            return 1;
        }
        var toolName = args[index + 1];
        if (!ToolName.TryParse(toolName, out var parsedToolName) || !GhDispatcher.ContainsTool(parsedToolName)) {
            TerminalHelper.WriteError(UnknownToolMessage(toolName));
            return 1;
        }
        var tail = args[(index + 2)..];
        var json = FlatSubCommandRouter.ShouldOutputJson(args);
        var parameters = GhDispatcher.GetParams(parsedToolName);
        var bound = GhArgsBinder.Bind(tail, parameters, toolName, out var bindError);
        if (bound is null) {
            TerminalHelper.WriteError(bindError ?? "gh 参数绑定失败");
            return 1;
        }
        if (json && !bound.ContainsKey("verbosity")) bound["verbosity"] = "2";
        return await InvokeAndOutputAsync(toolName, bound, json, noCache: false, ct).ConfigureAwait(false);
    }

    private static async Task<int> InvokeAndOutputAsync(
        string toolName, Dictionary<string, string> bound, bool json, bool noCache, CancellationToken ct) {
        // 慢操作心跳:日志下载实测 8~40s,期间 stdout/stderr 全静默,人容易以为挂死。
        using var heartbeat = StartHeartbeat();
        try {
            return await InvokeAndOutputCoreAsync(toolName, bound, json, noCache, ct).ConfigureAwait(false);
        } finally {
            // LSM 缓存的写只有在关闭时才落盘;不关就等于没有缓存 ——
            // 每跑一次 gh run view 都重新下载整份 job 日志(实测 18~30s,缓存 100% miss)。
            GhHost.Shutdown();
        }
    }

    /// <summary>
    /// 慢操作心跳 — 每 2 秒在 stderr 报一次"执行中",只写错误流,不污染 stdout 数据。
    /// <para>交互终端用 \r 原地覆盖成一行;重定向场景(agent/管道/CI)默认静默,
    /// 需要时用 <c>JCC_GH_PROGRESS=1</c> 打开逐行输出。</para>
    /// <para>短命令(缓存命中约 94ms)在第一个 2 秒周期前就结束,不会输出任何内容。</para>
    /// </summary>
    private static IDisposable? StartHeartbeat() {
        var interactive = !Console.IsErrorRedirected;
        var forced = string.Equals(Environment.GetEnvironmentVariable(JccEnvVar.GhProgress.ToValue()), "1", StringComparison.Ordinal);
        if (!interactive && !forced) return null;

        var cts = new CancellationTokenSource();
        var started = Stopwatch.GetTimestamp();
        var inline = interactive;

        _ = Task.Run(async () => {
            var printed = false;
            try {
                while (true) {
                    await Task.Delay(FeatureFlagCatalog.GetTimeSpan("GhSubCommand.DelayMs"), cts.Token).ConfigureAwait(false);
                    var seconds = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                    var message = $"[gh] 执行中... {seconds:F0}s";
                    if (inline) Console.Error.Write($"\r{message}   ");
                    else Console.Error.WriteLine(message);
                    printed = true;
                }
            } catch (OperationCanceledException) {
                // 正常结束
            } finally {
                // 清掉原地刷新的那行,让后续输出从行首开始
                if (inline && printed) Console.Error.Write('\r' + new string(' ', 40) + '\r');
            }
        }, CancellationToken.None);

        return new HeartbeatScope(cts);
    }

    /// <summary>心跳作用域 — 释放即停止计时,幂等</summary>
    private sealed class HeartbeatScope(CancellationTokenSource cts) : IDisposable {
        private int _disposed;

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try {
                cts.Cancel();
            } catch (ObjectDisposedException) {
                // 已释放
            }
            cts.Dispose();
        }
    }

    private static async Task<int> InvokeAndOutputCoreAsync(
        string toolName, Dictionary<string, string> bound, bool json, bool noCache, CancellationToken ct) {
        // delegate exe 可被 agent shell 直接执行，绕过 jcc-tool-github 的组策略；
        // 镜像已内嵌 github 策略，缺会话即 fail-closed（人工调度请走 jcc gh，由父进程签发会话）。
        var authorization = await CliGroupToolAuthorization
            .AuthorizeAsync("github", toolName, bound, ct)
            .ConfigureAwait(false);
        if (!authorization.Allowed) {
            var guidance = authorization.Reason.Contains("正确写法", StringComparison.Ordinal)
                ? ""
                : " | 正确写法: 通过 jcc gh 或 jcc tool call github <工具> 调用";
            TerminalHelper.WriteError(
                $"[CLI-AUTH] denied | tool: {toolName} | layer: {authorization.Layer} | reason: {authorization.Reason}{guidance}");
            return 126;
        }

        var tracker = new GhTimingTracker {
            CacheDisabled = noCache,
            // 只有真的传了 --refresh 才在 <gh-meta> 里标注；没传时保持 null。
            // 此前 Format() 把 "refresh=true" 写死，缓存已命中的读也标"强制刷新"，会误导排查。
            ForcedRefresh = bound.TryGetValue("refresh", out var refreshRaw)
                ? string.Equals(refreshRaw, "true", StringComparison.OrdinalIgnoreCase)
                : null,
        };
        var prevTimer = GhTimingTracker.CurrentTimer.Value;
        GhTimingTracker.CurrentTimer.Value = tracker;
        ToolResult? result;
        if (!ToolName.TryParse(toolName, out var parsedToolName)) {
            TerminalHelper.WriteError(UnknownToolMessage(toolName));
            return 1;
        }
        try {
            // 进度回调走 stderr: stdout 只留给最终数据, 长轮询(如 run wait)期间不再像卡死
            result = await GhDispatcher.InvokeAsync(
                parsedToolName, bound, ct,
                progress => TerminalHelper.WriteError($"[gh] {progress.Message}")).ConfigureAwait(false);
        } catch (JqSyntaxException ex) {
            // jq 写错属参数错误（不是执行失败）：报原因 + 退出 2，避免静默回退成整份 JSON
            TerminalHelper.WriteError(ex.Message);
            return 2;
        } catch (UnknownJsonFieldException ex) {
            // --json 字段全落空同属参数错误：显式报错 + 退出 2，不再静默输出 {}
            TerminalHelper.WriteError(ex.Message);
            return 2;
        } finally {
            GhTimingTracker.CurrentTimer.Value = prevTimer;
        }
        if (result is null) {
            TerminalHelper.WriteError($"工具 '{toolName}' 调用返回 null");
            return 1;
        }
        result.TimingInfo = tracker.Format();
        var exitCode = OutputResult(result, json);
        // 等待超时不是"成功": 已完成/失败结论走 0/1, 超时单独 3, 便于脚本区分
        if (exitCode == 0 && toolName is "gh_run_wait" or "gh_pr_wait" or "gh_run_wait_failfast" && WaitTimedOut(result))
            return 3;
        return exitCode;
    }

    /// <summary>识别等待类工具的超时结论(工具结果为 Ok+警告文案, 语义上是未完成)。</summary>
    private static bool WaitTimedOut(ToolResult result)
        => result.GetFirstText()?.Contains("等待超时", StringComparison.Ordinal) == true;

    /// <summary>直调入口的未知工具提示 —— 没有 group/action 可拆，直接按名字做包含/近似匹配。</summary>
    private static string UnknownToolMessage(string toolName) {
        var lowered = toolName.ToLowerInvariant();
        var candidates = GhDispatcher.GetToolNames()
            .Select(n => n.Value)
            .Where(n => n.Contains(lowered, StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .ToList();
        var head = CliErrorCatalog.ResourceNotFound("gh 工具", toolName).ToRustStyleString(toolName);
        return candidates.Count == 0 ? $"{head}\n提示: {CallToolOption} 后接 [McpTool] 特性里的完整工具名（如 gh_issue_list）"
                                     : $"{head}\n可用: {string.Join(", ", candidates)}";
    }

    private static string ToolNotFoundMessage(GhResolvedCommand resolved) {
        var prefix = resolved.Action is null ? $"gh_{resolved.Group}" : $"gh_{resolved.Group}_";
        var candidates = GhDispatcher.GetToolNames()
            .Select(n => n.Value)
            .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(t => resolved.Action is null ? t : t[prefix.Length..])
            .Select(t => t.Replace('_', '-'))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var head = CliErrorCatalog.ResourceNotFound("gh 子命令", resolved.ToolName).ToRustStyleString(resolved.ToolName);
        if (candidates.Count == 0)
            return $"{head}\n提示: 没有以 {prefix} 开头的工具";
        return $"{head}\n可用: {string.Join(", ", candidates)}";
    }

    private static int RenderToolHelp(string group, string action) {
        var normalizedGroup = group.Replace('-', '_');
        var normalizedAction = action.Replace('-', '_');
        var toolName = string.IsNullOrEmpty(normalizedAction)
            ? $"gh_{normalizedGroup}" : $"gh_{normalizedGroup}_{normalizedAction}";
        if (!ToolName.TryParse(toolName, out var parsedToolName) || !GhDispatcher.ContainsTool(parsedToolName)) {
            TerminalHelper.WriteLine(GhCommandResolver.Usage);
            return 0;
        }
        var parameters = GhDispatcher.GetParams(parsedToolName);
        var sb = new StringBuilder(512);
        sb.AppendLine($"工具: {toolName}");
        var resolution = ToolExecutionPolicyDefaults.Current.ResolveByToolId(toolName);
        sb.AppendLine($"执行位: {ToolExecutionClassText.ModelLabel(resolution)}");
        sb.AppendLine($"重试: {ToolExecutionClassText.RetryLabel(resolution)}");
        if (resolution.Retry == ToolRetryPolicy.Transient)
            sb.AppendLine($"控制参数: {ToolExecutionClassText.RetryControlHint}");
        sb.AppendLine();
        var required = parameters.Where(p => p.IsRequired).DistinctBy(p => p.Name).ToList();
        var optional = parameters.Where(p => !p.IsRequired).DistinctBy(p => p.Name).ToList();
        var usageParts = new List<string> { "jcc", "gh", group, action };
        foreach (var r in required) usageParts.Add($"<{r.Name}>");
        foreach (var o in optional) usageParts.Add($"[--{o.Name}]");
        usageParts.Add("[--json]");
        sb.AppendLine($"用法: {string.Join(' ', usageParts)}");
        if (required.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("必填参数:");
            foreach (var r in required) sb.AppendLine($"  <{r.Name}>    ({r.TypeHint})");
        }
        if (optional.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("可选参数:");
            foreach (var o in optional) {
                var hint = o.IsBoolean ? "" : " <值>";
                sb.AppendLine($"  --{o.Name}{hint}    ({o.TypeHint})");
            }
        }
        TerminalHelper.WriteLine(sb.ToString());
        return 0;
    }

    /// <summary>显示分组下所有可用子命令 — gh <group> --help</summary>
    private static int RenderGroupHelp(string group) {
        var normalizedGroup = group.Replace('-', '_');
        var prefix = $"gh_{normalizedGroup}_";
        var actions = GhDispatcher.GetToolNames()
            .Select(n => n.Value)
            .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(n => n[prefix.Length..].Replace('_', '-'))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var sb = new StringBuilder(256);
        sb.AppendLine($"分组: {group}");
        if (actions.Count == 0) {
            sb.AppendLine("  该分组下无可用子命令。提示: 用 jcc gh --help 查看所有分组");
        } else {
            sb.AppendLine($"可用子命令 ({actions.Count}):");
            foreach (var a in actions) sb.AppendLine($"  gh {group} {a}");
            sb.AppendLine($"用法: jcc gh {group} <子命令> [参数] — 用 jcc gh {group} <子命令> --help 查看具体参数");
        }
        TerminalHelper.WriteLine(sb.ToString());
        return 0;
    }

    private static int OutputResult(ToolResult result, bool json)
        => json ? OutputJsonResult(result) : OutputTextResult(result);

    /// <summary>JSON 模式输出 — 3 路优先级：error/empty → 序列化整个结果；已是 JSON → 直接输出；否则 → 序列化字符串</summary>
    /// <para>timing 信息固定走 stderr，stdout 只承载数据（保证 --json 管道可被 jq/重定向直接消费）</para>
    private static int OutputJsonResult(ToolResult result) {
        var text = (result.Content.Count == 1 ? result.Content[0].Text : null) ?? string.Empty;
        if (result.IsError || string.IsNullOrEmpty(text)) {
            Console.WriteLine(GhJsonContext.UnescapeHtmlChars(JsonSerializer.Serialize(result, GhJsonContext.Safe.ToolResult)));
            WriteTiming(result);
            return result.IsError ? 1 : 0;
        }
        if (text.Length > 0 && (text[0] == '[' || text[0] == '{' || text[0] == '"' || IsJsonPrimitive(text))) {
            Console.WriteLine(text);
            WriteTiming(result);
            return result.IsError ? 1 : 0;
        }
        Console.WriteLine(GhJsonContext.UnescapeHtmlChars(JsonSerializer.Serialize(text, GhJsonContext.Safe.String)));
        WriteTiming(result);
        return result.IsError ? 1 : 0;
    }

    /// <summary>文本模式输出 — LINQ 过滤非空内容消除 hasOutput 标志位，无内容时输出占位提示</summary>
    /// <para>timing 信息固定走 stderr，stdout 只承载数据</para>
    private static int OutputTextResult(ToolResult result) {
        var nonEmptyContents = result.Content.Where(c => !string.IsNullOrEmpty(c.Text)).ToList();
        if (nonEmptyContents.Count == 0) WriteToChannel("(无文本输出)", result.IsError);
        else nonEmptyContents.ForEach(c => WriteToChannel(c.Text, result.IsError));
        WriteTiming(result);
        return result.IsError ? 1 : 0;
    }

    /// <summary>耗时元信息固定走 stderr — stdout 只承载数据。
    /// <para>--json 管道（`gh pr view --json ... | jq`、`--jq` 二次筛选、`> file`）此前被末尾
    /// `<gh-meta>` 行污染：调用方要么拿到两段 JSON，要么整段解析失败。元信息不是数据，
    /// 终端里 stderr 同样可见，因此没有可观测性损失。</para></summary>
    private static void WriteTiming(ToolResult result) {
        if (result.TimingInfo is not null) Console.Error.WriteLine(result.TimingInfo);
    }

    /// <summary>按错误标志分流到 stderr/stdout</summary>
    private static void WriteToChannel(string? text, bool isError) {
        if (string.IsNullOrEmpty(text)) return;
        if (isError) Console.Error.WriteLine(text); else Console.WriteLine(text);
    }

    /// <summary>判断 text 是否是 JSON 原始值（数字/true/false/null），用于 --jq 结果直接输出而非再次序列化</summary>
    private static bool IsJsonPrimitive(string text)
        => text is "true" or "false" or "null"
           || (text.Length > 0 && (char.IsDigit(text[0]) || text[0] == '-') && double.TryParse(text, out _));
}
