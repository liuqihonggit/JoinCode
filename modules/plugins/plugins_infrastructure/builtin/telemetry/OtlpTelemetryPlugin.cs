namespace Core.Telemetry;

/// <summary>
/// OTLP 遥测插件 — 根据配置启用 OTLP 导出器（用户自定义遥测服务器）
/// <para>万物皆插件(ADR 0098): 与 TelemetryPlugin(控制台) 同构，卸载禁用导出器，实现可逆效应</para>
/// <para>开关层级: 总开关 JCC_TELEMETRY_ENABLED → 子开关 JCC_TELEMETRY_EXPORT=Otlp → 端点 JCC_TELEMETRY_OTLP_ENDPOINT</para>
/// </summary>
public sealed partial class OtlpTelemetryPlugin : WorkflowPluginBase {
    private TelemetryService? _telemetryService;

    /// <summary>构造 OTLP 遥测插件</summary>
    public OtlpTelemetryPlugin() : base("Telemetry.Otlp") { }

    /// <summary>插件名称</summary>
    public override string Name => "Telemetry.Otlp";

    /// <summary>插件版本</summary>
    public override string Version => "1.0.0";

    /// <summary>插件描述</summary>
    public override string Description => "遥测 OTLP 导出器插件（用户自定义遥测服务器）";

    /// <summary>加载插件 — 无副作用,仅返回成功</summary>
    public override Task<OperationResult> LoadAsync(PluginContext ctx, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Ok());

    /// <summary>初始化插件 — ExportFormat=Otlp 且端点已配置时启用 OTLP 导出器；缺端点时启动诊断告警（不再静默降级）</summary>
    public override Task<OperationResult> InitializeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default) {
        _telemetryService = serviceProvider.GetRequiredService<TelemetryService>();
        var config = _telemetryService.Config;
        if (config.ExportFormat != TelemetryExportFormat.Otlp) {
            return Task.FromResult(OperationResult.Ok());
        }

        if (string.IsNullOrWhiteSpace(config.OtlpEndpoint)) {
            // 修复静默降级: 配了 Otlp 却没给端点必须告警，不能假装没配
            var warn = "[Telemetry.Otlp] JCC_TELEMETRY_EXPORT=Otlp 但未设置 JCC_TELEMETRY_OTLP_ENDPOINT，OTLP 导出未启用";
            serviceProvider.GetService<ILogger<TelemetryService>>()?.LogWarning(warn);
            Diag.WriteLine(warn);
            return Task.FromResult(OperationResult.Ok());
        }

        _telemetryService.EnableOtlpExporter();
        Diag.WriteLine($"[Telemetry.Otlp] OTLP 导出已启用: {config.OtlpEndpoint} (protocol={config.OtlpTransport.ToValue()})");

        // 崩溃快照补报 — 崩溃瞬间进程自身不可靠，下次启动补发历史 dump（ADR 0269 二期）
        _ = ReportCrashDumpsSafeAsync(config, serviceProvider);
        return Task.FromResult(OperationResult.Ok());
    }

    private static async Task ReportCrashDumpsSafeAsync(TelemetryConfig config, IServiceProvider serviceProvider) {
        try {
            var fileSystem = serviceProvider.GetService<IFileSystem>();
            if (fileSystem is null) {
                Diag.WriteLine("[Telemetry.Otlp] IFileSystem 未注册，跳过崩溃快照补报");
                return;
            }
            var reported = await new OtlpLogReporter(fileSystem).ReportPendingCrashDumpsAsync(config).ConfigureAwait(false);
            if (reported > 0) Diag.WriteLine($"[Telemetry.Otlp] 崩溃快照补报完成: {reported} 份 → {config.OtlpEndpoint}");
        } catch (Exception ex) {
            Diag.WriteLine($"[Telemetry.Otlp] 崩溃快照补报异常: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>插件特定清理 — 禁用 OTLP 导出器（Dispose 触发残余 Span/指标 flush）</summary>
    protected override void OnUnload() {
        _telemetryService?.DisableOtlpExporter();
        _telemetryService = null;
    }
}
