namespace JoinCode.Gui.WebHost;

/// <summary>模型选择投影（上次使用 / 下次待用，null 表示无）</summary>
internal sealed class DshSessionModelSelectionProjection {
    /// <summary>上次使用的模型</summary>
    public DshModelSelectionRef? LastUsed { get; set; }
    /// <summary>下次将使用的模型</summary>
    public DshModelSelectionRef? Next { get; set; }
}
