namespace JoinCode.Gui.WebHost;

/// <summary>模型选择的精简形状（协议里 reasoningEffort 可选，缺失时不能输出 null）</summary>
internal sealed class DshModelSelectionRef {
    /// <summary>供应商</summary>
    public string Provider { get; set; } = "";
    /// <summary>模型</summary>
    public string Model { get; set; } = "";
}
