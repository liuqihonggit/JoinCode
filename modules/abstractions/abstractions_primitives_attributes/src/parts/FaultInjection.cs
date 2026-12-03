namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 零件级故障注入测试接缝 — 由 <c>JCC_FAULT_AT=part:&lt;partId&gt;</c> 触发。
/// <para>
/// TASK164 §5.4 D3：纵深防御要求「在指定零件的解析/调用处抛出明确错误，且不产生半装配状态」。
/// 因此注入点放在解析入口（<c>NodeServiceResolver.TryResolve</c>、服务清单加载）而不是散落在各中间件内部，
/// 一个断言就能证明装配层不会带病继续。
/// </para>
/// <para>
/// 零开销约定：环境变量在类型初始化时读一次并缓存；未设置时 <see cref="ThrowIfTargeted"/> 
/// 只做一次静态布尔判断，不分配、不格式化、不触盘。
/// </para>
/// <para>
/// 归属说明：本文件由 P0 提供**最小可用实现**，保证 A 波次可独立编译与真机验收；
/// P5 接管语义扩展（多目标、命中计数、前缀匹配）时保持 <see cref="ThrowIfTargeted"/> 签名不变。
/// </para>
/// </summary>
public static class FaultInjection {
    /// <summary>故障注入目标（<c>part:&lt;partId&gt;</c>）；未设置为 <see langword="null"/>。</summary>
    private static readonly string? Target = Environment.GetEnvironmentVariable("JCC_FAULT_AT");

    /// <summary>是否已配置故障注入（未配置时全部调用点走零开销分支）。</summary>
    public static bool IsEnabled => !string.IsNullOrWhiteSpace(Target);

    /// <summary>判断某零件是否被指定为注入目标。</summary>
    /// <param name="partId">零件 ID（<c>consumer:node</c> 或 <c>service/IXxx</c>）。</param>
    /// <returns>命中返回 <see langword="true"/>。</returns>
    public static bool IsTargeted(string partId) {
        if (!IsEnabled || string.IsNullOrEmpty(partId)) return false;
        var target = Target!;
        return target.Length == 5 + partId.Length
            && target.StartsWith("part:", StringComparison.OrdinalIgnoreCase)
            && string.CompareOrdinal(target, 5, partId, 0, partId.Length) == 0;
    }

    /// <summary>
    /// 取注入目标零件 ID（已去掉 <c>part:</c> 前缀）。
    /// <para>供装配层在建表时校验「目标是否真的存在」——拼错的幽灵目标不该静默通过。</para>
    /// </summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>取得合法目标返回 <see langword="true"/>。</returns>
    public static bool TryGetTarget([NotNullWhen(true)] out string? partId) {
        partId = null;
        if (Target is not { Length: > 5 } raw) return false;
        if (!raw.StartsWith("part:", StringComparison.OrdinalIgnoreCase)) return false;
        var value = raw[5..];
        if (value.Length == 0) return false;
        partId = value;
        return true;
    }

    /// <summary>
    /// 若 <paramref name="partId"/> 是注入目标则抛错（fail-closed：绝不返回半成品实例）。
    /// </summary>
    /// <param name="partId">零件 ID。</param>
    /// <exception cref="InvalidOperationException">命中注入目标时抛出，消息带 <c>[FAULT]</c> 与处置提示。</exception>
    public static void ThrowIfTargeted(string partId) {
        if (!IsTargeted(partId)) return;
        throw new InvalidOperationException(
            $"{PartDiagTags.Fault} 故障注入命中零件 '{partId}'（JCC_FAULT_AT={Target}）。" +
            "处置: 这是纵深防御验收的预期失败；去掉 JCC_FAULT_AT 或改注入目标后重试。");
    }
}
