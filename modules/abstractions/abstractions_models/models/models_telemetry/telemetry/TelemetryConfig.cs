namespace JoinCode.Abstractions.Models.Telemetry;


public sealed class TelemetryConfig {
    /// <summary>从环境变量创建配置。</summary>
    public static TelemetryConfig FromEnvironment() {
        var exportFormatStr = Environment.GetEnvironmentVariable(JccEnvVar.TelemetryExport.ToValue());
        var exportFormat = exportFormatStr switch {
            "Console" => TelemetryExportFormat.Console,
            "Otlp" => TelemetryExportFormat.Otlp,
            "Prometheus" => TelemetryExportFormat.Prometheus,
            _ => TelemetryExportFormat.None
        };

        return new TelemetryConfig(skipInit: true) {
            ExportFormat = exportFormat,
            TracingEnabled = Environment.GetEnvironmentVariable(JccEnvVar.TelemetryEnabled.ToValue()) is "false"
                ? false
                : Environment.GetEnvironmentVariable(JccEnvVar.TelemetryTracing.ToValue()) is not "false",
            MetricsEnabled = Environment.GetEnvironmentVariable(JccEnvVar.TelemetryEnabled.ToValue()) is "false"
                ? false
                : Environment.GetEnvironmentVariable(JccEnvVar.TelemetryMetrics.ToValue()) is not "false",
            OtlpEndpoint = NormalizeOtlpEndpoint(
                Environment.GetEnvironmentVariable(JccEnvVar.TelemetryOtlpEndpoint.ToValue())),
            OtlpTransport = Environment.GetEnvironmentVariable(JccEnvVar.TelemetryOtlpProtocol.ToValue())
                is "http" or "http/protobuf" or "http-protobuf"
                    ? TelemetryOtlpTransport.HttpProtobuf
                    : TelemetryOtlpTransport.Grpc
        };
    }

    /// <summary>规范化 OTLP 端点 — 空白视为未配置（返回 null）。</summary>
    private static string? NormalizeOtlpEndpoint(string? endpoint) {
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        return endpoint.Trim();
    }

    /// <summary>
    /// DI 构造函数 — 从环境变量初始化。经单一拷贝构造转发，禁止在此手抄字段清单
    /// （曾因漏拷 OtlpEndpoint 导致端点配置丢失，真机验收发现）。
    /// </summary>
    public TelemetryConfig() : this(FromEnvironment()) { }

    /// <summary>拷贝构造 — FromEnvironment 与 DI 构造共享的唯一字段映射点。</summary>
    private TelemetryConfig(TelemetryConfig source) : this(skipInit: true) {
        ExportFormat = source.ExportFormat;
        TracingEnabled = source.TracingEnabled;
        MetricsEnabled = source.MetricsEnabled;
        OtlpEndpoint = source.OtlpEndpoint;
        OtlpTransport = source.OtlpTransport;
    }

    /// <summary>
    /// 内部构造函数 — 跳过 FromEnvironment 初始化，供 FromEnvironment 和测试使用
    /// </summary>
    private TelemetryConfig(bool skipInit) { }

    /// <summary>获取服务名称。</summary>
    public string ServiceName { get; init; } = BrandConstants.ProductName; // P1-⑦ 委托统一数据源

    /// <summary>获取服务版本。</summary>
    public string ServiceVersion { get; init; } = "1.0.0";

    /// <summary>获取是否启用链路追踪。</summary>
    public bool TracingEnabled { get; init; } = true;

    /// <summary>获取是否启用指标采集。</summary>
    public bool MetricsEnabled { get; init; } = true;

    /// <summary>获取导出格式。</summary>
    public TelemetryExportFormat ExportFormat { get; init; } = TelemetryExportFormat.None;

    /// <summary>获取 OTLP 端点地址（如 http://localhost:4317）。未配置时为 null。</summary>
    public string? OtlpEndpoint { get; init; }

    /// <summary>获取 OTLP 传输协议（默认 grpc）。</summary>
    public TelemetryOtlpTransport OtlpTransport { get; init; } = TelemetryOtlpTransport.Grpc;

    /// <summary>获取指标采集间隔（秒）。</summary>
    public int MetricsIntervalSeconds { get; init; } = 15;

    /// <summary>获取是否记录异常。</summary>
    public bool RecordExceptions { get; init; } = true;

    /// <summary>获取默认标签字典。</summary>
    public Dictionary<string, string> DefaultTags { get; init; } = [];
}