namespace Core.Bridge;

/// <summary>
/// 消息处理器协调器
/// 统一协调所有消息的处理
/// </summary>
public sealed partial class MessageHandlerCoordinator : ServiceEntity {
    private readonly MessageHandlerRegistry _registry;
    private readonly MessageHandlerContext _context;
    private readonly ILogger? _logger;

    /// <summary>
    /// 构造消息处理器协调器 — 注册默认处理器和条件扩展处理器
    /// </summary>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="logger">日志记录器（可选）</param>
    public MessageHandlerCoordinator(MessageHandlerContext context, ILogger? logger = null) {
        _context = context;
        _logger = logger;
        _registry = new MessageHandlerRegistry();
        RegisterDefaultHandlers();
    }

    private void RegisterDefaultHandlers() {
        _registry.RegisterRange(new IMessageHandler[]
        {
            new InitializeHandler(),
            new ToolsListHandler(),
            new ToolsCallHandler(),
            new SkillExecuteHandler(),
            new ControlRequestHandler(),
            new PingHandler()
        });

        // 条件注册扩展处理器 - 仅当对应服务可用时注册
        if (_context.JwtService is not null)
            _registry.Register(new AuthHandler(_context.JwtService));
        if (_context.SessionRunner is not null)
            _registry.Register(new SessionHandler(_context.SessionRunner));
        if (_context.TrustedDeviceStore is not null)
            _registry.Register(new DeviceTrustHandler(_context.TrustedDeviceStore));
        if (_context.WorkSecretStore is not null)
            _registry.Register(new SecretHandler(_context.WorkSecretStore));
        if (_context.PeerSessionManager is not null)
            _registry.Register(new PeerHandler(_context.PeerSessionManager));
    }

    /// <summary>
    /// 处理消息
    /// </summary>
    public async Task<BridgeMessage?> HandleAsync(BridgeMessage message, CancellationToken cancellationToken = default) {
        _logger?.LogDebug("[MessageHandlerCoordinator] 处理消息: {MessageType}", message.Type);

        if (_registry.TryGetHandler(message.Type, out var handler) && handler != null) {
            try {
                return await handler.HandleAsync(message, _context, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogError(ex, "[MessageHandlerCoordinator] 处理消息失败: {MessageType}", message.Type);
                return new ErrorMessage {
                    Code = -32603,
                    Message = $"Internal error: {ex.Message}"
                };
            }
        }

        _logger?.LogWarning("[MessageHandlerCoordinator] 未找到处理器: {MessageType}", message.Type);
        return new ErrorMessage {
            Code = -32601,
            Message = $"Method not found: {message.Type}"
        };
    }

    /// <summary>
    /// 注册自定义处理器
    /// </summary>
    public void RegisterHandler(IMessageHandler handler) {
        _registry.Register(handler);
        _logger?.LogDebug("[MessageHandlerCoordinator] 注册处理器: {MessageType}", handler.MessageType);
    }
}
