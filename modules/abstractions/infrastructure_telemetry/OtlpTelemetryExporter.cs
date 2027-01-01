namespace Core.Telemetry;

/// <summary>
/// OTLP 遥测导出器 — 将 OpenTelemetry SDK 挂接到 TelemetryService 底层的
/// <see cref="ActivitySource"/> 与 <see cref="Meter"/>（同名单订阅，核心采集层零改动），
/// 把 Span 与指标经标准 OTLP 协议导出到用户自定义遥测服务器。
/// <para>生命周期由 <c>OtlpTelemetryPlugin</c> 管理（ADR 0098 万物皆插件，卸载即 Dispose，可逆）。</para>
/// </summary>
public sealed class OtlpTelemetryExporter : IDisposable {
    /// <summary>OTLP 信号种类 — 标准收集端按信号分路径（/v1/traces、/v1/metrics）。</summary>
    private enum Signal { Traces, Metrics }

    private readonly TracerProvider? _tracerProvider;
    private readonly MeterProvider? _meterProvider;
    private int _isDisposed;

    /// <summary>
    /// 构造 OTLP 导出器 — 依据配置建立 Tracer/Meter Provider 并订阅对应遥测源。
    /// </summary>
    /// <param name="config">遥测配置（服务名、OTLP 端点、传输协议、指标间隔）</param>
    /// <exception cref="InvalidOperationException">未配置 OtlpEndpoint 时抛出（调用方应先判定，插件层负责告警）</exception>
    public OtlpTelemetryExporter(TelemetryConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (config.OtlpEndpoint.IsEmpty) {
            throw new InvalidOperationException("OTLP 导出器需要 OtlpEndpoint 配置（JCC_TELEMETRY_OTLP_ENDPOINT）。");
        }

        var protocol = config.OtlpTransport == TelemetryOtlpTransport.HttpProtobuf
            ? OtlpExportProtocol.HttpProtobuf
            : OtlpExportProtocol.Grpc;
        var resource = ResourceBuilder.CreateDefault()
            .AddService(serviceName: config.ServiceName, serviceVersion: config.ServiceVersion.Value);

        // 与 TelemetryService 自建的 ActivityListener 并存：同一 ActivitySource 允许多订阅者
        if (config.TracingEnabled) {
            _tracerProvider = Sdk.CreateTracerProviderBuilder()
                .SetResourceBuilder(resource)
                .AddSource(config.ServiceName)
                .AddOtlpExporter(o => {
                    o.Protocol = protocol;
                    // SDK 对自定义 Endpoint 不补默认路径，需按信号拼接（标准收集端期望 /v1/traces）
                    o.Endpoint = BuildSignalEndpoint(config.OtlpEndpoint, Signal.Traces);
                })
                .Build();
        }

        if (config.MetricsEnabled) {
            _meterProvider = Sdk.CreateMeterProviderBuilder()
                .SetResourceBuilder(resource)
                .AddMeter(config.ServiceName)
                .AddOtlpExporter((o, reader) => {
                    o.Protocol = protocol;
                    o.Endpoint = BuildSignalEndpoint(config.OtlpEndpoint, Signal.Metrics);
                    reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds =
                        Math.Max(1, config.MetricsIntervalSeconds) * 1000;
                })
                .Build();
        }
    }

    /// <summary>
    /// 按信号拼接 OTLP 路径 — 端点未带路径（仅主机根）时补 <c>v1/traces</c>/<c>v1/metrics</c>；
    /// 用户已写明路径（自建收集端自定义路由）时原样使用。
    /// </summary>
    private static Uri BuildSignalEndpoint(EndpointUrl baseEndpoint, Signal signal) {
        var uri = baseEndpoint.Value;
        return uri.AbsolutePath == "/"
            ? new Uri(uri, signal == Signal.Traces ? "v1/traces" : "v1/metrics")
            : uri;
    }

    /// <summary>
    /// 释放 — Dispose Provider 触发批量导出器 flush（进程正常退出时把残余 Span/指标推完）。
    /// </summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
        _tracerProvider?.Dispose();
        _meterProvider?.Dispose();
    }
}
