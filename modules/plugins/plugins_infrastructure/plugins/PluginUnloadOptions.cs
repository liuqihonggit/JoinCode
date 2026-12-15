namespace Core.Plugins;

/// <summary>
/// 插件卸载选项 — 控制协作卸载超时和超时后是否强制卸载 ALC
/// </summary>
public sealed class PluginUnloadOptions {
    /// <summary>协作卸载超时时间 — 等待插件自清理的最长时间</summary>
    public TimeSpan CooperativeTimeout { get; init; } = FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions.CooperativeTimeoutMs");
    /// <summary>超时后是否强制卸载 ALC（AssemblyLoadContext）</summary>
    public bool ForceAlcUnloadOnTimeout { get; init; } = true;

    /// <summary>默认卸载选项（5秒超时，强制卸载）</summary>
    public static readonly PluginUnloadOptions Default = new();

    /// <summary>
    /// 快速卸载选项（1秒超时，强制卸载）
    /// </summary>
    public static readonly PluginUnloadOptions Fast = new() {
        CooperativeTimeout = FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions.CooperativeTimeout1Ms"),
        ForceAlcUnloadOnTimeout = true
    };

    /// <summary>
    /// 优雅卸载选项（10秒超时，不强制卸载）
    /// </summary>
    public static readonly PluginUnloadOptions Graceful = new() {
        CooperativeTimeout = FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions.CooperativeTimeout2Ms"),
        ForceAlcUnloadOnTimeout = false
    };

    /// <summary>
    /// 强制卸载选项（立即超时，强制卸载）
    /// </summary>
    public static readonly PluginUnloadOptions Force = new() {
        CooperativeTimeout = TimeSpan.Zero,
        ForceAlcUnloadOnTimeout = true
    };
}

/// <summary>
/// 插件卸载选项构建器 - 支持链式配置
/// </summary>
public sealed class PluginUnloadOptionsBuilder {
    private TimeSpan _cooperativeTimeout = FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions._cooperativeTimeout3Ms");
    private bool _forceAlcUnloadOnTimeout = true;

    private PluginUnloadOptionsBuilder() {
    }

    /// <summary>
    /// 创建新的构建器
    /// </summary>
    public static PluginUnloadOptionsBuilder Create() => new();

    /// <summary>
    /// 从默认选项开始
    /// </summary>
    public static PluginUnloadOptionsBuilder CreateDefault() => Create();

    /// <summary>
    /// 从快速卸载选项开始
    /// </summary>
    public static PluginUnloadOptionsBuilder CreateFast() => Create()
        .WithTimeout(FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions.WithTimeoutMs"))
        .WithForceUnload(true);

    /// <summary>
    /// 从优雅卸载选项开始
    /// </summary>
    public static PluginUnloadOptionsBuilder CreateGraceful() => Create()
        .WithTimeout(FeatureFlagCatalog.GetTimeSpan("PluginUnloadOptions.WithTimeout1Ms"))
        .WithForceUnload(false);

    /// <summary>
    /// 从强制卸载选项开始
    /// </summary>
    public static PluginUnloadOptionsBuilder CreateForce() => Create()
        .WithTimeout(TimeSpan.Zero)
        .WithForceUnload(true);

    /// <summary>
    /// 设置超时时间
    /// </summary>
    public PluginUnloadOptionsBuilder WithTimeout(TimeSpan timeout) {
        if (timeout < TimeSpan.Zero) {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "timeout must be non-negative");
        }
        _cooperativeTimeout = timeout;
        return this;
    }

    /// <summary>
    /// 设置超时时间（秒）
    /// </summary>
    public PluginUnloadOptionsBuilder WithTimeoutSeconds(int seconds) {
        if (seconds < 0) {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "seconds must be non-negative");
        }
        _cooperativeTimeout = TimeSpan.FromSeconds(seconds);
        return this;
    }

    /// <summary>
    /// 设置超时时间（毫秒）
    /// </summary>
    public PluginUnloadOptionsBuilder WithTimeoutMilliseconds(int milliseconds) {
        if (milliseconds < 0) {
            throw new ArgumentOutOfRangeException(nameof(milliseconds), milliseconds, "milliseconds must be non-negative");
        }
        _cooperativeTimeout = TimeSpan.FromMilliseconds(milliseconds);
        return this;
    }

    /// <summary>
    /// 启用强制卸载
    /// </summary>
    public PluginUnloadOptionsBuilder WithForceUnload(bool force) {
        _forceAlcUnloadOnTimeout = force;
        return this;
    }

    /// <summary>
    /// 强制卸载
    /// </summary>
    public PluginUnloadOptionsBuilder ForceUnload() {
        _forceAlcUnloadOnTimeout = true;
        return this;
    }

    /// <summary>
    /// 不强制卸载
    /// </summary>
    public PluginUnloadOptionsBuilder NoForceUnload() {
        _forceAlcUnloadOnTimeout = false;
        return this;
    }

    /// <summary>
    /// 立即卸载（零超时）
    /// </summary>
    public PluginUnloadOptionsBuilder Immediate() {
        _cooperativeTimeout = TimeSpan.Zero;
        return this;
    }

    /// <summary>
    /// 构建插件卸载选项
    /// </summary>
    public PluginUnloadOptions Build() {
        return new PluginUnloadOptions {
            CooperativeTimeout = _cooperativeTimeout,
            ForceAlcUnloadOnTimeout = _forceAlcUnloadOnTimeout
        };
    }
}