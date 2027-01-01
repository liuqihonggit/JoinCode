namespace Core.Telemetry;

/// <summary>
/// 遥测插件 — 根据配置启用控制台导出器
/// <para>万物皆插件(ADR 0098): 从 TelemetryService 构造时硬编码迁移为插件加载</para>
/// <para>卸载时禁用导出器,实现可逆效应</para>
/// </summary>
public sealed partial class TelemetryPlugin : WorkflowPluginBase {
    private TelemetryService? _telemetryService;

    /// <summary>构造遥测插件</summary>
    public TelemetryPlugin() : base("Telemetry") { }

    /// <summary>插件名称</summary>
    public override string Name => "Telemetry";

    /// <summary>插件版本</summary>
    public override string Version => "1.0.0";

    /// <summary>插件描述</summary>
    public override string Description => "遥测控制台导出器插件";

    /// <summary>加载插件 — 无副作用,仅返回成功</summary>
    public override Task<OperationResult> LoadAsync(PluginContext ctx, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Ok());

    /// <summary>初始化插件 — 根据遥测配置启用控制台导出器；Prometheus 格式告警降级（pull 型导出需常驻 metrics 端口，产品暂无此宿主形态，ADR 0269）</summary>
    public override Task<OperationResult> InitializeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default) {
        _telemetryService = serviceProvider.GetRequiredService<TelemetryService>();
        var config = _telemetryService.Config;
        if (config.ExportFormat == TelemetryExportFormat.Console) {
            var logger = serviceProvider.GetService<ILogger<TelemetryService>>();
            _telemetryService.EnableConsoleExporter(logger);
        } else if (config.ExportFormat == TelemetryExportFormat.Prometheus) {
            // 消除静默降级: Prometheus 是 pull 模型，需要常驻进程暴露 /metrics 端口才有意义，
            // 短命 CLI 进程拉不起端口；当前唯一接入路径是 OTLP（push），此处必须告警而非装死
            var warn = "[Telemetry] JCC_TELEMETRY_EXPORT=Prometheus 未接线（pull 型导出需常驻 metrics 端口），导出已停用；请改用 Otlp（JCC_TELEMETRY_OTLP_ENDPOINT）";
            serviceProvider.GetService<ILogger<TelemetryService>>()?.LogWarning(warn);
            Diag.WriteLine(warn);
        }
        return Task.FromResult(OperationResult.Ok());
    }

    /// <summary>插件特定清理 — 禁用控制台导出器</summary>
    protected override void OnUnload() {
        _telemetryService?.DisableConsoleExporter();
        _telemetryService = null;
    }
}