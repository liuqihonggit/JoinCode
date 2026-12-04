namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具绑定工厂 — 把一个工具处理组（handler 类型）实例化为该类型的全部工具处理器。
/// 只在对应工具第一次被调用时执行。
/// </summary>
/// <param name="serviceProvider">DI 容器，供 handler 解析自身构造函数依赖。</param>
/// <param name="cancellationToken">取消令牌。</param>
/// <returns>该 handler 声明的全部工具处理器。</returns>
public delegate List<IToolHandler> ToolBindingFactory(IServiceProvider serviceProvider, CancellationToken cancellationToken);

/// <summary>
/// 工具绑定中心 — 启动期只登记「工具描述」，真正的 handler 实例化推迟到首次调用。
/// </summary>
/// <remarks>
/// 为什么需要这一层：工具描述（名称/描述/JSON Schema）是模型选工具的必要信息，必须在启动期就有；
/// 但 handler 的实例化、以及 handler 所在程序集的加载/JIT 完全可以推迟。
/// 生成器为每个 handler 产出一个按索引编号的绑定工厂，这里的索引是纯整数，
/// 不含任何 handler 类型引用 —— 因此登记 373 个工具不会触发任何 handler 程序集加载。
/// </remarks>
public static class ToolBindingHub {
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, ToolBindingFactory> Factories = new();

    // 绑定缓存必须按 DI 容器隔离：handler 是容器的单例，其构造函数依赖绑定在该容器的生命周期上。
    // 用进程级静态缓存会让同一进程里的第二个会话复用第一个会话（已 Dispose）创建的 handler，
    // 表现为 ObjectDisposedException: Cannot access a disposed object. Object name: 'IServiceProvider'。
    // ConditionalWeakTable 以容器实例为键，容器释放后缓存条目随之回收。
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        IServiceProvider,
        System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<List<IToolHandler>>>> Bindings = new();

    private static System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<List<IToolHandler>>> BindingsFor(IServiceProvider serviceProvider)
        => Bindings.GetValue(
            serviceProvider,
            static _ => new System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<List<IToolHandler>>>());

    /// <summary>登记一个绑定工厂。由源码生成器在模块初始化时调用。</summary>
    /// <param name="index">绑定索引 — 生成器内部编号，进程内唯一。</param>
    /// <param name="factory">该索引对应的 handler 实例化工厂。</param>
    public static void Add(int index, ToolBindingFactory factory) {
        ArgumentNullException.ThrowIfNull(factory);
        Factories[index] = factory;
    }

    /// <summary>按索引取出（必要时首次构建）某 handler 的工具列表。</summary>
    /// <param name="index">绑定索引。</param>
    /// <param name="serviceProvider">DI 容器。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>该 handler 声明的全部工具处理器。</returns>
    /// <exception cref="InvalidOperationException">该索引未登记绑定工厂。</exception>
    public static List<IToolHandler> Bind(int index, IServiceProvider serviceProvider, CancellationToken cancellationToken) {
        var bindings = BindingsFor(serviceProvider);
        var binding = bindings.GetOrAdd(index, static (key, state) => {
            if (!Factories.TryGetValue(key, out var factory))
                throw new InvalidOperationException($"工具绑定 {key} 未登记 — 生成器与运行时不一致");

            return new Lazy<List<IToolHandler>>(
                () => factory(state.Provider, state.Token),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }, (Provider: serviceProvider, Token: cancellationToken));

        try {
            return binding.Value;
        } catch {
            // Lazy 默认把异常也缓存下来 —— 一次瞬时失败（如宿主正在关闭）会让该组工具在
            // 容器生命周期内永久不可用。只在值仍然是自己时才移除，避免误删并发重建的新绑定。
            _ = bindings.TryRemove(new KeyValuePair<int, Lazy<List<IToolHandler>>>(index, binding));
            throw;
        }
    }

    /// <summary>已登记的工厂数量 — 仅用于启动诊断。</summary>
    public static int FactoryCount => Factories.Count;

    /// <summary>
    /// 逐个激活全部已登记的绑定，用于排障「哪些工具在当前环境下真的可用」。
    /// </summary>
    /// <remarks>
    /// 惰性化之后，「handler 构造函数依赖缺失」从启动期推迟到了首次调用期。
    /// 这带来一个可观测性缺口：工具表里有 373 个工具，但其中一部分可能一调用就失败。
    /// 这个自检把缺口补回来 —— 在需要时（<c>JCC_TOOL_SELFTEST=1</c>）一次性把 92 个 handler
    /// 全部实例化，输出成功数与失败原因，等价于改造前「注册期逐个解析」的可见度。
    /// </remarks>
    /// <param name="serviceProvider">DI 容器。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>激活结果报告。</returns>
    public static ToolBindingVerifyReport VerifyAll(IServiceProvider serviceProvider, CancellationToken cancellationToken) {
        var failures = new List<string>();
        var activated = 0;

        foreach (var key in Factories.Keys) {
            try {
                _ = Bind(key, serviceProvider, cancellationToken);
                activated++;
            } catch (Exception ex) {
                failures.Add($"{key}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return new ToolBindingVerifyReport(activated, activated + failures.Count, failures);
    }
}

/// <summary>
/// 工具绑定自检报告。
/// </summary>
/// <param name="Activated">成功激活的 handler 数。</param>
/// <param name="Total">已登记的 handler 总数。</param>
/// <param name="Failures">失败明细，每条形如「索引: 异常类型: 消息」。</param>
public sealed record ToolBindingVerifyReport(int Activated, int Total, IReadOnlyList<string> Failures);

/// <summary>
/// 延迟工具处理器 — 只持有工具描述，执行时才通过 <see cref="ToolBindingHub"/> 唤醒真正的 handler。
/// </summary>
/// <remarks>
/// 与 <see cref="DelegateToolHandler"/> 的可观测行为一致（名称/描述/schema/类型/分组/超时/分类），
/// 唯一差别是「第一次执行」才付出 handler 程序集加载与 JIT 的代价。
/// </remarks>
public sealed class LazyToolHandler : IToolHandler {
    private readonly int _bindingIndex;
    private readonly string _handlerTypeName;
    private readonly IServiceProvider _serviceProvider;

    /// <summary>获取工具名称。</summary>
    public string Name { get; }

    /// <summary>获取工具描述。</summary>
    public string Description { get; }

    /// <summary>获取输入参数模式。</summary>
    public ToolSchema InputSchema { get; }

    /// <summary>获取工具种类。</summary>
    public ToolKind Kind { get; }

    /// <summary>获取工具组名。</summary>
    public string? GroupName { get; }

    /// <summary>获取工具分类。</summary>
    public string? Category { get; }

    /// <summary>获取超时策略。</summary>
    public ToolTimeoutPolicy TimeoutPolicy { get; }

    /// <summary>构造延迟工具处理器。</summary>
    /// <param name="name">工具名称。</param>
    /// <param name="description">工具描述。</param>
    /// <param name="inputSchema">输入参数模式。</param>
    /// <param name="kind">工具种类。</param>
    /// <param name="groupName">工具组名。</param>
    /// <param name="timeoutPolicy">超时策略。</param>
    /// <param name="category">工具分类。</param>
    /// <param name="bindingIndex">绑定索引 — 对应生成器登记的工厂。</param>
    /// <param name="handlerTypeName">handler 类型全名，仅用于诊断信息。</param>
    /// <param name="serviceProvider">DI 容器。</param>
    public LazyToolHandler(
        string name,
        string description,
        ToolSchema inputSchema,
        ToolKind kind,
        string? groupName,
        ToolTimeoutPolicy timeoutPolicy,
        string? category,
        int bindingIndex,
        string handlerTypeName,
        IServiceProvider serviceProvider) {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(description);
        ArgumentNullException.ThrowIfNull(inputSchema);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        Name = name;
        Description = description;
        InputSchema = inputSchema;
        Kind = kind;
        GroupName = groupName;
        TimeoutPolicy = timeoutPolicy;
        Category = category;
        _bindingIndex = bindingIndex;
        _handlerTypeName = handlerTypeName;
        _serviceProvider = serviceProvider;
    }

    /// <summary>执行工具 — 首次执行时唤醒该工具所属的 handler。</summary>
    /// <param name="arguments">工具参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="onProgress">进度回调。</param>
    /// <returns>工具执行结果。</returns>
    /// <exception cref="InvalidOperationException">handler 未能激活，或未声明该工具。</exception>
    public Task<ToolResult> ExecuteAsync(
        Dictionary<string, System.Text.Json.JsonElement> arguments,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null) {
        var bound = ToolBindingHub.Bind(_bindingIndex, _serviceProvider, cancellationToken);
        for (var i = 0; i < bound.Count; i++) {
            if (string.Equals(bound[i].Name, Name, StringComparison.Ordinal))
                return bound[i].ExecuteAsync(arguments, cancellationToken, onProgress);
        }

        throw new InvalidOperationException(
            $"工具 {Name} 的处理器未能在当前环境激活（{_handlerTypeName}）— "
            + "通常是该 handler 的构造函数依赖服务未注册；请检查该工具所属模块的装配清单。");
    }
}
