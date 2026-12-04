// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Core.Tests.DependencyInjection;

/// <summary>
/// ServiceRegistration.AddBridgeServices 拆分后的 internal 子方法确定性测试。
/// <para>验证每个子方法注册了正确的 ServiceDescriptor（ServiceType + Lifetime），无 IO/无异步/无时序依赖。</para>
/// <para>用 extern alias composition（在 GlobalUsings.cs 声明）消解 ServiceRegistration 跨程序集同名冲突。</para>
/// </summary>
public sealed partial class ServiceRegistrationTest {
    private static ServiceCollection CreateServices() => new();

    /// <summary>
    /// 断言 services 中存在指定类型 + 生命周期的 ServiceDescriptor。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    private static void ShouldHaveSingleton<TService>(IServiceCollection services) {
        var descriptor = services.FirstOrDefault(d => d.ServiceType == typeof(TService));
        descriptor.Should().NotBeNull($"应注册 {typeof(TService).Name}");
        descriptor!.Lifetime.Should().Be(Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton, $"{typeof(TService).Name} 应为 Singleton");
    }

    /// <summary>
    /// 两个维护后台服务已迁入 resources/composition/services/di.yaml（ADR 0180），
    /// RegisterSubAgentStallDefense 不再手写 AddHostedService。这里守它们仍实现 IHostedService
    /// （清单 hosted 判定与 AddHostedService 发码的前提），清单声明本身由 Verify-PartCatalog 与运行期验收覆盖。
    /// </summary>
    [Fact]
    public void StallDefenseServices_ImplementHostedService() {
        typeof(SubAgentStallDefenseHostedService).Should().BeAssignableTo<IHostedService>("应由清单按 hosted 发码");
        typeof(SessionToolMapMonitoringHostedService).Should().BeAssignableTo<IHostedService>("应由清单按 hosted 发码");
    }

    /// <summary>
    /// BridgeConfig / SubAgent*Options / BridgeApiClient / TransportConfiguration 已迁入
    /// services/*.yaml 的工厂零件声明（ADR 0182）；五条管道也改由 services/bridge.yaml 的
    /// 工厂零件 BridgePipelineParts 声明（场景 bridge-pipelines），
    /// 这里守装配入口确实把场景子集取了回来（管道本体顺序由实现类自身保证）。
    /// </summary>
    [Fact]
    public void AddBridgeServices_OrchestratesPipelineRegistrations() {
        var services = CreateServices();
        CompositionServiceRegistration.AddBridgeServices(services);
        ShouldHaveSingleton<MiddlewarePipeline<V1BridgeInitContext>>(services);
        ShouldHaveSingleton<MiddlewarePipeline<V2BridgeInitContext>>(services);
        ShouldHaveSingleton<MiddlewarePipeline<HandleWorkContext>>(services);
        ShouldHaveSingleton<MiddlewarePipeline<ShutdownContext>>(services);
        ShouldHaveSingleton<MiddlewarePipeline<BridgeRunContext>>(services);
    }
}
