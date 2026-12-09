namespace JoinCode.Gui.WebHost;

/// <summary>credentials/set 参数</summary>
internal sealed class DshCredentialsSetArgs {
    /// <summary>凭据引用名（如 <c>DEEPSEEK_API_KEY</c>）</summary>
    public string Ref { get; set; } = "";
    /// <summary>明文密钥（只写不读）</summary>
    public string Value { get; set; } = "";
}
