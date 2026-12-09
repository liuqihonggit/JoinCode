namespace JoinCode.Gui.WebHost;

/// <summary>插件清单条目（严格 schema 要求 entryId/moduleName/enabled/fiberPhase）</summary>
internal sealed class DshPluginInventoryEntry {
    /// <summary>条目身份</summary>
    public string EntryId { get; set; } = "";
    /// <summary>模块名</summary>
    public string ModuleName { get; set; } = "";
    /// <summary>是否启用</summary>
    public bool Enabled { get; set; }
    /// <summary>fiber 阶段（无 profile 时 null）</summary>
    public string? FiberPhase { get; set; }
}
