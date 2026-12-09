namespace Core.Utils;

/// <summary>
/// Identify 消息接口 — 查询 Actor 身份,Actor 收到后自动回复 <see cref="ActorIdentity"/>(Akka 对齐)。
/// <para>用于查询 Actor 是否存在/可达,获取 Actor 引用。</para>
/// </summary>
public interface IIdentify {
    /// <summary>关联标识 — 匹配请求和回复</summary>
    object? CorrelationId { get; }
}
