namespace JoinCode.Gui.WebHost;

/// <summary>
/// schemastery 序列化信封（宿主 <c>schema.toJSON()</c> 的原样形状）：
/// 根节点 uid 指向 <see cref="Refs"/> 中的实际节点，节点之间同样以 uid 引用。
/// 前端 <c>configForms</c> 用 <c>new Schema(serialized)</c> 还原它校验 <c>value</c>；
/// 信封非法时命名空间停在 loading，界面（如「预览版说明」）不会渲染。
/// </summary>
internal sealed class DshSchemaEnvelope {
    /// <summary>根节点 uid</summary>
    public int Uid { get; set; }
    /// <summary>uid → 节点</summary>
    public Dictionary<string, DshSchemaNode> Refs { get; set; } = [];
}
