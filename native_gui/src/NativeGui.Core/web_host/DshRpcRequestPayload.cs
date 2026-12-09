namespace JoinCode.Gui.WebHost;

/// <summary>请求载荷</summary>
internal sealed class DshRpcRequestPayload {
    /// <summary>方法参数（各方法自定义形状）</summary>
    public JsonElement Args { get; set; }
}
