namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 熔断器开启异常 — 熔断器处于 Open 状态时调用受保护操作抛出
/// </summary>
public sealed class CircuitBreakerOpenException(string message) : Exception(message);
