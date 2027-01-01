namespace Core.Telemetry;

/// <summary>
/// 遥测服务 — 提供 Span 追踪与 Counter/Histogram/Gauge 指标采集能力
/// <para>基于 System.Diagnostics.ActivitySource 与 Meter 实现,支持控制台导出器插件化加载</para>
/// </summary>
public sealed partial class TelemetryService : ITelemetryService {
    private readonly TelemetryConfig _config;
    private readonly ActivitySource _activitySource;
    private readonly Meter _meter;
    private readonly ActivityListener _listener;
    private ConsoleTelemetryExporter? _consoleExporter;
    private OtlpTelemetryExporter? _otlpExporter;
    private readonly IAnalyticsFileSink? _analyticsSink;
    private ImmutableHamT<string, ITelemetryMetric> _metrics = ImmutableHamT<string, ITelemetryMetric>.Empty;
    private ImmutableHamT<SpanId, TelemetrySpan> _activeSpans = ImmutableHamT<SpanId, TelemetrySpan>.Empty;
    private int _isDisposed;

    /// <summary>遥测配置快照</summary>
    public TelemetryConfig Config => _config;
    /// <summary>是否启用链路追踪</summary>
    public bool IsTracingEnabled => _config.TracingEnabled;
    /// <summary>是否启用指标采集</summary>
    public bool IsMetricsEnabled => _config.MetricsEnabled;

    /// <summary>
    /// 构造遥测服务
    /// </summary>
    /// <param name="config">遥测配置,定义服务名、采样策略与默认标签</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="analyticsSink">可选分析文件下沉器,用于将指标写入文件</param>
    public TelemetryService(TelemetryConfig config, ILogger? logger = null, IAnalyticsFileSink? analyticsSink = null) {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _analyticsSink = analyticsSink;
        _activitySource = new ActivitySource(config.ServiceName, config.ServiceVersion.Value);
        _meter = new Meter(config.ServiceName, config.ServiceVersion.Value);

        _listener = new ActivityListener {
            ShouldListenTo = source => source.Name == config.ServiceName,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>
    /// 启用控制台导出器 — 插件加载时调用(ADR 0098 万物皆插件)
    /// </summary>
    /// <param name="logger">可选日志记录器</param>
    public void EnableConsoleExporter(ILogger? logger) {
        _consoleExporter?.Dispose();
        _consoleExporter = new ConsoleTelemetryExporter(_config.ServiceName, logger);
    }

    /// <summary>
    /// 禁用控制台导出器 — 插件卸载时调用
    /// </summary>
    public void DisableConsoleExporter() {
        _consoleExporter?.Dispose();
        _consoleExporter = null;
    }

    /// <summary>
    /// 启用 OTLP 导出器 — 插件加载时调用(ADR 0098 万物皆插件)，将 Span/指标经 OTLP 导出到用户自定义遥测服务器
    /// </summary>
    /// <exception cref="InvalidOperationException">未配置 OtlpEndpoint 时抛出（插件层应先判定并告警）</exception>
    public void EnableOtlpExporter() {
        _otlpExporter?.Dispose();
        _otlpExporter = new OtlpTelemetryExporter(_config);
    }

    /// <summary>
    /// 禁用 OTLP 导出器 — 插件卸载时调用
    /// </summary>
    public void DisableOtlpExporter() {
        _otlpExporter?.Dispose();
        _otlpExporter = null;
    }

    /// <inheritdoc/>
    public ITelemetrySpan StartSpan(
        string name,
        TelemetrySpanKind kind = TelemetrySpanKind.Internal,
        ITelemetrySpan? parent = null) {
        if (!_config.TracingEnabled) {
            return new NoOpTelemetrySpan(name, kind);
        }

        var activityKind = MapActivityKind(kind);
        var parentActivity = parent is TelemetrySpan realSpan
            ? realSpan.UnderlyingActivity
            : null;

        var activity = parentActivity != null
            ? _activitySource.StartActivity(name, activityKind, parentActivity.Context)
            : _activitySource.StartActivity(name, activityKind);

        if (activity == null) {
            return new NoOpTelemetrySpan(name, kind);
        }

        foreach (var (key, value) in _config.DefaultTags) {
            activity.SetTag(key, value);
        }

        var span = new TelemetrySpan(activity, kind, this);
        ImmutableInterlocked.Update(ref _activeSpans, d => d.SetItem(SpanId.From(activity.SpanId.ToString()), span));
        return span;
    }

    /// <inheritdoc/>
    public ITelemetryCounter GetCounter(string name, string? unit = null, string? description = null) {
        var metric = GetOrAddMetric(name, n => {
            if (!_config.MetricsEnabled) {
                return new NoOpTelemetryCounter(n);
            }

            var counter = _meter.CreateCounter<double>(n, unit, description);
            return new TelemetryCounter(n, counter, _analyticsSink);
        });
        return metric is ITelemetryCounter counter
            ? counter
            : throw new InvalidOperationException(
                $"指标 '{name}' 已注册为 {metric.GetType().Name},不能作为 Counter 获取。请使用与注册时一致的指标类型访问。");
    }

    /// <inheritdoc/>
    public ITelemetryHistogram GetHistogram(string name, string? unit = null, string? description = null) {
        var metric = GetOrAddMetric(name, n => {
            if (!_config.MetricsEnabled) {
                return new NoOpTelemetryHistogram(n);
            }

            var histogram = _meter.CreateHistogram<double>(n, unit, description);
            return new TelemetryHistogram(n, histogram);
        });
        return metric is ITelemetryHistogram histogram
            ? histogram
            : throw new InvalidOperationException(
                $"指标 '{name}' 已注册为 {metric.GetType().Name},不能作为 Histogram 获取。请使用与注册时一致的指标类型访问。");
    }

    /// <inheritdoc/>
    public ITelemetryGauge GetGauge(string name, string? unit = null, string? description = null) {
        var metric = GetOrAddMetric(name, n => {
            if (!_config.MetricsEnabled) {
                return new NoOpTelemetryGauge(n);
            }

            var gauge = _meter.CreateGauge<double>(n, unit, description);
            return new TelemetryGauge(n, gauge);
        });
        return metric is ITelemetryGauge gauge
            ? gauge
            : throw new InvalidOperationException(
                $"指标 '{name}' 已注册为 {metric.GetType().Name},不能作为 Gauge 获取。请使用与注册时一致的指标类型访问。");
    }

    /// <summary>无锁 CAS GetOrAdd — 先读快照检查,不存在再 CAS 添加</summary>
    private ITelemetryMetric GetOrAddMetric(string name, Func<string, ITelemetryMetric> factory) {
        var snapshot = Volatile.Read(ref _metrics);
        if (snapshot.TryGetValue(name, out var existing))
            return existing;
        ImmutableInterlocked.Update(ref _metrics, d => d.ContainsKey(name) ? d : d.Add(name, factory(name)));
        return Volatile.Read(ref _metrics)[name];
    }

    /// <inheritdoc/>
    public IEnumerable<TelemetrySpanData> GetActiveSpans() {
        return Volatile.Read(ref _activeSpans).Values
            .Select(s => s.ToSpanData());
    }

    /// <inheritdoc/>
    public string[] GetRegisteredMetrics() {
        return Volatile.Read(ref _metrics).Keys.ToArray();
    }

    /// <summary>
    /// 从活动 Span 表中移除指定 Span — 由 TelemetrySpan.DisposeAsync 调用
    /// </summary>
    /// <param name="spanId">要移除的 Span 标识</param>
    internal void RemoveActiveSpan(SpanId spanId) {
        ImmutableInterlocked.Update(ref _activeSpans, d => d.Remove(spanId));
    }

    /// <summary>
    /// 异步释放遥测服务 — 关闭所有活动 Span、导出器、监听器、ActivitySource 与 Meter
    /// </summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) {
            return ValueTask.CompletedTask;
        }

        _consoleExporter?.Dispose();
        _consoleExporter = null;
        _otlpExporter?.Dispose();
        _otlpExporter = null;
        _listener.Dispose();
        _activitySource.Dispose();
        _meter.Dispose();
        return new ValueTask(Task.WhenAll(Volatile.Read(ref _activeSpans).Values.Select(span => span.DisposeAsync().AsTask())));
    }

    private static ActivityKind MapActivityKind(TelemetrySpanKind kind) => kind switch {
        TelemetrySpanKind.Internal => ActivityKind.Internal,
        TelemetrySpanKind.Server => ActivityKind.Server,
        TelemetrySpanKind.Client => ActivityKind.Client,
        TelemetrySpanKind.Producer => ActivityKind.Producer,
        TelemetrySpanKind.Consumer => ActivityKind.Consumer,
        _ => ActivityKind.Internal
    };
}