namespace Core.Telemetry;

/// <summary>
/// OTLP logs 补报器 — 把本地未上报的崩溃快照（crash-dumps 目录）经 OTLP/HTTP JSON 编码
/// 上报到用户自定义遥测服务器（<c>{端点}/v1/logs</c>），成功后写 <c>.reported</c> 标记，
/// 下次启动跳过。崩溃瞬间进程自身不可靠，补报是唯一稳定通道（ADR 0269 二期）。
/// <para>JSON 手拼不落反射：NativeAOT 安全；文件访问一律经注入的 <c>IFileSystem</c>。</para>
/// </summary>
public sealed class OtlpLogReporter {
    private static readonly Duration HttpTimeout = Duration.FromMilliseconds(8000);
    private static readonly Duration ReportBudget = Duration.FromMilliseconds(10000);
    private static readonly HttpClient s_http = new() { Timeout = HttpTimeout.Value };

    private readonly IFileSystem _fs;

    /// <summary>注入文件系统抽象（宿主 DI 注册；测试可换内存实现）。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    public OtlpLogReporter(IFileSystem fileSystem) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _fs = fileSystem;
    }

    /// <summary>上报未标记的崩溃快照（最多 5 份，总预算 10s，失败保留待下次启动重试）。</summary>
    /// <param name="config">遥测配置（取 OTLP 端点与服务名）。</param>
    /// <returns>成功上报份数。</returns>
    public async Task<int> ReportPendingCrashDumpsAsync(TelemetryConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (config.OtlpEndpoint.IsEmpty) return 0;
        var dumpDir = JoinCode.Abstractions.Configuration.AppData.AppDataConstants.Paths.UserRuntimeCrashDumpsDirectory;
        if (!_fs.DirectoryExists(dumpDir)) return 0;

        var deadline = DateTime.UtcNow + ReportBudget.Value;
        var reported = 0;
        try {
            foreach (var dumpPath in _fs.GetFiles(dumpDir, "crash_*.json", SearchOption.TopDirectoryOnly).OrderBy(static p => p, StringComparer.Ordinal)) {
                var markerPath = dumpPath + ".reported";
                if (_fs.FileExists(markerPath)) continue;
                if (DateTime.UtcNow >= deadline) break;
                var dumpJson = await _fs.ReadAllTextAsync(dumpPath).ConfigureAwait(false);
                if (dumpJson.Length == 0) continue;
                var payload = BuildLogsPayload(
                    serviceName: string.IsNullOrWhiteSpace(config.ServiceName) ? "JoinCode" : config.ServiceName,
                    scopeName: "crash-reporter",
                    logContent: dumpJson,
                    attributeName: "crash.dump",
                    attributeValue: Path.GetFileName(dumpPath));
                if (await PostLogsAsync(config.OtlpEndpoint, new StringContent(payload, Encoding.UTF8, "application/json")).ConfigureAwait(false)) {
                    await _fs.WriteAllTextAsync(markerPath, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    reported++;
                } else {
                    break; // 端点不可达时停止本轮，避免逐份空试
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            Diag.WriteLine($"[Telemetry.CrashReport] 补报扫描失败: {ex.GetType().Name}: {ex.Message}");
        }
        return reported;
    }

    /// <summary>构造 OTLP logs JSON 载荷（protobuf-JSON 映射，收集端 /v1/logs 标准输入）。</summary>
    internal static string BuildLogsPayload(string serviceName, string scopeName, string logContent, string attributeName, string attributeValue) {
        var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var json = new StringBuilder(512 + logContent.Length);
        json.Append("{\"resourceLogs\":[{\"resource\":{\"attributes\":[{\"key\":\"service.name\",\"value\":{\"stringValue\":\"")
            .Append(EscapeJson(serviceName))
            .Append("\"}}]},\"scopeLogs\":[{\"scope\":{\"name\":\"")
            .Append(EscapeJson(scopeName))
            .Append("\"},\"logRecords\":[{\"timeUnixNano\":")
            .Append(nowNs.ToString(CultureInfo.InvariantCulture))
            .Append(",\"observedTimeUnixNano\":")
            .Append(nowNs.ToString(CultureInfo.InvariantCulture))
            .Append(",\"severityText\":\"ERROR\",\"severityNumber\":17,\"body\":{\"stringValue\":\"")
            .Append(EscapeJson(logContent))
            .Append("\"},\"attributes\":[{\"key\":\"")
            .Append(EscapeJson(attributeName))
            .Append("\",\"value\":{\"stringValue\":\"")
            .Append(EscapeJson(attributeValue))
            .Append("\"}}]}]}]}]}");
        return json.ToString();
    }

    private async Task<bool> PostLogsAsync(EndpointUrl endpoint, HttpContent content) {
        try {
            // 端点未带路径（仅主机根）时补 v1/logs；用户已写明路径时原样使用（与 OtlpTelemetryExporter 同规则）
            var uri = endpoint.Value;
            var url = uri.AbsolutePath == "/" ? new Uri(uri, "v1/logs") : uri;
            using var response = await s_http.PostAsync(url, content).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) {
            Diag.WriteLine($"[Telemetry.CrashReport] 上报失败: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    internal static string EscapeJson(string value) {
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
