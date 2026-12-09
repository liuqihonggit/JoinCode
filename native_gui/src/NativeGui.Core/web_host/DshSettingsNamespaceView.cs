namespace JoinCode.Gui.WebHost;

/// <summary>命名空间视图（settings/describe / settings/mutate 返回项）</summary>
internal sealed class DshSettingsNamespaceView {
    /// <summary>是否自动生成</summary>
    public bool AutoGenerate { get; set; }
    /// <summary>命名空间键</summary>
    public string Ns { get; set; } = "";
    /// <summary>值 schema（未知为 null）</summary>
    public JsonElement Schema { get; set; }
    /// <summary>生效值</summary>
    public JsonElement Value { get; set; }
    /// <summary>默认值层</summary>
    public JsonElement Base { get; set; }
    /// <summary>用户覆盖层</summary>
    public JsonElement User { get; set; }
    /// <summary>生效时机（DSH 目前仅 live）</summary>
    public string Applies { get; set; } = "live";
    /// <summary>密钥字段标记</summary>
    public List<DshSettingsSecretFlag> Secrets { get; set; } = [];
    /// <summary>写入代数</summary>
    public int Revision { get; set; }
}
