
namespace Core.DependencyInjection;

/// <summary>
/// 核心服务注册器 — 注册 Composition 层的核心服务（API 客户端、代码安全、提示、文件操作、工具、基础设施）。
/// <para>本类为 partial，与 <see cref="ServiceRegistration"/> 的其他 partial 定义（Kernel/NewServices/Brain/Bridge/CodeIndex/Mcp/Skills）共同组成完整的 DI 注册入口。</para>
/// </summary>
public static partial class ServiceRegistration {
    /// <summary>
    /// 注册核心服务：API 客户端、代码安全、提示服务、系统提示提供者等。
    /// <para>大部分服务通过 清单声明自动注册，本方法仅补充未被自动注册覆盖的部分。</para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddCoreServices(this IServiceCollection services) {
        // HttpClient — 由清单声明驱动注册（SharedHttpClient）

        // LspServiceDeps — 由清单声明驱动注册（构造函数参数均为可选 DI 接口）

        // QueryLoopServices — 由清单声明驱动注册（构造函数参数均为可选 DI 接口）

        // Chat/ChatAdmin/ChatInit 管道 — 由 [RegisterMiddleware] + 清单条目 + 生成器自动注册

        // IStore<AppState> — 由清单声明驱动注册（AppStateStore）

        services.AddApiClientServices();

        // ICommandClassifier, IShellMiddleware, Shell 中间件管道 — 清单声明 + [RegisterMiddleware] 自动注册
        services.AddCodeSecurityServices();

        services.AddPromptServices();

        // ISystemPromptProvider — 由清单声明驱动注册（DefaultSystemPromptProvider）
        // SystemPromptProviderOptions — 由清单声明驱动注册（SyncSystemPromptProviderOptions）


        // MemdirOptions — 已移至 AddVaultServices 统一注册

        return services;
    }

    /// <summary>
    /// 注册文件操作服务：绑定 <see cref="FileOperationConfig"/> 配置（含验证）。
    /// <para>IFileSystem / IKvStoreLeaseFactory 的 <c>JCC_FILE_SYSTEM_MODE</c> 切换由
    /// <c>services/misc_io.yaml</c> 的 <c>envSwitch:</c> 条目声明（ADR 0184）。</para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddFileOperationServices(this IServiceCollection services) {
        // IFileSystem — 由 services/misc_io.yaml 的 envSwitch 条目声明（JCC_FILE_SYSTEM_MODE，ADR 0184）
        // 默认 Physical（真实磁盘），InMemory=纯内存0磁盘IO（调试/E2E测试用）

        services.AddOptions<FileOperationConfig>()
            .BindConfiguration("Workflow:FileOperation")
            .Validate(config => ServiceRegistrationConfigValidator.ValidateFileOperationConfig(config), L.T(StringKey.FileOperationConfigValidationFailed))
            .ValidateOnStart();

        // IKvStoreLeaseFactory — 由 services/misc_io.yaml 的 envSwitch 条目声明
        // 默认 PithosKvStoreLeaseFactory（租约模式+跨进程原子文件租约，ADR 0139），InMemory=纯内存

        // IKvStore — 短租约适配器（每次操作 Acquire→执行→Dispose，遵守 ADR 0139 短租约协议）
        // 修复: gh 缓存(GitHubToolHandlers/GhCacheService)此前因 IKvStore 未注册而 NoOp → 永远 miss 每次网络重下
        // 不直接注册 PithosKvStore 单例: 进程级持库绕过跨进程锁会与常驻进程冲突(SST 损坏),短租约才是协议正道
        // 由 services/misc_io.yaml 清单注册（ADR 0180 / ADR 0181 D2）。

        // FileOperationConfig — 由 services/di.yaml 的工厂零件 CoreParts 声明（ADR 0183）

        return services;
    }

    /// <summary>
    /// 注册工具服务：绑定 <see cref="ShellExecutionConfig"/> 配置（含验证），支持环境变量覆盖超时参数，
    /// 并注册 <see cref="LongRunningTaskRegistry"/>（超时续期任务注册表）。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddToolServices(this IServiceCollection services) {
        services.AddOptions<ShellExecutionConfig>()
            .BindConfiguration("Workflow:ShellExecution")
            .Validate(config => ServiceRegistrationConfigValidator.ValidateShellExecutionConfig(config), "ShellExecutionConfig 验证失败")
            .ValidateOnStart();

        // ShellExecutionConfig — 由 services/di.yaml 的工厂零件 CoreParts 声明（ADR 0183）
        // 支持环境变量覆盖: JCC_ABSOLUTE_TIMEOUT_SECONDS, JCC_RESUME_TIMEOUT_SECONDS

        // SystemActuatorBase — 已改为静态缓存，不再 DI 注册
        // SystemActuatorRegistry 在 SystemActuatorInitializer 中初始化（替代原 SystemActuatorRegistry + SystemActuatorRegistry）

        // LongRunningTaskRegistry（超时续期任务注册表）由 services/tools.yaml 清单注册

        return services;
    }

    /// <summary>
    /// 注册基础设施服务：HttpClientFactory、韧性层（ResilientHttpClientProvider）、
    /// IBrowserAutomationService 与进程编码构建器。
    /// <para>IHttpClientProvider / IClockService / INotificationService / ITaskService /
    /// IProcessService / IConsoleOutput 的运行期切换已改由 <c>services/*.yaml</c> 的
    /// <c>envSwitch:</c> 条目声明（ADR 0184），本方法只保留无法用「等于命中值」表达的
    /// 正文分支（韧性策略、浏览器自动化反向判定）与纯基础设施注册。</para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services) {
        RegisterHttpClientFactory(services);
        // IHttpClientProvider / IClockService / INotificationService / ITaskService /
        // IProcessService / IConsoleOutput 的环境切换 — 由 services/*.yaml 的 envSwitch 条目声明（ADR 0184）
        RegisterResilientHttpClientProviderSwitch(services);
        RegisterBrowserAutomationSwitch(services);
        RegisterProcessEncodingServices(services);
        return services;
    }

    /// <summary>
    /// 启用 IHttpClientFactory — HttpMessageHandler 生命周期由 IHttpClientFactory 池化管理，避免 socket 耗尽。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    internal static void RegisterHttpClientFactory(IServiceCollection services) {
        services.AddHttpClient();
    }

    /// <summary>
    /// 注册 IResilientHttpClientProvider 韧性层切换 — JCC_RESILIENCE_ENABLED≠0 启用超时+重试+熔断，否则禁用韧性策略。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    internal static void RegisterResilientHttpClientProviderSwitch(IServiceCollection services) {
        var resilienceEnabled = EnvHelper.Get(JccEnvVar.ResilienceEnabled) is not "0";
        if (resilienceEnabled) {
            services.AddSingleton<IResilientHttpClientProvider>(sp => {
                var inner = sp.GetRequiredService<IHttpClientProvider>();
                var logger = sp.GetService<ILogger<Infrastructure.Http.ResilientHttpClientProvider>>();
                return new Infrastructure.Http.ResilientHttpClientProvider(inner, logger: logger);
            });
        } else {
            services.AddSingleton<IResilientHttpClientProvider>(sp => {
                var inner = sp.GetRequiredService<IHttpClientProvider>();
                return new Infrastructure.Http.ResilientHttpClientProvider(inner,
                    policy: new Infrastructure.Utils.Resilience.ResiliencePolicy {
                        Name = "disabled",
                        Retry = new Infrastructure.Utils.Resilience.RetryConfig { MaxRetries = 0 },
                    });
            });
        }
    }

    /// <summary>
    /// 注册 IBrowserAutomationService 环境切换 — JCC_BROWSER_AUTOMATION≠Puppeteer 时用 NoOpBrowserAutomationService。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    internal static void RegisterBrowserAutomationSwitch(IServiceCollection services) {
        var browserMode = EnvHelper.Get(JccEnvVar.BrowserAutomation);
        if (!string.Equals(browserMode, "Puppeteer", StringComparison.OrdinalIgnoreCase)) {
            services.AddSingleton<IBrowserAutomationService>(sp =>
                EnvSwitchRegistrar.TraceFactory(_ => new NoOpBrowserAutomationService(), "IBrowserAutomationService", "NoOp", sp));
        }
    }

    /// <summary>
    /// 注册进程编码与启动信息构建器 — IProcessEncodingProvider + ProcessStartInfoBuilder（统一编码 + 三道防线）。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    internal static void RegisterProcessEncodingServices(IServiceCollection services) {
        services.TryAddSingleton<IO.ProcessService.ProcessEncodingProvider>();
        services.TryAddSingleton<IProcessEncodingProvider>(sp => sp.GetRequiredService<IO.ProcessService.ProcessEncodingProvider>());

        services.TryAddSingleton<IO.ProcessService.ProcessStartInfoBuilder>();
        services.TryAddSingleton<IProcessStartInfoBuilder>(sp => sp.GetRequiredService<IO.ProcessService.ProcessStartInfoBuilder>());
    }

}

/// <summary>
/// ServiceRegistration 配置验证器 — 纯计算验证方法，独立类避免跨程序集 ServiceRegistration partial 类型冲突。
/// </summary>
public static class ServiceRegistrationConfigValidator {
    /// <summary>
    /// 验证 FileOperationConfig 的 4 个范围约束 — 纯计算，供确定性测试覆盖。
    /// </summary>
    internal static bool ValidateFileOperationConfig(FileOperationConfig config) {
        if (config.MaxReadSize < 1024 || config.MaxReadSize > 1024L * 1024 * 1024) return false;
        if (config.MaxWriteSize < 1024 || config.MaxWriteSize > 1024 * 1024 * 1024) return false;
        if (config.BufferSize < 512 || config.BufferSize > 1024 * 1024) return false;
        if (config.BinaryDetectionBufferSize < 1024 || config.BinaryDetectionBufferSize > 64 * 1024) return false;
        return true;
    }

    /// <summary>
    /// 验证 ShellExecutionConfig 的 2 个范围约束 — 纯计算，供确定性测试覆盖。
    /// </summary>
    internal static bool ValidateShellExecutionConfig(ShellExecutionConfig config) {
        if (config.MaxOutputBytes < 1024 || config.MaxOutputBytes > 1024 * 1024) return false;
        if (config.DefaultTimeoutSeconds < 1 || config.DefaultTimeoutSeconds > 3600) return false;
        return true;
    }

    /// <summary>
    /// 应用环境变量覆盖到 ShellExecutionConfig — 纯计算（env 值以参数传入），供确定性测试覆盖。
    /// <para>JCC_ABSOLUTE_TIMEOUT_SECONDS: TryParse + ≥0 校验</para>
    /// <para>JCC_RESUME_TIMEOUT_SECONDS: TryParse + ≥60 校验</para>
    /// </summary>
    internal static ShellExecutionConfig ApplyEnvOverrides(ShellExecutionConfig config, string? envAbsolute, string? envResume) {
        var newAbsolute = int.TryParse(envAbsolute, out var absSeconds) && absSeconds >= 0 ? absSeconds : config.AbsoluteTimeoutSeconds;
        var newResume = int.TryParse(envResume, out var resumeSeconds) && resumeSeconds >= 60 ? resumeSeconds : config.ResumeTimeoutSeconds;
        return config with { AbsoluteTimeoutSeconds = newAbsolute, ResumeTimeoutSeconds = newResume };
    }
}