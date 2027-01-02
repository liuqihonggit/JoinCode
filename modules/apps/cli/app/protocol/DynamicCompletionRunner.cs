namespace JoinCode.App.Protocol;

/// <summary>
/// 动态候选源执行器（ADR 0271 / TASK424 P4 / TASK425 P16）— 委托 L0 共享
/// <see cref="JoinCode.Abstractions.Protocol.ProtocolDynamicRunner"/>；白名单/超时/解析/降级逻辑
/// 不再在宿主层重复实现，兄弟 exe 本地补全与宿主跨 exe 补全共用同一执行器。
/// </summary>
internal static class DynamicCompletionRunner {
    /// <summary>异步执行动态候选源（供协议补全入口 await 调用）。</summary>
    public static Task<CompletionOutcome> ResolveAsync(JccProtocol protocol, DynamicSource source) =>
        JoinCode.Abstractions.Protocol.ProtocolDynamicRunner.ResolveAsync(protocol, source);
}
