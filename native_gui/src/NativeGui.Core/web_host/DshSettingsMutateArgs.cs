namespace JoinCode.Gui.WebHost;

/// <summary>settings/mutate 参数</summary>
internal sealed class DshSettingsMutateArgs {
    /// <summary>命名空间键</summary>
    public string Ns { get; set; } = "";
    /// <summary>按序应用的编辑操作</summary>
    public List<DshSettingsOp> Ops { get; set; } = [];
    /// <summary>调用方读到的 revision；提供则做乐观并发校验</summary>
    public int? ExpectedRevision { get; set; }
}
