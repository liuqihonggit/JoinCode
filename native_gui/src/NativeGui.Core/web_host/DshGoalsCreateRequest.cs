namespace JoinCode.Gui.WebHost;

/// <summary>目标创建请求（objective 必填）</summary>
internal sealed class DshGoalsCreateRequest {
    /// <summary>目标描述</summary>
    public string Objective { get; set; } = "";
}
