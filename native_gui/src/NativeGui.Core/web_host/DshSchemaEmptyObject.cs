namespace JoinCode.Gui.WebHost;

/// <summary>空对象占位（序列化为 <c>{}</c>）</summary>
internal sealed class DshSchemaEmptyObject;
/// <summary>凭据状态</summary>
internal sealed class DshCredentialState {
    /// <summary>是否已配置</summary>
    public bool Configured { get; set; }
    /// <summary>来源（env 等）</summary>
    public string? Source { get; set; }
    /// <summary>是否可写</summary>
    public bool Writable { get; set; }
}
