namespace Core.Query.DToT;

/// <summary>图内保留目标字。</summary>
internal static class DToTReservedTargets {
    /// <summary>放行旧链路。</summary>
    public const string Pass = "__pass__";
    /// <summary>确定性短路回显。</summary>
    public const string ShortCircuitEcho = "__short_circuit_echo__";
    /// <summary>异常/超时统一落点。</summary>
    public const string FailOpen = "__fail_open__";

    /// <summary>保留字集合。</summary>
    public static readonly FrozenSet<string> All = new[] { Pass, ShortCircuitEcho, FailOpen }.ToFrozenSet(StringComparer.Ordinal);
}
