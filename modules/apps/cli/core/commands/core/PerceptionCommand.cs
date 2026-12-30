namespace JoinCode.CliCommands;

/// <summary>
/// perception — 感知 A/B 实验报表（DSG078）与感知独立进程（jccperception）watch 管理。
/// <para>
/// 子命令：<c>report</c> 聚合实验台账；<c>daemon status</c> 查看独立进程健康；
/// <c>watch add|list|remove</c> 投递/查看/取消 AI 持续感知任务（自动拉起 daemon）。
/// 默认 JSON，<c>--format text</c> 输出紧凑文本。
/// </para>
/// </summary>
internal static class PerceptionCommand {
    private const int RequestTimeoutMs = 5000;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(RequestTimeoutMs);
    private static readonly HttpClient s_http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly FrozenSet<string> PerceptionOptions = new[] {
        "--experiment", "--ledger-dir",
        "--kind", "--target", "--value", "--subject", "--session", "--interval-ms", "--ttl-ms", "--id",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>执行 jcc perception &lt;report|daemon|watch&gt; ...。</summary>
    public static async Task<int> ExecuteAsync(string[] args, CancellationToken ct) {
        if (Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0) {
            PrintUsage();
            return 0;
        }
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(
            args, CliArgCliOptionConstants.AllOptionNames, PerceptionOptions);
        if (unknownError is not null)
            return FlatSubCommandRouter.WriteUsageError(args, unknownError);

        var action = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrWhiteSpace(action) || string.Equals(action, "help", StringComparison.OrdinalIgnoreCase)) {
            PrintUsage();
            return string.IsNullOrWhiteSpace(action) ? 1 : 0;
        }
        return action.ToLowerInvariant() switch {
            "report" => ExecuteReport(args),
            "daemon" => await ExecuteDaemonAsync(args, ct).ConfigureAwait(false),
            "watch" => await ExecuteWatchAsync(args, ct).ConfigureAwait(false),
            _ => FlatSubCommandRouter.WriteUsageError(args,
                $"error: 未知 perception 动作 '{action}'。\n可选动作: report | daemon | watch\n正确写法: jcc perception report --experiment conflict_option_order"),
        };
    }

    private static int ExecuteReport(string[] args) {
        if (!TryResolveExperiment(args, out var experimentId, out var error))
            return FlatSubCommandRouter.WriteUsageError(args, error);
        var hasLedgerDir = Array.IndexOf(args, "--ledger-dir") >= 0;
        var ledgerDir = FlatSubCommandRouter.GetOptionValue(args, "--ledger-dir");
        if (hasLedgerDir && string.IsNullOrWhiteSpace(ledgerDir))
            return FlatSubCommandRouter.WriteUsageError(args, "error: --ledger-dir 缺少值。\n正确写法: jcc perception report --experiment conflict_option_order --ledger-dir <dir>");
        ledgerDir ??= Path.Combine(AppDataPaths.Default.JccDirectory, "perception", "ledger");

        try {
            var fs = FileSystemFactory.Create();
            Console.Out.WriteLine(FlatSubCommandRouter.ShouldOutputJson(args)
                ? PerceptionExperimentReport.BuildJson(ledgerDir, experimentId, fs)
                : PerceptionExperimentReport.BuildText(ledgerDir, experimentId, fs));
            return 0;
        } catch (Exception ex) {
            TerminalHelper.WriteError($"读取感知实验报表失败: {ex.GetType().Name}: {ex.Message}");
            TerminalHelper.WriteError("修复方式: 检查感知台账目录权限与 --experiment 参数。");
            return 1;
        }
    }

    private static async Task<int> ExecuteDaemonAsync(string[] args, CancellationToken ct) {
        var sub = FlatSubCommandRouter.GetPositional(args, 1);
        if (!string.Equals(sub, "status", StringComparison.OrdinalIgnoreCase)) {
            return FlatSubCommandRouter.WriteUsageError(args,
                "error: daemon 子命令只支持 status。\n正确写法: jcc perception daemon status");
        }
        var endpoint = await PerceptionDaemonCliClient.EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (!endpoint.Available || endpoint.BaseUrl is null)
            return WriteError(args, $"感知独立进程不可用: {endpoint.Detail}（endpoint={endpoint.BaseUrl ?? "none"}）");
        var result = await SendAsync(HttpMethod.Get, $"{endpoint.BaseUrl}{PerceptionDaemonRoutes.Health}", null, ct).ConfigureAwait(false);
        if (!result.Ok) return WriteError(args, $"查询 daemon 健康失败: {Describe(result)}");
        if (FlatSubCommandRouter.ShouldOutputJson(args)) {
            Console.Out.WriteLine(result.Body);
            return 0;
        }
        var health = RelaxedJsonSerializer.Deserialize<PerceptionDaemonHealthResponse>(result.Body, PerceptionDaemonJsonContext.Default);
        if (health is null) return WriteError(args, "无法解析 daemon 健康响应");
        Console.Out.WriteLine($"daemon status={health.Status} pid={health.Pid} appDataHash={health.AppDataHash} watches={health.Watches} armed={health.Armed} triggered={health.Triggered} ticks={health.Ticks} cursor={health.Cursor}");
        return 0;
    }

    private static async Task<int> ExecuteWatchAsync(string[] args, CancellationToken ct) {
        var sub = FlatSubCommandRouter.GetPositional(args, 1);
        return sub?.ToLowerInvariant() switch {
            "add" => await ExecuteWatchAddAsync(args, ct).ConfigureAwait(false),
            "list" => await ExecuteWatchListAsync(args, ct).ConfigureAwait(false),
            "remove" => await ExecuteWatchRemoveAsync(args, ct).ConfigureAwait(false),
            _ => FlatSubCommandRouter.WriteUsageError(args,
                "error: watch 子命令只支持 add | list | remove。\n正确写法: jcc perception watch add --kind file_exists --target <path>"),
        };
    }

    private static async Task<int> ExecuteWatchAddAsync(string[] args, CancellationToken ct) {
        var kind = FlatSubCommandRouter.GetOptionValue(args, "--kind")?.Trim();
        if (kind is null || !PerceptionDaemonWatchKinds.IsKnown(kind)) {
            return FlatSubCommandRouter.WriteUsageError(args,
                $"error: --kind 缺失或非法（{kind ?? "null"}）。\n可选值: {string.Join(" | ", PerceptionDaemonWatchKinds.All)}\n正确写法: jcc perception watch add --kind file_exists --target <path>");
        }
        var target = FlatSubCommandRouter.GetOptionValue(args, "--target")?.Trim();
        if (string.IsNullOrWhiteSpace(target))
            return FlatSubCommandRouter.WriteUsageError(args, "error: 缺少 --target。\n正确写法: jcc perception watch add --kind file_exists --target <path>");
        var value = FlatSubCommandRouter.GetOptionValue(args, "--value") ?? string.Empty;
        if (PerceptionDaemonWatchKinds.RequiresValue(kind) && string.IsNullOrEmpty(value))
            return FlatSubCommandRouter.WriteUsageError(args, "error: file_contains 必须提供 --value。\n正确写法: jcc perception watch add --kind file_contains --target <file> --value <text>");
        if (!TryParseOptionalInt(args, "--interval-ms", out var intervalMs, out var intervalError))
            return FlatSubCommandRouter.WriteUsageError(args, intervalError);
        if (!TryParseOptionalInt(args, "--ttl-ms", out var ttlMs, out var ttlError))
            return FlatSubCommandRouter.WriteUsageError(args, ttlError);

        var endpoint = await PerceptionDaemonCliClient.EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (!endpoint.Available || endpoint.BaseUrl is null)
            return WriteError(args, $"感知独立进程不可用: {endpoint.Detail}（endpoint={endpoint.BaseUrl ?? "none"}）");

        var request = new PerceptionDaemonWatchRequest {
            SessionId = SessionId.From(FlatSubCommandRouter.GetOptionValue(args, "--session")?.Trim() ?? "*"),
            Kind = kind,
            Target = target,
            Value = value,
            Subject = FlatSubCommandRouter.GetOptionValue(args, "--subject")?.Trim() ?? string.Empty,
            IntervalMs = intervalMs,
            TtlMs = ttlMs,
        };
        var body = RelaxedJsonSerializer.Serialize(request, PerceptionDaemonJsonContext.Default);
        var result = await SendAsync(HttpMethod.Post, $"{endpoint.BaseUrl}{PerceptionDaemonRoutes.Watch}", body, ct).ConfigureAwait(false);
        if (!result.Ok) return WriteError(args, $"投递 watch 失败: {Describe(result)}");
        var parsed = RelaxedJsonSerializer.Deserialize<PerceptionDaemonWatchResponse>(result.Body, PerceptionDaemonJsonContext.Default);
        if (parsed?.Watch is not { } watch || !string.IsNullOrEmpty(parsed.Error)) {
            return WriteError(args, $"投递 watch 被拒绝: {parsed?.Error ?? result.Body}");
        }
        if (FlatSubCommandRouter.ShouldOutputJson(args)) {
            Console.Out.WriteLine(result.Body);
            return 0;
        }
        Console.Out.WriteLine($"created watchId={watch.WatchId} status={watch.Status} kind={watch.Kind} target={watch.Target} session={watch.SessionId} intervalMs={watch.IntervalMs} expiresAt={watch.ExpiresAt:O}");
        return 0;
    }

    private static async Task<int> ExecuteWatchListAsync(string[] args, CancellationToken ct) {
        var endpoint = await PerceptionDaemonCliClient.EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (!endpoint.Available || endpoint.BaseUrl is null)
            return WriteError(args, $"感知独立进程不可用: {endpoint.Detail}（endpoint={endpoint.BaseUrl ?? "none"}）");
        var session = FlatSubCommandRouter.GetOptionValue(args, "--session")?.Trim();
        var url = $"{endpoint.BaseUrl}{PerceptionDaemonRoutes.Watches}";
        if (!string.IsNullOrWhiteSpace(session)) url += $"?session_id={Uri.EscapeDataString(session)}";
        var result = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
        if (!result.Ok) return WriteError(args, $"查询 watch 列表失败: {Describe(result)}");
        if (FlatSubCommandRouter.ShouldOutputJson(args)) {
            Console.Out.WriteLine(result.Body);
            return 0;
        }
        var list = RelaxedJsonSerializer.Deserialize<PerceptionDaemonWatchListResponse>(result.Body, PerceptionDaemonJsonContext.Default);
        if (list is null) return WriteError(args, "无法解析 watch 列表响应");
        if (list.Watches.Count == 0) {
            Console.Out.WriteLine("no watches");
            return 0;
        }
        foreach (var watch in list.Watches) {
            Console.Out.WriteLine($"{watch.WatchId} status={watch.Status} kind={watch.Kind} target={watch.Target} session={watch.SessionId} checks={watch.Checks} expiresAt={watch.ExpiresAt:O}");
        }
        return 0;
    }

    private static async Task<int> ExecuteWatchRemoveAsync(string[] args, CancellationToken ct) {
        var id = FlatSubCommandRouter.GetOptionValue(args, "--id")?.Trim();
        if (string.IsNullOrWhiteSpace(id))
            return FlatSubCommandRouter.WriteUsageError(args, "error: 缺少 --id。\n正确写法: jcc perception watch remove --id <watchId>");
        var endpoint = await PerceptionDaemonCliClient.EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (!endpoint.Available || endpoint.BaseUrl is null)
            return WriteError(args, $"感知独立进程不可用: {endpoint.Detail}（endpoint={endpoint.BaseUrl ?? "none"}）");
        var url = $"{endpoint.BaseUrl}{PerceptionDaemonRoutes.Watch}/{Uri.EscapeDataString(id)}";
        var result = await SendAsync(HttpMethod.Delete, url, null, ct).ConfigureAwait(false);
        if (!result.Ok) return WriteError(args, $"移除 watch 失败: {Describe(result)}");
        var parsed = RelaxedJsonSerializer.Deserialize<PerceptionDaemonWatchRemoveResponse>(result.Body, PerceptionDaemonJsonContext.Default);
        if (parsed is null || !parsed.Removed)
            return WriteError(args, $"watch 不存在或未移除: {parsed?.Error ?? id}");
        if (FlatSubCommandRouter.ShouldOutputJson(args)) {
            Console.Out.WriteLine(result.Body);
            return 0;
        }
        Console.Out.WriteLine($"removed watchId={parsed.WatchId}");
        return 0;
    }

    private static bool TryParseOptionalInt(string[] args, string optionName, out int value, out string error) {
        value = 0;
        error = string.Empty;
        var raw = FlatSubCommandRouter.GetOptionValue(args, optionName);
        if (raw is null) return true;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) || value < 0) {
            error = $"error: {optionName} 必须是非负整数（实际 {raw}）。\n正确写法: jcc perception watch add --kind file_exists --target <path> {optionName} 1000";
            return false;
        }
        return true;
    }

    private static bool TryResolveExperiment(string[] args, out ExperimentId experimentId, out string error) {
        experimentId = ExperimentId.Empty;
        error = string.Empty;
        var raw = FlatSubCommandRouter.GetOptionValue(args, "--experiment");
        if (string.IsNullOrWhiteSpace(raw)) {
            error = "error: 缺少 --experiment 参数。\n正确写法: jcc perception report --experiment conflict_option_order";
            return false;
        }
        experimentId = ExperimentId.From(raw.Trim());
        return true;
    }

    private static async Task<CliHttpResult> SendAsync(HttpMethod method, string url, string? jsonBody, CancellationToken ct) {
        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(RequestTimeout);
            using var request = new HttpRequestMessage(method, url);
            if (jsonBody is not null)
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            using var response = await s_http.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            return new CliHttpResult(response.IsSuccessStatusCode, (int)response.StatusCode, body, string.Empty);
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) {
            return new CliHttpResult(false, 0, string.Empty, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string Describe(CliHttpResult result) =>
        result.Status == 0 ? result.TransportError : $"HTTP {result.Status}: {result.Body}";

    private static int WriteError(string[] args, string message) {
        if (FlatSubCommandRouter.ShouldOutputJson(args)) {
            var error = new PerceptionDaemonErrorResponse { Error = message };
            Console.Out.WriteLine(RelaxedJsonSerializer.Serialize(error, PerceptionDaemonJsonContext.Default));
            return 1;
        }
        TerminalHelper.WriteError(message);
        return 1;
    }

    private static void PrintUsage() {
        Console.Out.WriteLine("用法: jcc perception <report|daemon|watch> [选项]");
        Console.Out.WriteLine("  report --experiment <id> [--ledger-dir <dir>] [--format text|json]");
        Console.Out.WriteLine("  daemon status");
        Console.Out.WriteLine("  watch add --kind <kind> --target <target> [--value <text>] [--subject <text>] [--session <id>] [--interval-ms N] [--ttl-ms N]");
        Console.Out.WriteLine("  watch list [--session <id>]");
        Console.Out.WriteLine("  watch remove --id <watchId>");
        Console.Out.WriteLine($"  watch 可选类型: {string.Join(" | ", PerceptionDaemonWatchKinds.All)}");
        Console.Out.WriteLine("示例: jcc perception watch add --kind file_exists --target D:\\work\\done.flag --subject \"等待构建完成\"");
    }

    private sealed record CliHttpResult(bool Ok, int Status, string Body, string TransportError);
}