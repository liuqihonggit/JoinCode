namespace JoinCode.Gui.WebHost;

/// <summary>session/control 实时投影帧（帧类型固定 projection，单键整值替换）</summary>
internal sealed class DshSessionControlProjection {
    /// <summary>帧类型（baseline 之外的实时替换帧）</summary>
    public string Type { get; set; } = "projection";
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>投影键（plan / permissions / ...）</summary>
    public string Key { get; set; } = "";
    /// <summary>整值</summary>
    public JsonElement Value { get; set; }
    /// <summary>投影水位（客户端按 key 取大值）</summary>
    public long Seq { get; set; }
}
