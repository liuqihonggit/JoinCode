namespace JoinCode.Gui.WebHost;

/// <summary>vendors/save 参数 — 自定义供应商全部字段均为字符串（与 TUI <c>/vendor add</c> 同一共享模型）。</summary>
internal sealed class DshVendorSaveArgs {
    /// <summary>供应商标识（小写字母开头，可含数字/下划线/连字符）。</summary>
    public string Vendor { get; set; } = string.Empty;
    /// <summary>显示名（留空取标识）。</summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>协议（openai-compatible / anthropic / azure / responses，支持 openai/claude 简写）。</summary>
    public string Protocol { get; set; } = string.Empty;
    /// <summary>接入点 URL。</summary>
    public string Endpoint { get; set; } = string.Empty;
    /// <summary>模型名称。</summary>
    public string Model { get; set; } = string.Empty;
    /// <summary>思考深度（low / medium / high / max / auto，留空默认 auto）。</summary>
    public string Effort { get; set; } = string.Empty;
    /// <summary>API Key 明文（留空表示沿用已保存密钥/环境变量）。</summary>
    public string ApiKey { get; set; } = string.Empty;
    /// <summary>API Key 环境变量名（留空自动派生）。</summary>
    public string ApiKeyEnvVar { get; set; } = string.Empty;
    /// <summary>模型列表拉取相对路径（可选）。</summary>
    public string ModelsEndpoint { get; set; } = string.Empty;
}
