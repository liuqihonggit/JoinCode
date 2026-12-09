namespace JoinCode.Gui.WebHost;

/// <summary>会话订阅地址（kind=session 时为普通会话；子代理地址暂不支持）</summary>
internal sealed class DshSessionAddress {
    /// <summary>地址种类</summary>
    public string Kind { get; set; } = "session";
    /// <summary>持久化会话身份</summary>
    public string SessionId { get; set; } = "";
}
