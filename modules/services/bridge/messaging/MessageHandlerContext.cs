namespace Core.Bridge;

/// <summary>
/// 消息处理器上下文
/// 封装处理消息所需的依赖，避免参数爆炸
/// </summary>
public sealed record MessageHandlerContext(
    IPlanService? PlanService = null,
    IChatService? ChatService = null,
    ICodeService? CodeService = null,
    IToolRegistry? ToolRegistry = null,
    ISkillService? SkillService = null,
    ILogger? Logger = null,
    BridgeJwtService? JwtService = null,
    BridgeSessionRunner? SessionRunner = null,
    ITrustedDeviceStore? TrustedDeviceStore = null,
    IWorkSecretStore? WorkSecretStore = null,
    PeerSessionManager? PeerSessionManager = null,
    ICacheService? CacheService = null);

/// <summary>
/// 消息处理器接口
/// 参考 TS 原版 的消息处理模式
/// </summary>
public interface IMessageHandler {
    /// <summary>消息类型标识</summary>
    string MessageType { get; }

    /// <summary>
    /// 异步处理消息
    /// </summary>
    /// <param name="message">待处理的 Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>处理后的响应消息</returns>
    Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default);
}
