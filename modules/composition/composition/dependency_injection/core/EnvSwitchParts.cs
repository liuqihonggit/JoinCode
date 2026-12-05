namespace Core.DependencyInjection;

/// <summary>
/// 环境切换工厂零件 — 供 <c>services/*.yaml</c> 的 <c>envSwitch:</c> 条目按名字引用（ADR 0184）。
/// <para>
/// 每个方法都是无状态静态装配：命中分支与默认分支各一个零件，选择逻辑与 DI Trace 由
/// <see cref="Infrastructure.Configuration.EnvSwitchRegistrar.Select{TService}"/> 统一负责。
/// 这里不读环境变量、不做判断，YAML 声明的是「命中谁、默认谁」。
/// </para>
/// </summary>
public static class EnvSwitchParts {
    /// <summary>命中 <c>JCC_FILE_SYSTEM_MODE=InMemory</c> 时的纯内存文件系统。</summary>
    /// <returns>内存文件系统实现。</returns>
    public static IFileSystem CreateInMemoryFileSystem() => new InMemoryFileSystem();

    /// <summary>文件系统默认分支 — 复用容器里的真实磁盘实现。</summary>
    /// <param name="physical">已注册的物理文件系统。</param>
    /// <returns>物理文件系统实现。</returns>
    public static IFileSystem CreatePhysicalFileSystem(PhysicalFileSystem physical) => physical;

    /// <summary>命中 <c>JCC_FILE_SYSTEM_MODE=InMemory</c> 时的纯内存租约工厂。</summary>
    /// <returns>内存租约工厂。</returns>
    public static IKvStoreLeaseFactory CreateInMemoryKvStoreLeaseFactory() => new InMemoryKvStoreLeaseFactory();

    /// <summary>KV 租约工厂默认分支 — 跨进程原子文件租约（ADR 0139）。</summary>
    /// <returns>Pithos 租约工厂。</returns>
    public static IKvStoreLeaseFactory CreatePithosKvStoreLeaseFactory() =>
        new PithosKvStoreLeaseFactory(Path.Combine(AppDataConstants.Paths.JccDirectory, "kvstore"));

    /// <summary>命中 <c>JCC_HTTP_MODE=Mock</c> 时的模拟 HTTP 提供者。</summary>
    /// <returns>模拟 HTTP 提供者。</returns>
    public static IHttpClientProvider CreateMockHttpClientProvider() => new Infrastructure.Http.MockHttpClientProvider();

    /// <summary>HTTP 提供者默认分支 — 复用容器里的真实实现。</summary>
    /// <param name="defaultProvider">已注册的默认 HTTP 提供者。</param>
    /// <returns>默认 HTTP 提供者。</returns>
    public static IHttpClientProvider CreateDefaultHttpClientProvider(Infrastructure.Http.DefaultHttpClientProvider defaultProvider) =>
        defaultProvider;

    /// <summary>命中 <c>JCC_NOTIFICATION_MODE=Console</c> 时的控制台通知实现。</summary>
    /// <returns>控制台通知实现。</returns>
    public static INotificationService CreateConsoleNotificationService() => new ConsoleNotificationService();

    /// <summary>命中 <c>JCC_TASK_SERVICE_MODE=Memory</c> 时的内存任务服务。</summary>
    /// <param name="taskService">已注册的内存任务服务实现。</param>
    /// <returns>内存任务服务。</returns>
    public static ITaskService CreateMemoryTaskService(TaskService taskService) => taskService;

    /// <summary>命中 <c>JCC_CLOCK_MODE=Fake</c> 时的可控时钟。</summary>
    /// <returns>可控时钟实现。</returns>
    public static IClockService CreateFakeClockService() => new Infrastructure.Time.FakeClockService();

    /// <summary>时钟默认分支 — 复用容器里的真实系统时钟。</summary>
    /// <param name="physicalClock">已注册的物理时钟。</param>
    /// <returns>物理时钟实现。</returns>
    public static IClockService CreatePhysicalClockService(Infrastructure.Time.PhysicalClockService physicalClock) =>
        physicalClock;

    /// <summary>命中 <c>JCC_PROCESS_MODE=NoOp</c> 时的空进程服务。</summary>
    /// <returns>空进程服务。</returns>
    public static IProcessService CreateNoOpProcessService() => new IO.ProcessService.NoOpProcessService();

    /// <summary>进程服务默认分支 — 真实进程实现（日志可选）。</summary>
    /// <param name="builder">进程启动信息构建器。</param>
    /// <param name="sp">容器（取可选日志）。</param>
    /// <returns>物理进程服务。</returns>
    public static IProcessService CreatePhysicalProcessService(
        IO.ProcessService.ProcessStartInfoBuilder builder,
        IServiceProvider sp) =>
        new IO.ProcessService.PhysicalProcessService(
            builder, sp.GetService<ILogger<IO.ProcessService.PhysicalProcessService>>());

    /// <summary>命中 <c>JCC_CONSOLE_MODE=NoOp</c> 时的静默控制台输出。</summary>
    /// <returns>空控制台输出。</returns>
    public static IConsoleOutput CreateNoOpConsoleOutput() => new Infrastructure.IO.NoOpConsoleOutput();

    /// <summary>控制台输出默认分支 — 复用容器里的真实控制台实现。</summary>
    /// <param name="physical">已注册的物理控制台输出。</param>
    /// <returns>物理控制台输出。</returns>
    public static IConsoleOutput CreatePhysicalConsoleOutput(Infrastructure.IO.PhysicalConsoleOutput physical) => physical;

    /// <summary>命中 <c>JCC_RESILIENCE_ENABLED=0</c> 时的韧性提供者 — 零重试策略。</summary>
    /// <param name="inner">已注册的底层 HTTP 提供者。</param>
    /// <returns>带 disabled 策略的韧性提供者。</returns>
    public static IResilientHttpClientProvider CreateDisabledResilientHttpClientProvider(IHttpClientProvider inner) =>
        new Infrastructure.Http.ResilientHttpClientProvider(inner,
            policy: new Infrastructure.Utils.Resilience.ResiliencePolicy {
                Name = "disabled",
                Retry = new Infrastructure.Utils.Resilience.RetryConfig { MaxRetries = 0 },
            });

    /// <summary>韧性层默认分支 — 超时 + 重试 + 熔断。</summary>
    /// <param name="inner">已注册的底层 HTTP 提供者。</param>
    /// <param name="sp">容器（取可选日志）。</param>
    /// <returns>默认策略的韧性提供者。</returns>
    public static IResilientHttpClientProvider CreateResilientHttpClientProvider(
        IHttpClientProvider inner,
        IServiceProvider sp) =>
        new Infrastructure.Http.ResilientHttpClientProvider(
            inner, logger: sp.GetService<ILogger<Infrastructure.Http.ResilientHttpClientProvider>>());
}
