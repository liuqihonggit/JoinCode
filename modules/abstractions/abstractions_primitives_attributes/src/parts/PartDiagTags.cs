namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 零件化相关诊断标签常量 — 与 TASK164 §5.5 的标签清单一一对应。
/// <para>
/// 统一常量而非各处分字符串字面量：门禁脚本与真机 grep 都按这些字面量取证，
/// 一旦有人手打错一个字符（<c>[PART_CATALOG]</c>），取证就静默失效。
/// </para>
/// </summary>
public static class PartDiagTags {
    /// <summary>零件目录汇总：<c>[PART-CATALOG] nodes=.. services=.. parked=..</c>。</summary>
    public const string PartCatalog = "[PART-CATALOG]";

    /// <summary>组合装配（服务清单加载、禁用、生命周期覆盖）。</summary>
    public const string Compose = "[COMPOSE]";

    /// <summary>停放台账（已登记但明确不参与组合的零件）。</summary>
    public const string Parked = "[PARKED]";

    /// <summary>Profile 分片解析（include 链、外部覆盖）。</summary>
    public const string ProfileFragment = "[PROFILE-FRAGMENT]";

    /// <summary>故障注入命中（<c>JCC_FAULT_AT</c>）。</summary>
    public const string Fault = "[FAULT]";
}
