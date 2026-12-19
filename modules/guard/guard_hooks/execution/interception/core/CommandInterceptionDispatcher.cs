namespace Core.Hooks.Execution.Interception;

/// <summary>
/// 命令拦截调度结果 — 包含最终命令(可能被改写)和短路结果
/// </summary>
/// <param name="FinalCommand">最终命令(经过守卫链式改写后)</param>
/// <param name="ShortCircuitResult">短路结果,null 表示放行(调用方应继续管道)</param>
public sealed record DispatchOutcome(string FinalCommand, ToolResult? ShortCircuitResult);

/// <summary>
/// 命令拦截调度器 — 统一调度守卫链和拦截器链
/// <para>
/// 调度流程:
/// <list type="number">
/// <item>守卫链(按优先级降序):Allow 继续 | Rewrite 改写+继续 | Deny/Redirect 短路 | Handoff 跳到阶段2</item>
/// <item>拦截器链(按优先级降序):Handled 短路 | Continue 继续</item>
/// <item>放行 — 返回 ShortCircuitResult = null,调用方继续管道</item>
/// </list>
/// </para>
/// <para>
/// 设计要点:
/// <list type="bullet">
/// <item>守卫无状态纯决策,拦截器有状态异步处理,分离关注点</item>
/// <item>链式改写 — Rewrite 后继续评估下一个守卫(如 VPN 加代理后 gh pr 再加 --body)</item>
/// <item>Deny/Redirect 优先短路 — 安全拒绝在补全参数之前生效</item>
/// <item>状态机局部化 — 拦截器内部状态(如 sed 两阶段)不暴露给调度器</item>
/// </list>
/// </para>
/// </summary>
public sealed partial class CommandInterceptionDispatcher : ServiceEntity {
    /// <summary>守卫链在 profile 中的消费点 ID（contract: guard）。</summary>
    public const string GuardConsumerId = "command-guard-chain";

    /// <summary>拦截器链在 profile 中的消费点 ID（contract: guard）。</summary>
    public const string InterceptorConsumerId = "command-interceptor-chain";

    private readonly ICommandGuard[] _guards;
    private readonly ICommandInterceptor[] _interceptors;
    private readonly ILogger<CommandInterceptionDispatcher>? _logger;

    /// <summary>
    /// 构造调度器 — DI 注入所有守卫和拦截器，守卫/拦截器顺序均取自 profile 消费点。
    /// <para>TASK100：顺序不再由 <c>orders.yaml</c> 的序号换算，而由
    /// <c>profiles/*.yaml</c> 的 <c>command-guard-chain</c> / <c>command-interceptor-chain</c> 消费点声明（priority 降序）。
    /// profile 缺失时退回实现自带的 Priority（单测/无宿主场景）；
    /// 声明了但实现缺失 → 构造即抛异常，绝不静默漏掉一条守卫/拦截器。</para>
    /// </summary>
    /// <param name="guards">守卫集合(DI 自动收集所有 <see cref="ICommandGuard"/> 实现)</param>
    /// <param name="interceptors">拦截器集合(DI 自动收集所有 <see cref="ICommandInterceptor"/> 实现)</param>
    /// <param name="logger">日志器(可选)</param>
    /// <param name="profiles">Profile 管理器(可选) — 提供守卫链与拦截器链顺序声明</param>
    public CommandInterceptionDispatcher(
        IEnumerable<ICommandGuard> guards,
        IEnumerable<ICommandInterceptor> interceptors,
        ILogger<CommandInterceptionDispatcher>? logger = null,
        JoinCode.Abstractions.Composition.IProfileManager? profiles = null) {
        _guards = JoinCode.Abstractions.Composition.NodeChainOrder.Order(
            guards, profiles, GuardConsumerId, static g => g.Name, static g => g.Priority, "命令守卫");
        _interceptors = JoinCode.Abstractions.Composition.NodeChainOrder.Order(
            interceptors, profiles, InterceptorConsumerId, static i => i.Name, static i => i.Priority, "命令拦截器");
        _logger = logger;
        // 打点：把实际装配顺序打出来 —— 守卫链的先后直接决定谁能先拒绝命令，
        // 顺序只存在于 profile 里，日志是唯一的现实核对口。
        Diag.WriteLine($"[ORDER] command_guards: {string.Join(" > ", _guards.Select(static g => g.Name))}");
        Diag.WriteLine($"[ORDER] command_interceptors: {string.Join(" > ", _interceptors.Select(static i => i.Name))}");
    }

    /// <summary>
    /// 调度命令 — 守卫链 → 拦截器链 → 放行
    /// </summary>
    /// <param name="command">待调度的命令</param>
    /// <param name="context">执行上下文(强类型,透传给守卫和拦截器)</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>调度结果 — ShortCircuitResult 为 null 表示放行,非 null 表示短路</returns>
    public async Task<DispatchOutcome> DispatchAsync(
        string command,
        GuardContext context,
        CancellationToken cancellationToken) {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        // 阶段0: [Flags] 属性检测 — 一次性检测命令拦截属性,用于日志诊断
        var flags = InterceptionFlagDetector.Detect(command, context);
        if (flags != InterceptionFlags.None) {
            _logger?.LogDebug("命令拦截属性: {Flags} ({Command})", flags, command);
        }

        // 阶段1: 守卫链(无状态瞬时决策)
        var (currentCommand, guardOutcome) = RunGuards(command, context);
        if (guardOutcome is not null) {
            return guardOutcome;
        }

        // 阶段2: 拦截器链(有状态异步处理)
        var interceptorOutcome = await RunInterceptorsAsync(currentCommand, context, cancellationToken).ConfigureAwait(false);
        if (interceptorOutcome is not null) {
            return interceptorOutcome;
        }

        // 阶段3: 放行
        return new DispatchOutcome(currentCommand, null);
    }

    private (string Command, DispatchOutcome? Outcome) RunGuards(string command, GuardContext context) {
        var currentCommand = command;
        foreach (var guard in _guards) {
            if (!guard.CanHandle(currentCommand, context)) continue;

            var decision = guard.Evaluate(currentCommand, context);

            if (decision is CommandDecision.Rewrite r) {
                _logger?.LogInformation(
                    "命令改写({Guard}): {Old} → {New}{Reason}",
                    guard.Name, currentCommand, r.NewCommand,
                    r.Reason is null ? null : $" ({r.Reason})");
                currentCommand = r.NewCommand;
                continue;
            }

            if (decision is CommandDecision.Deny d) {
                _logger?.LogInformation("命令拒绝({Guard}): {Reason}", guard.Name, d.Diagnostic.Reason);
                return (currentCommand, new DispatchOutcome(currentCommand, BuildDenyResult(d)));
            }

            if (decision is CommandDecision.Redirect red) {
                _logger?.LogInformation("命令转交({Guard}): → {Target}", guard.Name, red.TargetTool);
                return (currentCommand, new DispatchOutcome(currentCommand, BuildRedirectResult(red)));
            }

            if (decision is CommandDecision.Handoff) {
                _logger?.LogDebug("守卫 {Guard} Handoff,降级到拦截器层", guard.Name);
                break;
            }

            // Allow: 继续下一个守卫
        }
        return (currentCommand, null);
    }

    private async Task<DispatchOutcome?> RunInterceptorsAsync(
        string currentCommand,
        GuardContext context,
        CancellationToken cancellationToken) {
        foreach (var interceptor in _interceptors) {
            if (!interceptor.CanHandle(currentCommand, context)) continue;

            InterceptResult result;
            try {
                result = await interceptor.HandleAsync(currentCommand, context, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) when (!interceptor.IsSafetyCritical) {
                _logger?.LogError(ex, "拦截器 {Name} 处理命令时抛异常,跳过(非安全关键,不阻塞)", interceptor.Name);
                continue;
            } catch (Exception ex) {
                // 安全关键拦截器(默认)故障 → fail-closed 拒绝命令(纵深防御: fail-closed, ADR 0196)
                _logger?.LogError(ex, "安全拦截器 {Name} 内部故障,拒绝命令(fail-closed)", interceptor.Name);
                return new DispatchOutcome(currentCommand, BuildInterceptorFailureResult(interceptor, currentCommand, ex));
            }

            if (result is InterceptResult.Handled h) {
                _logger?.LogDebug("拦截器 {Name} 处理命令(短路)", interceptor.Name);
                return new DispatchOutcome(currentCommand, h.Result);
            }

            // Continue: 继续下一个拦截器
        }
        return null;
    }

    /// <summary>
    /// 构建拒绝结果 — 对齐 <see cref="ToolResultBuilder.Error"/> 模式
    /// </summary>
    private static ToolResult BuildDenyResult(CommandDecision.Deny d) =>
        ToolResultBuilder.Error()
            .WithText(d.Diagnostic.FormattedMessage)
            .WithDiagnostic(d.Diagnostic)
            .Build();

    /// <summary>
    /// 构建安全拦截器故障拒绝结果 — Rust 风格引导报错:
    /// ①为什么拒绝(拦截器内部故障,fail-closed) ②触发参数(命令)
    /// ③哪个守卫层(拦截器名) ④正确做法(重试/上报/换写法)
    /// </summary>
    private static ToolResult BuildInterceptorFailureResult(
        ICommandInterceptor interceptor, string command, Exception ex) {
        var message =
            $"命令被拒绝: 安全拦截器内部故障(fail-closed)\n\n"
            + $"触发命令: {command}\n"
            + $"拦截层: {interceptor.Name} (安全关键拦截器异常: {ex.GetType().Name}: {ex.Message})\n\n"
            + "正确做法: ①检查该命令参数是否异常(异常参数可能触发拦截器解析缺陷)\n"
            + "②若命令合法,更换等价安全写法重试\n"
            + "③若持续出现,上报该拦截器故障(名称见上),勿绕过守卫";
        var diagnostic = ToolDiagnostic.Create("InterceptorFault", message,
            [new DiagnosticDetail("Command", command), new DiagnosticDetail("Interceptor", interceptor.Name), new DiagnosticDetail("Exception", ex.Message)],
            ["更换等价安全写法重试", "若持续出现,上报拦截器故障(勿绕过守卫)"]);
        return ToolResultBuilder.Error()
            .WithText(diagnostic.FormattedMessage)
            .WithDiagnostic(diagnostic)
            .Build();
    }

    /// <summary>
    /// 构建转交引导结果 — 软引导,返回提示文本由 LLM 自行调用目标工具
    /// </summary>
    private static ToolResult BuildRedirectResult(CommandDecision.Redirect red) {
        var builder = ToolResultBuilder.Error().WithText(red.Hint);
        if (red.Diagnostic is not null)
            builder = builder.WithDiagnostic(red.Diagnostic);
        return builder.Build();
    }

    /// <summary>
    /// 获取已排序的守卫列表(诊断/测试用)
    /// </summary>
    public IReadOnlyList<ICommandGuard> GetGuards() => _guards;

    /// <summary>
    /// 获取已排序的拦截器列表(诊断/测试用)
    /// </summary>
    public IReadOnlyList<ICommandInterceptor> GetInterceptors() => _interceptors;
}