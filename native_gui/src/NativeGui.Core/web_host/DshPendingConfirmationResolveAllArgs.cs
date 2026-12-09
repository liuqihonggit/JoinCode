namespace JoinCode.Gui.WebHost;

/// <summary>pendingConfirmations/resolveAll 参数。</summary>
internal sealed class DshPendingConfirmationResolveAllArgs {
    /// <summary>决策（approve / deny）。</summary>
    public string Decision { get; set; } = "";
}
