namespace JoinCode.Pipe;

/// <summary>
/// 管道服务注册 — 向 DI 容器注册 Bridge 管道相关服务
/// </summary>
public static class PipeServiceRegistration {
    /// <summary>
    /// 注册管桥服务 — 将 BridgePipeHostedService 注册为托管服务，装配心跳、路由注册器和桥接服务器
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>追加注册后的服务集合</returns>
    public static IServiceCollection RegisterPipeServices(this IServiceCollection services) {
        // BridgePipeHostedService — 由 services/cli.yaml 的 bridge-pipe 场景声明
        // （service: IHostedService + CliParts 工厂零件，ADR 0183）
        services.AddJccScenarioServices("bridge-pipe");

        return services;
    }
}