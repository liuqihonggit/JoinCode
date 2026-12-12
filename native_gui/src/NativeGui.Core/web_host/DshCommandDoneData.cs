namespace JoinCode.Gui.WebHost;

/// <summary>
/// command/done 事件数据 — 斜杠命令执行结束（成功或失败），前端把 outcome 填进已有命令节点。
/// </summary>
internal sealed class DshCommandDoneData {
    /// <summary>与 command/run 配对的执行标识</summary>
    public string CommandId { get; set; } = "";

    /// <summary>结果类别（success / error）</summary>
    public string Kind { get; set; } = "success";

    /// <summary>给用户看的结果文本（前端渲染在命令节点正文）</summary>
    public string? Text { get; set; }
}
