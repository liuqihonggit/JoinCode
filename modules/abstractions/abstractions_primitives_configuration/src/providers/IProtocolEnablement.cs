namespace JoinCode.Abstractions.Configuration.Providers;

/// <summary>
/// 协议启用判定（TASK151 §8.2）— profile 消费点 <c>llm-providers</c> 的声明在配置层的投影。
/// <para>LLM 层的 <c>LlmProviderDeclaration</c> 会在**请求期**拒绝未声明的协议，但那时供应商配置
/// 已经改完了：用户先看到「已切换」，下一轮请求才报 <c>[LLM-PROVIDER-DISABLED]</c>，
/// 自然以为是自己的操作错了。切换期需要一个同源的判据，把拒绝提前到配置还没动的时候。</para>
/// <para>「同源」是硬要求：两处判据必须来自同一份 profile 声明，否则会出现
/// 「切换放行、请求拒绝」或反过来的分裂。</para>
/// </summary>
public interface IProtocolEnablement {
    /// <summary>该协议是否在 profile 中声明启用（未声明任何协议时视为全部启用，与请求期一致）。</summary>
    /// <param name="protocol">协议类型。</param>
    /// <returns>启用返回 true。</returns>
    bool IsEnabled(ProtocolKind protocol);

    /// <summary>
    /// 取未启用时的处置建议 — 与 <see cref="IsEnabled"/> 互补的 TryGet 形态（JCC11005）。
    /// <para>文案由实现方与请求期错误对齐，避免同一件事两种说法。</para>
    /// </summary>
    /// <param name="protocol">协议类型。</param>
    /// <param name="reason">未启用时的可读原因；已启用时为 <see cref="string.Empty"/>。</param>
    /// <returns>未启用返回 true（<paramref name="reason"/> 有效）。</returns>
    bool TryDescribeDisabled(ProtocolKind protocol, out string reason);
}
