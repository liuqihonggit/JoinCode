namespace Core.Bridge;

/// <summary>
/// 客户端错误事件参数
/// </summary>
public partial class BridgeClientErrorEventArgs : EventArgs {
    /// <summary>异常对象</summary>
    public Exception Exception { get; }
    /// <summary>错误消息</summary>
    public string Message { get; }

    /// <summary>
    /// 构造客户端错误事件参数
    /// </summary>
    /// <param name="exception">异常对象</param>
    /// <param name="message">错误消息</param>
    public BridgeClientErrorEventArgs(Exception exception, string message) {
        Exception = exception;
        Message = message;
    }
}
