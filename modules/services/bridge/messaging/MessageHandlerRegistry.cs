namespace Core.Bridge;

/// <summary>
/// 消息处理器注册表
/// 统一管理所有消息处理器
/// </summary>
public sealed class MessageHandlerRegistry {
    private readonly Dictionary<string, IMessageHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 注册消息处理器
    /// </summary>
    /// <param name="handler">消息处理器实例</param>
    public void Register(IMessageHandler handler) {
        _handlers[handler.MessageType] = handler;
    }

    /// <summary>
    /// 批量注册消息处理器
    /// </summary>
    /// <param name="handlers">消息处理器集合</param>
    public void RegisterRange(IEnumerable<IMessageHandler> handlers) {
        foreach (var handler in handlers) {
            Register(handler);
        }
    }

    /// <summary>
    /// 尝试获取指定消息类型的处理器
    /// </summary>
    /// <param name="messageType">消息类型</param>
    /// <param name="handler">输出的处理器实例</param>
    /// <returns>是否找到处理器</returns>
    public bool TryGetHandler(string messageType, out IMessageHandler? handler) {
        return _handlers.TryGetValue(messageType, out handler);
    }

    /// <summary>
    /// 获取所有已注册的处理器
    /// </summary>
    /// <returns>消息类型到处理器的只读字典</returns>
    public IReadOnlyDictionary<string, IMessageHandler> GetAllHandlers() {
        return _handlers;
    }
}
