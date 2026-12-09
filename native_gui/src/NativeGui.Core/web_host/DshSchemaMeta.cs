namespace JoinCode.Gui.WebHost;

/// <summary>schemastery 元信息（只保留需回传给前端的键，未设置的键省略）</summary>
internal sealed class DshSchemaMeta {
    /// <summary>默认值（对象默认值此处只需空对象占位；volatile 已在投影阶段剔除，不回传）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshSchemaEmptyObject? Default { get; set; }
}
