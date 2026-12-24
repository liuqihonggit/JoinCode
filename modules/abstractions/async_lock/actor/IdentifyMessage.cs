namespace Core.Utils;

/// <summary>
/// Identify 消息 — 查询 Actor 身份(Akka 对齐)。
/// <para>Actor 收到后自动回复 <see cref="ActorIdentity"/>,无需用户 Handle 处理。</para>
/// </summary>
/// <param name="CorrelationId">关联标识 — 匹配请求和回复</param>
public sealed record IdentifyMessage(object? CorrelationId) : IIdentify;

/// <summary>
/// Actor 身份回复 — Identify 查询的回复消息(Akka 对齐)。
/// </summary>
/// <param name="CorrelationId">关联标识 — 匹配请求和回复</param>
/// <param name="Subject">Actor 引用(null=Actor 不存在)</param>
public sealed record ActorIdentity(object? CorrelationId, IActorLifecycle? Subject);

/// <summary>
/// 死信事件 — 消息发送失败(目标 Actor 不存在)时发布到 EventStream(Akka 对齐)。
/// <para>包含原始消息、发送者、目标路径和失败原因。</para>
/// <para>外部可订阅 EventStream&lt;DeadLetter&gt; 收集死信,计入死信队列或重投。</para>
/// </summary>
/// <param name="Message">未能投递的消息</param>
/// <param name="Sender">发送者(null=无 sender)</param>
/// <param name="Path">目标 Actor 路径</param>
/// <param name="Reason">失败原因</param>
public sealed record DeadLetter(object Message, object? Sender, string Path, string Reason);

/// <summary>
/// 未处理消息事件 — Actor 收到消息但 Handle 不认识时通过 <c>Unhandled(msg)</c> 触发(Akka 对齐)。
/// <para>语义:Actor 在 Handle 中遇到不认识的消息,调 Unhandled(msg) 标记未处理,触发此事件。</para>
/// <para>外部可订阅此事件收集未处理消息,用于调试或日志。</para>
/// </summary>
/// <param name="Message">未处理的消息</param>
/// <param name="Sender">发送者(null=无 sender)</param>
/// <param name="ActorId">目标 Actor Id</param>
public sealed record UnhandledMessage(object Message, object? Sender, ActorId ActorId);

/// <summary>
/// 成功状态消息 — Actor 操作成功时回复,携带结果(Akka Status.Success 对齐)。
/// </summary>
/// <typeparam name="T">结果类型</typeparam>
/// <param name="Result">操作结果</param>
public sealed record StatusSuccess<T>(T Result);

/// <summary>
/// 失败状态消息 — Actor 操作失败时回复,携带异常(Akka Status.Failure 对齐)。
/// </summary>
/// <param name="Exception">失败异常</param>
public sealed record StatusFailure(Exception Exception);

/// <summary>
/// 状态消息工厂 — 创建 Success/Failure 消息(Akka Status 对齐)。
/// </summary>
public static class Status {
    /// <summary>创建成功状态消息</summary>
    /// <typeparam name="T">结果类型</typeparam>
    /// <param name="result">操作结果</param>
    /// <returns>成功状态消息</returns>
    public static object Success<T>(T result) => new StatusSuccess<T>(result);

    /// <summary>创建失败状态消息</summary>
    /// <param name="exception">失败异常</param>
    /// <returns>失败状态消息</returns>
    public static object Failure(Exception exception) => new StatusFailure(exception);
}
