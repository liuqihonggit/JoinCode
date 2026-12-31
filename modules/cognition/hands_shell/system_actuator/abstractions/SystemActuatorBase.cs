namespace Services.SystemActuator;

/// <summary>
/// 系统执行器抽象基类 — 合并原 ProviderBase + CapabilityProvider + ExecutionService
/// 含：静态能力缓存 + 命令构建 + 执行编排 + 环境变量 + 工具方法
/// 子类只需重写命令构建 + 能力检测，无需改基类
/// </summary>
public abstract class SystemActuatorBase : ToolExecutionEntity, ISystemActuator {
    private static ImmutableHamT<SystemActuatorKind, SystemActuatorCapability> _capabilityCache = ImmutableHamT<SystemActuatorKind, SystemActuatorCapability>.Empty;

    /// <summary>
    /// 静态 ProcessStartInfo 构建器 — 供静态方法使用，强制三道防线 + 统一编码
    /// </summary>
    internal static readonly ProcessStartInfoBuilder SharedBuilder =
        new(new ProcessEncodingProvider());

    private readonly SystemActuatorKind _kind;
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly ISandboxManager? _sandboxManager;
    private readonly IPreventSleepService? _preventSleepService;
    private readonly ShellExecutionConfig? _config;

    /// <summary>
    /// 执行器能力描述 — 从静态缓存读取
    /// </summary>
    public SystemActuatorCapability Capability { get; }

    /// <inheritdoc />
    public SystemActuatorKind Kind => _kind;

    /// <inheritdoc />
    public string ShellPath => Capability.ShellPath;

    /// <inheritdoc />
    public string Version => Capability.Version;

    /// <inheritdoc />
    public new string DisplayName => Capability.DisplayName;

    /// <inheritdoc />
    public bool Detached => Capability.Detached;

    /// <summary>session 级别工具生命周期 map（ADR 0152，null 不注册工具生命周期）</summary>
    public SessionToolMap? ToolMap { get; set; }

    /// <summary>当前子代理 ID（ADR 0152，用于关联工具与子代理）</summary>
    public AgentId? CurrentAgentId { get; set; }

    /// <inheritdoc />
    public Encoding OutputEncoding => Capability.OutputEncoding;

    /// <inheritdoc />
    public Encoding ErrorEncoding => Capability.ErrorEncoding;

    /// <summary>
    /// 文件系统
    /// </summary>
    protected IFileSystem Fs => _fs;

    /// <summary>
    /// 日志
    /// </summary>
    protected ILogger? Logger => _logger;

    /// <summary>
    /// 沙箱管理器
    /// </summary>
    protected ISandboxManager? SandboxManager => _sandboxManager;

    /// <summary>
    /// 防休眠服务
    /// </summary>
    protected IPreventSleepService? PreventSleepService => _preventSleepService;

    /// <summary>
    /// 执行配置
    /// </summary>
    protected ShellExecutionConfig? Config => _config;

    /// <summary>
    /// 构造系统执行器基类 — 从静态缓存读取能力描述并初始化各依赖字段
    /// </summary>
    /// <param name="kind">执行器种类</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="sandboxManager">沙箱管理器</param>
    /// <param name="preventSleepService">防休眠服务</param>
    /// <param name="config">Shell 执行配置</param>
    /// <param name="toolUseId">工具使用 ID（用于追踪）</param>
    /// <param name="spanId">跨度 ID（用于链路追踪）</param>
    protected SystemActuatorBase(
        SystemActuatorKind kind,
        IFileSystem fs,
        ILogger? logger = null,
        ISandboxManager? sandboxManager = null,
        IPreventSleepService? preventSleepService = null,
        ShellExecutionConfig? config = null,
        ToolUseId? toolUseId = null,
        SpanId? spanId = null)
        : base(ObjectType.Executor, kind.Id, toolUseId, spanId, GetCachedCapability(kind).DisplayName) {
        _kind = kind;
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _logger = logger;
        _sandboxManager = sandboxManager;
        _preventSleepService = preventSleepService;
        _config = config;
        Capability = GetCachedCapability(kind);
    }

    #region 静态能力缓存

    /// <summary>
    /// 从静态缓存获取能力描述 — 未缓存时抛异常
    /// </summary>
    private static SystemActuatorCapability GetCachedCapability(SystemActuatorKind kind) {
        if (Volatile.Read(ref _capabilityCache).TryGetValue(kind, out var cap)) return cap;
        throw new InvalidOperationException(
            $"SystemActuatorCapability not initialized for {kind.Id}. Call SystemActuatorRegistry.Initialize() first.");
    }

    /// <summary>
    /// 注册能力描述到静态缓存 — 由 SystemActuatorRegistry.Initialize 调用
    /// </summary>
    internal static void RegisterCapability(SystemActuatorCapability capability) {
        ImmutableInterlocked.Update(ref _capabilityCache, d => d.SetItem(capability.Kind, capability));
    }

    #endregion

    #region ISystemActuator — 子类必须实现

    /// <inheritdoc />
    public abstract Task<SystemActuatorExecCommandResult> BuildExecCommandAsync(
        string command, SystemActuatorExecOptions options, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract string[] GetSpawnArgs(string commandString);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, string>> GetEnvironmentOverridesAsync(
        string command, CancellationToken cancellationToken = default) {
        var env = CreateBaseEnvironment();
        AppendExtraEnvironmentVariables(env, command);
        AppendCliAuthorizationEnvironment(env);
        Logger?.LogDebug("{Kind}: injected {Count} environment overrides", Kind, env.Count);
        return Task.FromResult<IReadOnlyDictionary<string, string>>(env);
    }

    /// <summary>
    /// 注入当前 agent 的 CLI 授权 broker 会话 — AsyncLocal 不能跨进程，令牌是唯一可验证载体。
    /// </summary>
    private void AppendCliAuthorizationEnvironment(Dictionary<string, string> env) {
        var scope = SubAgentContext.Current;
        // DSG068：子代理的 CLI broker 会话必须显式拒绝 46 个 ctl 工具；主代理（scope 为空或非子代理）不扣。
        var deniedTools = scope is { IsSubAgent: true }
            ? JoinCode.Abstractions.Tools.ToolPermissionsManifest.LoadDefault().MergeSubAgentDenied(scope.DeniedTools)
            : scope?.DeniedTools ?? [];
        var sessionId = scope?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From("main");
        var authorization = CliAuthorizationBrokerRuntime.EnsureEnvironment(
            scope?.AgentId ?? AgentId.From("main"),
            sessionId,
            scope?.AllowedTools ?? [],
            deniedTools,
            scope?.PermissionMode);
        foreach (var pair in authorization)
            env[pair.Key] = pair.Value;
        env[CliAuthorizationEnvironment.SessionVariable] = sessionId.Value;
        env[CliAuthorizationEnvironment.WorkspaceRootVariable] = SubAgentContext.GetEffectiveCwd(_fs.GetCurrentDirectory());
        AppendAiContextMapEnvironment(env);
    }

    /// <summary>
    /// 把宿主当前生效的 AI 斜杠/上下文地图开关投影给子进程 CLI（含 /compaction 用户配置派生的模式），
    /// 避免 CLI 子进程因未加载会话配置而误判“总开关未开启”。环境变量名从开关目录按枚举取，不写字面量。
    /// </summary>
    private static void AppendAiContextMapEnvironment(Dictionary<string, string> env) {
        SetProjectedFlag(env, JccFeatureFlag.AiSlashInvoke, JccAiContextMapMode.AiSlashEnabled);
        SetProjectedFlag(env, JccFeatureFlag.AiSlashInvokeShadow, JccAiContextMapMode.AiSlashShadow);
        SetProjectedFlag(env, JccFeatureFlag.AiSlashInvokeCompact, JccAiContextMapMode.AiSlashCompactAllowed);
        SetProjectedFlag(env, JccFeatureFlag.ContextMapFold, JccAiContextMapMode.MapFoldEnabled);
        SetProjectedFlag(env, JccFeatureFlag.ContextMapFoldShadow, JccAiContextMapMode.MapFoldShadow);
        SetProjectedFlag(env, JccFeatureFlag.ContextMapRetrieval, JccAiContextMapMode.Retrieval);
    }

    private static void SetProjectedFlag(Dictionary<string, string> env, JccFeatureFlag flag, bool enabled) {
        var definition = FeatureFlagCatalog.Default.Flags[flag.ToString()];
        env[definition.Env] = enabled ? "1" : "0";
    }

    #endregion

    #region 执行逻辑（原 ShellExecutionService）

    /// <inheritdoc />
    public async Task<SystemActuatorExecutionResult> ExecuteAsync(
        string command,
        int? timeout = null,
        string? workingDirectory = null,
        bool disableSandbox = false,
        CancellationToken cancellationToken = default) {
        var commandLine = CommandLine.From(command);
        if (commandLine.IsEmpty)
            return SystemActuatorExecutionResult.FailureResult("Command cannot be empty");

        var cwd = ResolveWorkingDirectory(workingDirectory, disableSandbox);

        if (!_fs.DirectoryExists(cwd)) {
            _logger?.LogWarning("工作目录不存在: {Cwd}，回退到项目根目录", cwd);
            cwd = _fs.GetCurrentDirectory();
            if (!_fs.DirectoryExists(cwd))
                return SystemActuatorExecutionResult.FailureResult($"Working directory does not exist: {cwd}");
        }

        _logger?.LogInformation("Executing {Kind} command: {Command}", Kind, command);

        await using var sleepScope = await PreventSleepScope.CreateAsync(_preventSleepService).ConfigureAwait(false);
        try {
            var useSandbox = !disableSandbox && _sandboxManager is not null && _sandboxManager.IsInSandbox;
            var sandboxTmpDir = useSandbox
                ? (_sandboxManager ?? throw new InvalidOperationException("SandboxManager not available.")).CurrentSandbox?.RootPath
                : null;

            await using var context = await SystemActuatorCommandContext.StartAsync(
                new SystemActuatorStartRequest(
                    new SystemActuatorLaunchTarget(commandLine, DirectoryPath.From(cwd), _fs, this),
                    new SystemActuatorExecControl(Timeout: timeout is > 0 ? Duration.FromMilliseconds(timeout.Value) : null, ShouldAutoBackground: false, UseSandbox: useSandbox, SandboxTmpDir: sandboxTmpDir),
                    new SystemActuatorRuntimeDeps(_logger, ToolMap, CurrentAgentId ?? SubAgentContext.Current?.AgentId, ToolMap?.Clock))).ConfigureAwait(false);

            var result = await context.ResultTask.ConfigureAwait(false);

            _logger?.LogInformation(
                "{Kind} completed: ExitCode={ExitCode}, StdoutLength={StdoutLength}, StderrLength={StderrLength}",
                Kind, result.ExitCode, result.Stdout?.Length ?? 0, result.Stderr?.Length ?? 0);

            return result;
        } catch (OperationCanceledException) { throw; } catch (Exception ex) {
            _logger?.LogError(ex, "{Kind} execution failed: {Command}", Kind, command);
            return SystemActuatorExecutionResult.FailureResult(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ISystemActuatorCommandContext> StartWithBackgroundSupportAsync(
        string command,
        int? timeout = null,
        string? workingDirectory = null,
        bool shouldAutoBackground = true,
        bool disableSandbox = false,
        CancellationToken cancellationToken = default) {
        var commandLine = CommandLine.From(command);
        if (commandLine.IsEmpty)
            throw new ArgumentException("Command cannot be empty", nameof(command));

        var cwd = ResolveWorkingDirectory(workingDirectory, disableSandbox);

        if (!_fs.DirectoryExists(cwd)) {
            _logger?.LogWarning("工作目录不存在: {Cwd}，回退到项目根目录", cwd);
            cwd = _fs.GetCurrentDirectory();
            if (!_fs.DirectoryExists(cwd))
                throw new DirectoryNotFoundException($"Working directory does not exist: {cwd}");
        }

        _logger?.LogInformation("Starting backgroundable command with {Kind}: {Command}", Kind, command);

        await using var sleepScope = await PreventSleepScope.CreateAsync(_preventSleepService).ConfigureAwait(false);

        var useSandbox = !disableSandbox && _sandboxManager is not null && _sandboxManager.IsInSandbox;
        var sandboxTmpDir = useSandbox
            ? (_sandboxManager ?? throw new InvalidOperationException("SandboxManager not available.")).CurrentSandbox?.RootPath
            : null;

        var context = await SystemActuatorCommandContext.StartAsync(
            new SystemActuatorStartRequest(
                new SystemActuatorLaunchTarget(commandLine, DirectoryPath.From(cwd), _fs, this),
                new SystemActuatorExecControl(Timeout: timeout is > 0 ? Duration.FromMilliseconds(timeout.Value) : null, ShouldAutoBackground: shouldAutoBackground, UseSandbox: useSandbox, SandboxTmpDir: sandboxTmpDir),
                new SystemActuatorRuntimeDeps(_logger, ToolMap, CurrentAgentId ?? SubAgentContext.Current?.AgentId, ToolMap?.Clock))).ConfigureAwait(false);

        sleepScope.DetachTo(context.ResultTask);

        return context;
    }

    private string ResolveWorkingDirectory(string? workingDirectory, bool disableSandbox)
        => ResolveWorkingDirectoryCore(workingDirectory, _fs, _sandboxManager, disableSandbox);

    /// <summary>
    /// 解析工作目录核心逻辑 — 提取为 internal static 便于单元测试
    /// 优先级: 显式 workingDirectory > SubAgentContext.CwdOverride > 进程级 cwd
    /// </summary>
    internal static string ResolveWorkingDirectoryCore(
        string? workingDirectory, IFileSystem fs, ISandboxManager? sandboxManager, bool disableSandbox) {
        var cwd = string.IsNullOrEmpty(workingDirectory)
            ? SubAgentContext.GetEffectiveCwd(fs.GetCurrentDirectory())
            : Path.GetFullPath(workingDirectory);

        if (!disableSandbox && sandboxManager != null && sandboxManager.IsInSandbox)
            cwd = sandboxManager.ResolvePath(cwd);

        return cwd;
    }

    #endregion

    #region 环境变量

    private static Dictionary<string, string> CreateBaseEnvironment() {
        return new Dictionary<string, string>(StringComparer.Ordinal) {
            ["CLAUDECODE"] = "1",
            ["GIT_EDITOR"] = "true",
            ["EDITOR"] = "true",
            ["VISUAL"] = "true",
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_ASKPASS"] = "",
            ["GIT_PAGER"] = "cat",
            ["PAGER"] = "cat"
        };
    }

    /// <summary>
    /// 追加额外环境变量 — 子类重写以注入特定环境变量
    /// </summary>
    protected virtual void AppendExtraEnvironmentVariables(
        Dictionary<string, string> env, string command) { }

    #endregion

    #region 通用工具方法（原 ShellProviderBase）

    /// <summary>
    /// 在 PATH 中查找可执行文件
    /// </summary>

    protected string? FindExecutable(string executable, bool excludeCurrentDir = true) {
        try {
            var psi = SharedBuilder.Build(new ProcessOptions {
                FileName = "where.exe",
                ArgumentList = [executable],
                RedirectStandardError = false,
            });

            using var process = Process.Start(psi);
            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

            if (process.ExitCode != 0) return null;

            var paths = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

            if (!excludeCurrentDir)
                return paths.Length > 0 ? paths[0].Trim() : null;

            var cwd = _fs.GetCurrentDirectory().ToLowerInvariant();

            foreach (var candidate in paths) {
                var normalized = Path.GetFullPath(candidate.Trim()).ToLowerInvariant();
                var dir = Path.GetDirectoryName(normalized);
                if (dir is null || (!dir.Equals(cwd, StringComparison.OrdinalIgnoreCase) &&
                    !normalized.StartsWith(cwd + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    return candidate.Trim();
            }

            return null;
        } catch {
            return null;
        }
    }

    /// <summary>
    /// 从环境变量解析路径
    /// </summary>
    protected string? ResolveFromEnvVar(string envVarName) {
        var envPath = Environment.GetEnvironmentVariable(envVarName);
        if (!string.IsNullOrEmpty(envPath) && _fs.FileExists(envPath))
            return envPath;
        return null;
    }

    /// <summary>
    /// 在常见路径中查找文件
    /// </summary>
    protected string? FindInCommonPaths(params string[] paths) {
        foreach (var p in paths)
            if (_fs.FileExists(p)) return p;
        return null;
    }

    /// <summary>
    /// 从候选路径解析执行器路径
    /// </summary>
    protected string ResolveShellPathFromCandidates(
        string envVarName, string pathExecutable, string[] commonPaths, string fallback, bool excludeCurrentDir = true) {
        var envPath = ResolveFromEnvVar(envVarName);
        if (envPath is not null) return envPath;

        var fromPath = FindExecutable(pathExecutable, excludeCurrentDir);
        if (fromPath is not null) return fromPath;

        var commonPath = FindInCommonPaths(commonPaths);
        if (commonPath is not null) return commonPath;

        Logger?.LogWarning("Shell not found via {EnvVar}, PATH, or common paths. Falling back to {Fallback}.", envVarName, fallback);
        return fallback;
    }

    /// <summary>
    /// 执行命令行并返回输出
    /// </summary>
    protected string? ExecuteShellCommand(string fileName, IReadOnlyList<string> args, int timeoutMs = 5000) {
        try {
            var psi = SharedBuilder.Build(new ProcessOptions {
                FileName = fileName,
                ArgumentList = args,
                RedirectStandardError = false,
            });

            using var process = Process.Start(psi);
            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(timeoutMs);

            return process.ExitCode == 0 ? output : null;
        } catch {
            return null;
        }
    }

    #endregion

    #region 跨会话克隆 — 执行器是服务组件，不应跨会话克隆

    /// <summary>
    /// 执行器是可复用的服务组件（持有 IFileSystem/ILogger 等依赖），不是数据实体
    /// 跨会话时应通过 SystemActuatorRegistry.Get() 在目标会话创建新实例，而非克隆
    /// </summary>
    public override Entity Clone(CloneContext context)
        => throw new NotSupportedException(
            $"{GetType().Name} 是服务执行器组件，不应跨会话克隆。" +
            $"请在新会话中通过 SystemActuatorRegistry.Get(Kind) 创建新实例。");

    /// <summary>
    /// 回收判定 — 执行器是服务组件，放宽条件：非 Disposed 且超过 5 分钟无活动即可回收
    /// 避免每次 Registry.Get() 创建的执行器实例在 SessionScope 中无限堆积
    /// </summary>
    public override bool CanReclaim() {
        return LifecycleState != EntityLifecycle.Disposed
            && DateTime.UtcNow - LastActivityAt > SystemActuatorReclaimTimeout;
    }

    /// <summary>执行器回收超时 — 5 分钟无活动</summary>
    private static readonly TimeSpan SystemActuatorReclaimTimeout = FeatureFlagCatalog.GetTimeSpan("SystemActuatorBase.SystemActuatorReclaimTimeoutMs");

    #endregion
}