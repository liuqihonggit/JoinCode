namespace JoinCode.Gui.WebHost;

/// <summary>schemastery 节点（type + meta + 子节点 uid 表）</summary>
internal sealed class DshSchemaNode {
    /// <summary>类型名（string / object / number / array ...）</summary>
    public string Type { get; set; } = "";
    /// <summary>元信息（default 等）</summary>
    public DshSchemaMeta Meta { get; set; } = new();
    /// <summary>对象字段名 → 子节点 uid（非对象节点为空表，schemastery 容忍）</summary>
    public Dictionary<string, int> Dict { get; set; } = [];
    /// <summary>dict/array 的元素节点 uid（schemastery 的 inner；对象节点省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Inner { get; set; }
}
