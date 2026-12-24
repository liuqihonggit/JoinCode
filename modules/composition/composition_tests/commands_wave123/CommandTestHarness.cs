namespace Composition.Tests.Commands;

/// <summary>
/// 斜杠命令测试骨架 — 统一 CommandServices/ChatCommandContext 构造与 Console.SetOut 输出捕获
/// <para>必需服务(ChatService/CodeService/PlanService)用 Moq 空实现,可选服务按需注入</para>
/// <para>输出捕获经 Console.SetOut,与命令侧 TerminalHelper.WriteLine 底层同为 Console.Out</para>
/// <para>交互回调(ReadPassword/Prompt)由调用方注入 lambda,模拟真实用户输入形态</para>
/// </summary>
internal static class CommandTestHarness {
    /// <summary>
    /// 构造命令服务包 — 可选服务按需注入,未注入项保持 null 触发命令侧降级分支
    /// </summary>
    /// <param name="fileSystem">文件系统抽象,默认内存实现(0磁盘IO)</param>
    /// <param name="configureDi">DI 注册回调 — 命令通过 GetService 从容器解析的可选服务</param>
    /// <param name="commandRegistry">命令注册表</param>
    /// <param name="permissionManager">权限管理器</param>
    /// <param name="workspaceService">工作区服务</param>
    /// <param name="tokenStorage">OAuth Token 存储</param>
    /// <param name="pkceGenerator">PKCE 生成器</param>
    /// <param name="statusBarData">状态栏数据</param>
    /// <param name="executionSettingsProvider">执行设置提供者</param>
    /// <param name="workflowConfig">工作流配置</param>
    /// <param name="usageTracker">使用量追踪器</param>
    /// <param name="rateLimitTracker">速率限制追踪器</param>
    /// <returns>可直接注入 CommandServiceProvider 的命令服务包</returns>
    internal static CommandServices CreateServices(
        IFileSystem? fileSystem = null,
        Action<IServiceCollection>? configureDi = null,
        ChatCommandRegistry? commandRegistry = null,
        IAgentPermissionManager? permissionManager = null,
        IWorkspaceService? workspaceService = null,
        ITokenStorage? tokenStorage = null,
        IPkceGenerator? pkceGenerator = null,
        StatusBarData? statusBarData = null,
        IExecutionSettingsProvider? executionSettingsProvider = null,
        WorkflowConfig? workflowConfig = null,
        IUsageTracker? usageTracker = null,
        IRateLimitTracker? rateLimitTracker = null) {
        var services = new ServiceCollection();
        configureDi?.Invoke(services);
        return new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fileSystem ?? TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
            CommandRegistry = commandRegistry,
            PermissionManager = permissionManager,
            WorkspaceService = workspaceService,
            TokenStorage = tokenStorage,
            PkceGenerator = pkceGenerator,
            StatusBarData = statusBarData,
            ExecutionSettingsProvider = executionSettingsProvider,
            WorkflowConfig = workflowConfig,
            UsageTracker = usageTracker,
            RateLimitTracker = rateLimitTracker,
        };
    }

    /// <summary>
    /// 构造命令执行上下文 — SessionId 默认非空,交互回调按需注入
    /// </summary>
    /// <param name="services">命令服务包</param>
    /// <param name="arguments">命令参数(不含命令名)</param>
    /// <param name="sessionId">会话标识</param>
    /// <param name="confirm">用户确认回调 — 注入后命令走回调分支,null 走静态 Dialog 降级分支</param>
    /// <param name="prompt">用户输入回调</param>
    /// <param name="readPassword">密码输入回调</param>
    /// <returns>命令执行上下文</returns>
    internal static ChatCommandContext CreateContext(
        CommandServices services,
        string arguments = "",
        SessionId? sessionId = null,
        Func<string, bool>? confirm = null,
        Func<string, string?>? prompt = null,
        Func<string, string?>? readPassword = null) {
        return new ChatCommandContext {
            Arguments = arguments,
            SessionId = sessionId ?? SessionId.From("test-session"),
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(services),
            Confirm = confirm,
            Prompt = prompt,
            ReadPassword = readPassword,
        };
    }

    /// <summary>
    /// 输出捕获互斥锁 — Console.SetOut 是进程全局重定向：嵌套/并发 Capture 段会互相踩
    /// 恢复链（A 存 originalOut→B SetOut→A finally 恢复真 stdout→B finally 恢复到 writerA，
    /// 后续类输出漏进旧 writer）。全局串行化整段 Capture（进出配对、恢复链单调），
    /// 与 command-output Collection 双保险（Collection 只串行同标记类，锁覆盖全部消费方含缺标记类）。
    /// </summary>
    private static readonly SemaphoreSlim CaptureLock = new(1, 1);

    /// <summary>
    /// 最近一次捕获 writer 的宿主引用 — 所有权在此，不由捕获段终结（见 <see cref="CaptureOutputAsync"/> 注释）：
    /// 并行测试类可能仍持有它的引用并晚到写入，故不能 Dispose；留引用也避免"局部变量未释放"的静态检查误判。
    /// </summary>
    private static TextWriter? _retainedCaptureWriter;

    /// <summary>
    /// 执行命令并捕获控制台输出 — SetOut 重定向 StringWriter,finally 恢复原始输出流；
    /// 全局互斥（见 CaptureLock 注释 — CI 实证类间并行输出互串）
    /// </summary>
    /// <para>
    /// 捕获 writer **不 Dispose**（CI run #1361 实证）：<c>Console.Out</c> 是进程全局态，
    /// 捕获段期间并行的非捕获类（如 DebugLogCommandTest）会读到这个 writer 的引用，
    /// 若其写入晚于捕获段结束，就会撞上已关闭的 <see cref="StringWriter"/>
    /// （<c>ObjectDisposedException: Cannot write to a closed TextWriter</c>）。
    /// 写入方的时机不可知，故 writer 生命周期不能由本方法单方面终结；
    /// StringWriter 只包一个本方法持有的 StringBuilder，无外部资源可放，不 Dispose 无泄漏。
    /// </para>
    /// <typeparam name="T">命令执行结果类型</typeparam>
    /// <param name="action">待执行的命令调用</param>
    /// <returns>(命令结果, 捕获的输出文本)</returns>
    internal static async Task<(T Result, string Output)> CaptureOutputAsync<T>(Func<Task<T>> action) {
        await CaptureLock.WaitAsync();
        try {
            var output = new StringBuilder();
            var originalOut = Console.Out;
            var writer = new StringWriter(output);
            // 所有权转移给静态字段（不 Dispose）：Console.Out 是进程全局，捕获段期间并行的
            // 非捕获测试类会拿到这个 writer 的引用，写入时机晚于捕获段结束时不能撞上"已关闭"
            _retainedCaptureWriter = writer;
            Console.SetOut(writer);
            try {
                var result = await action();
                return (result, output.ToString());
            } finally {
                Console.SetOut(originalOut);
            }
        } finally {
            CaptureLock.Release();
        }
    }
}
