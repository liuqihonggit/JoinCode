namespace JoinCode.Gui.WebHost;

/// <summary>DSH 生成的远程契约：具名参数统一收在 request 下（生成器里 wire="request"）</summary>
internal sealed class DshRequestEnvelope<TRequest> where TRequest : new() {
    /// <summary>参数体</summary>
    public TRequest Request { get; set; } = new();
}
