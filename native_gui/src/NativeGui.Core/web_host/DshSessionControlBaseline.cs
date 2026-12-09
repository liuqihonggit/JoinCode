namespace JoinCode.Gui.WebHost;

/// <summary>session/control 基线项</summary>
internal sealed class DshSessionControlBaseline {
    /// <summary>固定为 baseline</summary>
    public string Type { get; set; } = "baseline";
    /// <summary>基线值</summary>
    public DshSessionControlValue Value { get; set; } = new();
}
