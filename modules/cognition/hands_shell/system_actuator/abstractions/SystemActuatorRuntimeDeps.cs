namespace Services.SystemActuator;

/// <summary>系统执行器运行时依赖 — 日志、工具生命周期 map、子代理标识与活跃时钟。</summary>
public sealed record SystemActuatorRuntimeDeps(
    ILogger? Logger = null,
    SessionToolMap? ToolMap = null,
    AgentId? AgentId = null,
    IActiveRuntimeClock? Clock = null);