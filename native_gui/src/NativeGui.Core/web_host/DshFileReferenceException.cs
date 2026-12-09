namespace JoinCode.Gui.WebHost;

/// <summary>文件引用补全失败（code 直接作为 RPC 错误码）</summary>
internal sealed class DshFileReferenceException(string code, string message) : Exception(message) {
    /// <summary>稳定错误码</summary>
    internal string Code { get; } = code;
}
