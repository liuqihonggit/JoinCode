namespace Clock.Tests.Unit.DependencyInjection;

public sealed class ServiceRegistrationTests {
    /// <summary>
    /// IAgentRunner 别名工厂是 AddGoalServices 保留的唯一职责 —— Goal 实体服务本身
    /// 已由 services/engine.yaml 的 goal 场景声明（ADR 0180 §6），由宿主调场景入口注册。
    /// </summary>
    [Fact]
    public void AddClockServices_RegistersAgentRunnerAliasFactory() {
        var services = new ServiceCollection();

        services.AddClockServices();

        var descriptor = Assert.Single(services, s => s.ServiceType == typeof(IAgentRunner));
        Assert.NotNull(descriptor.ImplementationFactory);
    }

    /// <summary>AddGoalServices 同样保留别名工厂，不重复注册清单里的 Goal 服务。</summary>
    [Fact]
    public void AddGoalServices_RegistersAgentRunnerAliasFactoryOnly() {
        var services = new ServiceCollection();

        services.AddGoalServices();

        var descriptor = Assert.Single(services, s => s.ServiceType == typeof(IAgentRunner));
        Assert.NotNull(descriptor.ImplementationFactory);
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IGoalEngine));
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IGoalEvaluator));
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IGoalHeartbeat));
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IGoalGraphTemplateRegistry));
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IGoalEnginePostConfigure));
    }

    [Fact]
    public void AddClockServices_ReturnsSameServiceCollection_ForChaining() {
        var services = new ServiceCollection();

        var result = services.AddClockServices();

        Assert.Same(services, result);
    }

    [Fact]
    public void AddGoalServices_ReturnsSameServiceCollection_ForChaining() {
        var services = new ServiceCollection();

        var result = services.AddGoalServices();

        Assert.Same(services, result);
    }
}
