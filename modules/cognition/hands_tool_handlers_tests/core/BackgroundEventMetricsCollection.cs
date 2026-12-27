namespace Hands.ToolHandlers.Tests.Core;

/// <summary>
/// <see cref="JoinCode.Abstractions.Interfaces.BackgroundEventMetrics"/> 是进程级静态计数器。
/// 用 before/after 差值断言增量的测试必须归入同一 xUnit Collection 串行执行，
/// 否则跨测试类并行会把其他用例的计数算进差值，产生偶发的 +1 失败。
/// </summary>
[CollectionDefinition("BackgroundEventMetrics")]
public sealed class BackgroundEventMetricsCollection {
}
