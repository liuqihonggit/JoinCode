namespace JoinCode.Gui.WebHost;

/// <summary>pendingConfirmations/resolve 参数。</summary>
internal sealed class DshPendingConfirmationResolveArgs {
    /// <summary>票据 ID。</summary>
    public string Id { get; set; } = "";
    /// <summary>决策（approve / deny）。</summary>
    public string Decision { get; set; } = "";
}
