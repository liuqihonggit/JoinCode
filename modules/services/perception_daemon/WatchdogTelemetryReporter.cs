namespace JoinCode.PerceptionDaemon;

/// <summary>
/// 看门狗遥测上报器 — heartbeat_stale watch 触发（客户端卡死/异常退出）时，
/// 把卡死事件经 OTLP/HTTP JSON 编码上报到用户自定义遥测服务器（<c>{端点}/v1/logs</c>）。
/// <para>旁观者语义：卡死进程无法自己上报，由感知独立进程代报（ADR 0269 二期）；</para>
/// <para>端点未配置时只落本机快照（AI 经 perception snapshot 可见），不发起网络请求。</para>
/// <para>JSON 构造与 Infrastructure.Telemetry.OtlpLogReporter 同格式但各自直白实现，
/// daemon 不引 OpenTelemetry SDK（保持依赖最小），格式变更须同步两处（ADR 0269）。</para>
/// </summary>
internal sealed class WatchdogTelemetryReporter {
    private const int HttpTimeoutMs = 8000;
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromMilliseconds(HttpTimeoutMs) };

    private readonly string? _otlpEndpoint;
    private readonly IFileSystem _fs;

    /// <summary>注入 OTLP 端点与文件系统抽象（未配置端点时 ReportAsync 为空操作）。</summary>
    /// <param name="otlpEndpoint">用户自定义遥测服务器端点。</param>
    /// <param name="fileSystem">文件系统抽象（读心跳终态用）。</param>
    internal WatchdogTelemetryReporter(string? otlpEndpoint, IFileSystem fileSystem) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _otlpEndpoint = string.IsNullOrWhiteSpace(otlpEndpoint) ? null : otlpEndpoint.Trim();
        _fs = fileSystem;
    }

    /// <summary>是否启用了远端上报。</summary>
    internal bool Enabled => _otlpEndpoint is not null;

    /// <summary>上报一条卡死事件（fire-and-forget，失败只记日志不重试——下一 tick 不再触发同一 watch）。</summary>
    /// <param name="watchId">watch ID。</param>
    /// <param name="target">心跳文件路径。</param>
    /// <param name="reason">触发原因（stale 毫秒数）。</param>
    internal void ReportHang(string watchId, string target, string reason) {
        if (_otlpEndpoint is null) return;
        if (IsCleanExit(target)) {
            // 终态兜底 — 心跳文件带 exiting = 客户端正常退出（watch 移除的 DELETE 可能已丢失），
            // 不作卡死上报，只留本机记录（ADR 0269 二期）。
            PerceptionDaemonLog.Write($"watchdog report skipped (clean-exit marker) watch={watchId} target={target}");
            return;
        }
        _ = ReportAsync(_otlpEndpoint, watchId, target, reason);
    }

    /// <summary>判定心跳文件是否为正常退出终态（读不到文件 = 异常退出，仍上报）。internal 供回归测试。</summary>
    internal bool IsCleanExit(string target) {
        try {
            if (!_fs.FileExists(target)) return false;
            return SyncFileReader.ReadAllText(_fs, target).Contains("\"state\":\"exiting\"", StringComparison.Ordinal);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return false;
        }
    }

    private static async Task ReportAsync(string endpoint, string watchId, string target, string reason) {
        try {
            var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
            var body = $"客户端看门狗: heartbeat_stale watch={watchId} target={target} reason={reason}";
            var payload = new StringBuilder(512)
                .Append("{\"resourceLogs\":[{\"resource\":{\"attributes\":[{\"key\":\"service.name\",\"value\":{\"stringValue\":\"JoinCode.PerceptionDaemon\"}}]},\"scopeLogs\":[{\"scope\":{\"name\":\"perception-watchdog\"},\"logRecords\":[{\"timeUnixNano\":")
                .Append(nowNs.ToString(CultureInfo.InvariantCulture))
                .Append(",\"observedTimeUnixNano\":")
                .Append(nowNs.ToString(CultureInfo.InvariantCulture))
                .Append(",\"severityText\":\"ERROR\",\"severityNumber\":17,\"body\":{\"stringValue\":\"")
                .Append(EscapeJson(body))
                .Append("\"},\"attributes\":[")
                .Append("{\"key\":\"watch.id\",\"value\":{\"stringValue\":\"").Append(EscapeJson(watchId)).Append("\"}},")
                .Append("{\"key\":\"watch.target\",\"value\":{\"stringValue\":\"").Append(EscapeJson(target)).Append("\"}},")
                .Append("{\"key\":\"watch.reason\",\"value\":{\"stringValue\":\"").Append(EscapeJson(reason)).Append("\"}}")
                .Append("]}]}]}]}")
                .ToString();
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var url = new Uri(endpoint).AbsolutePath == "/"
                ? new Uri(new Uri(endpoint), "v1/logs")
                : new Uri(endpoint);
            using var response = await s_http.PostAsync(url, content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                PerceptionDaemonLog.Write($"watchdog report failed status={(int)response.StatusCode}");
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException) {
            PerceptionDaemonLog.Write($"watchdog report error: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string EscapeJson(string value) {
        var builder = new StringBuilder(value.Length + 16);
        foreach (var ch in value) {
            switch (ch) {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (ch < ' ') builder.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else builder.Append(ch);
                    break;
            }
        }
        return builder.ToString();
    }
}
