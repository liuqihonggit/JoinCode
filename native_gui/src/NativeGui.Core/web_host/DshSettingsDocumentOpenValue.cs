namespace JoinCode.Gui.WebHost;

/// <summary>settings/openSettingsDocument 结果（协议要求 <c>{opened:true}</c>）</summary>
internal sealed class DshSettingsDocumentOpenValue {
    /// <summary>是否已交给系统打开</summary>
    public bool Opened { get; set; }
}
