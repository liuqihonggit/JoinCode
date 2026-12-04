namespace Infrastructure.Configuration;

/// <summary>
/// 环境变量切换注册器 — 根据环境变量值在 DI 容器中注册不同实现，并写入 DI Trace 日志
/// </summary>
public static class EnvSwitchRegistrar {
    /// <summary>
    /// 根据环境变量值注册 TService 的不同实现（含默认工厂）
    /// </summary>
    /// <typeparam name="TService">服务类型</typeparam>
    /// <param name="services">DI 服务集合</param>
    /// <param name="envVar">环境变量名</param>
    /// <param name="altMode">替代模式标识值</param>
    /// <param name="altFactory">替代模式工厂</param>
    /// <param name="defaultFactory">默认模式工厂</param>
    /// <returns>DI 服务集合（链式调用）</returns>
    public static IServiceCollection AddEnvSwitch<TService>(
        this IServiceCollection services,
        JccEnvVar envVar,
        string altMode,
        Func<IServiceProvider, TService> altFactory,
        Func<IServiceProvider, TService> defaultFactory)
        where TService : class {
        var mode = EnvHelper.Get(envVar);
        var serviceName = typeof(TService).Name;
        if (string.Equals(mode, altMode, StringComparison.OrdinalIgnoreCase)) {
            services.AddSingleton<TService>(sp => TraceFactory(altFactory, serviceName, altMode, sp));
        } else {
            services.AddSingleton<TService>(sp => TraceFactory(defaultFactory, serviceName, "Default", sp));
        }

        return services;
    }

    /// <summary>
    /// 根据环境变量值注册 TService 的替代实现；环境变量不匹配时不注册
    /// </summary>
    /// <typeparam name="TService">服务类型</typeparam>
    /// <param name="services">DI 服务集合</param>
    /// <param name="envVar">环境变量名</param>
    /// <param name="altMode">替代模式标识值</param>
    /// <param name="altFactory">替代模式工厂</param>
    /// <returns>DI 服务集合（链式调用）</returns>
    public static IServiceCollection AddEnvSwitch<TService>(
        this IServiceCollection services,
        JccEnvVar envVar,
        string altMode,
        Func<IServiceProvider, TService> altFactory)
        where TService : class {
        var mode = EnvHelper.Get(envVar);
        var serviceName = typeof(TService).Name;
        if (string.Equals(mode, altMode, StringComparison.OrdinalIgnoreCase)) {
            services.AddSingleton<TService>(sp => TraceFactory(altFactory, serviceName, altMode, sp));
        }

        return services;
    }

    /// <summary>
    /// 按环境变量选择注册描述符 —— 服务清单 <c>envSwitch:</c> 条目的运行期实现（ADR 0184）。
    /// <para>
    /// 命中值忽略大小写比较；命中注册 <paramref name="matchFactory"/>，未命中注册
    /// <paramref name="missFactory"/>；未命中且没有默认工厂时返回 <see langword="null"/>（调用方跳过注册）。
    /// 两条分支都经 <see cref="TraceFactory{TService}"/> 打点，与手写 <c>AddEnvSwitch</c> 行为一致。
    /// </para>
    /// </summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="envVar">环境变量枚举。</param>
    /// <param name="matchValue">命中值。</param>
    /// <param name="serviceName">服务名（日志用）。</param>
    /// <param name="matchFactory">命中分支工厂。</param>
    /// <param name="missFactory">未命中分支工厂；<see langword="null"/> 表示不注册。</param>
    /// <param name="lifetime">生命周期（默认 singleton）。</param>
    /// <returns>注册描述符；未命中且无默认分支时为 <see langword="null"/>。</returns>
    public static ServiceDescriptor? Select<TService>(
        JccEnvVar envVar,
        string matchValue,
        string serviceName,
        Func<IServiceProvider, TService> matchFactory,
        Func<IServiceProvider, TService>? missFactory,
        Microsoft.Extensions.DependencyInjection.ServiceLifetime lifetime = Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton)
        where TService : class {
        var mode = EnvHelper.Get(envVar);
        if (string.Equals(mode, matchValue, StringComparison.OrdinalIgnoreCase)) {
            return new ServiceDescriptor(
                typeof(TService), sp => TraceFactory(matchFactory, serviceName, matchValue, sp), lifetime);
        }

        return missFactory is null
            ? null
            : new ServiceDescriptor(
                typeof(TService), sp => TraceFactory(missFactory, serviceName, "Default", sp), lifetime);
    }

    /// <summary>
    /// 包装工厂调用，前后写入 DI Trace 日志，便于诊断 DI 构建过程
    /// </summary>
    /// <typeparam name="TService">服务类型</typeparam>
    /// <param name="factory">原始工厂</param>
    /// <param name="serviceName">服务名称（用于日志）</param>
    /// <param name="mode">模式标识（用于日志）</param>
    /// <param name="sp">DI 服务提供者</param>
    /// <returns>工厂创建的服务实例</returns>
    public static TService TraceFactory<TService>(
        Func<IServiceProvider, TService> factory,
        string serviceName,
        string mode,
        IServiceProvider sp) where TService : class {
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteDiTrace($"[DI] + {serviceName} ({mode})");
        var svc = factory(sp);
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteDiTrace($"[DI] - {serviceName} ({mode})");
        return svc;
    }
}