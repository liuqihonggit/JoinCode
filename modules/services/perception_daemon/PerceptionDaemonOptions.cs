namespace JoinCode.PerceptionDaemon;

/// <summary>独立进程启动参数（由 jcc 依据 FeatureFlagCatalog 参数目录传入）。</summary>
internal sealed record PerceptionDaemonOptions {
    /// <summary>监听端口（1–65535；自动分配语义由 null 在其他边界表达，本选项恒为显式端口）。</summary>
    public required PortNumber Port { get; init; }

    /// <summary>当前 appdata 稳定哈希。</summary>
    public required string AppDataHash { get; init; }

    /// <summary>状态文件路径。</summary>
    public required string StateFilePath { get; init; }

    /// <summary>评估循环 tick 间隔。</summary>
    public required Duration Tick { get; init; }

    /// <summary>空闲退出时长（零值表示不退出）。</summary>
    public required Duration IdleTimeout { get; init; }

    /// <summary>watch 默认间隔。</summary>
    public required Duration DefaultInterval { get; init; }

    /// <summary>watch 最小间隔。</summary>
    public required Duration MinInterval { get; init; }

    /// <summary>watch 最大间隔。</summary>
    public required Duration MaxInterval { get; init; }

    /// <summary>watch 默认 TTL。</summary>
    public required Duration DefaultTtl { get; init; }

    /// <summary>watch 最小 TTL。</summary>
    public required Duration MinTtl { get; init; }

    /// <summary>watch 最大 TTL。</summary>
    public required Duration MaxTtl { get; init; }

    /// <summary>watch 数量上限。</summary>
    public required int MaxWatches { get; init; }

    /// <summary>请求体/文件内容读取字节上限。</summary>
    public required int MaxContentBytes { get; init; }

    /// <summary>用户自定义 OTLP 遥测端点（看门狗卡死上报；从环境变量继承，未配置时为 Empty 只落本机快照不上报，ADR 0269 二期）。</summary>
    public EndpointUrl TelemetryOtlpEndpoint { get; init; }

    /// <summary>解析命令行参数；缺省值按当前 appdata 推导端口与状态路径。</summary>
    /// <param name="args">启动参数。</param>
    /// <returns>解析后的选项。</returns>
    public static PerceptionDaemonOptions Parse(string[] args) {
        var appData = AppDataConstants.Paths.JccDirectory;
        var basePort = 43000;
        var port = PerceptionDaemonRoutes.ComputePort(basePort, appData);
        var appDataHash = PerceptionDaemonRoutes.ComputeAppDataHash(appData);
        var tickMs = 200;
        var idleMs = 300000;
        var defaultIntervalMs = 1000;
        var minIntervalMs = 500;
        var maxIntervalMs = 60000;
        var defaultTtlMs = 1800000;
        var minTtlMs = 100;
        var maxTtlMs = 86400000;
        var maxWatches = 32;
        var maxContentBytes = 65536;

        for (var i = 0; i < args.Length; i += 2) {
            var name = args[i];
            if (i + 1 >= args.Length) throw new ArgumentException($"缺少参数值: {name}");
            var value = args[i + 1];
            switch (name) {
                case "--port": port = ParseInt(name, value); break;
                case "--app-data-hash": appDataHash = value; break;
                case "--tick-ms": tickMs = ParseInt(name, value); break;
                case "--idle-ms": idleMs = ParseInt(name, value); break;
                case "--default-interval-ms": defaultIntervalMs = ParseInt(name, value); break;
                case "--min-interval-ms": minIntervalMs = ParseInt(name, value); break;
                case "--max-interval-ms": maxIntervalMs = ParseInt(name, value); break;
                case "--default-ttl-ms": defaultTtlMs = ParseInt(name, value); break;
                case "--min-ttl-ms": minTtlMs = ParseInt(name, value); break;
                case "--max-ttl-ms": maxTtlMs = ParseInt(name, value); break;
                case "--max-watches": maxWatches = ParseInt(name, value); break;
                case "--max-content-bytes": maxContentBytes = ParseInt(name, value); break;
                default: throw new ArgumentException($"未知参数: {name}");
            }
        }

        return new PerceptionDaemonOptions {
            Port = PortNumber.From(port),
            AppDataHash = appDataHash,
            StateFilePath = Path.Combine(appData, "perception", "daemon", "state.json"),
            TelemetryOtlpEndpoint = EndpointUrl.TryParse(
                Environment.GetEnvironmentVariable(JoinCode.Abstractions.Configuration.AppData.JccEnvVar.TelemetryOtlpEndpoint.ToValue()),
                out var otlpEndpoint)
                    ? otlpEndpoint
                    : EndpointUrl.Empty,
            Tick = Duration.FromMilliseconds(Math.Max(20, tickMs)),
            IdleTimeout = Duration.FromMilliseconds(Math.Max(0, idleMs)),
            DefaultInterval = Duration.FromMilliseconds(Math.Max(50, defaultIntervalMs)),
            MinInterval = Duration.FromMilliseconds(Math.Max(50, minIntervalMs)),
            MaxInterval = Duration.FromMilliseconds(Math.Max(minIntervalMs, maxIntervalMs)),
            DefaultTtl = Duration.FromMilliseconds(Math.Max(100, defaultTtlMs)),
            MinTtl = Duration.FromMilliseconds(Math.Max(100, minTtlMs)),
            MaxTtl = Duration.FromMilliseconds(Math.Max(minTtlMs, maxTtlMs)),
            MaxWatches = Math.Max(1, maxWatches),
            MaxContentBytes = Math.Max(1024, maxContentBytes),
        };
    }

    private static int ParseInt(string name, string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ArgumentException($"参数 {name} 不是整数: {value}");
}