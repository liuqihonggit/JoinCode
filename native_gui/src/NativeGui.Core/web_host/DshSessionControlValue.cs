namespace JoinCode.Gui.WebHost;

/// <summary>session/control 基线值</summary>
internal sealed class DshSessionControlValue {
    /// <summary>会话投影（会话 ID → 投影快照）</summary>
    public Dictionary<string, DshSessionProjectionSnapshot> Projections { get; set; } = [];
}
