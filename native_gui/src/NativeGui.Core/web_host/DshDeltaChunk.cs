namespace JoinCode.Gui.WebHost;

/// <summary>文本/思考 delta（组装器容忍纯 delta 协议，无需 block-start/block-end）</summary>
internal sealed class DshDeltaChunk {
    /// <summary>delta 类型（text-delta / reasoning-delta）</summary>
    public string Type { get; set; } = "text-delta";
    /// <summary>内容块下标（按块首次出现顺序从 0 分配：思考先到则 0、正文 1；纯正文轮正文 0）</summary>
    public int Index { get; set; }
    /// <summary>本次追加的文本</summary>
    public string Text { get; set; } = "";
}
