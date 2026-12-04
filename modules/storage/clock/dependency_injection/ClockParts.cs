namespace JoinCode.Clock.DependencyInjection;

/// <summary>
/// Clock 装配的工厂零件（ADR 0182）——装配由 services/engine.yaml 的 goal 场景声明，这里只负责「怎么造」。
/// <para>
/// 这些零件共享同一个特征：无法用「实现类型 → 服务类型」的纯类型注册表达（别名、显式构造选择）。
/// </para>
/// </summary>
public static class ClockParts {
    /// <summary>
    /// <see cref="IAgentRunner"/> 别名 — 指向同一 <see cref="IGoalEngine"/> 实例。
    /// <para>Goal 引擎本身就是 agent runner，别名让消费方按自己的语义解析到同一个单例。</para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>Goal 引擎实例（以 IAgentRunner 视角返回）。</returns>
    public static IAgentRunner CreateAgentRunner(IServiceProvider services) =>
        (IAgentRunner)services.GetRequiredService<IGoalEngine>();
}
