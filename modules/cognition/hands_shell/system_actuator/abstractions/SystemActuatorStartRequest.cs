namespace Services.SystemActuator;

/// <summary>系统执行器启动请求 — 把 StartAsync 的 12 个参数收敛为单一请求对象。</summary>
public sealed record SystemActuatorStartRequest(
    SystemActuatorLaunchTarget Target,
    SystemActuatorExecControl Control,
    SystemActuatorRuntimeDeps Deps);