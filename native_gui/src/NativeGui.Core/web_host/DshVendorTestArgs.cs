namespace JoinCode.Gui.WebHost;

/// <summary>vendors/test 参数 — 表单当前值；缺省字段回退已保存供应商档案与已存密钥。</summary>
internal sealed class DshVendorTestArgs {
    /// <summary>供应商标识（用于回退已保存配置与密钥、展示文案）。</summary>
    public string Vendor { get; set; } = string.Empty;
    /// <summary>协议字符串。</summary>
    public string Protocol { get; set; } = string.Empty;
    /// <summary>接入点 URL。</summary>
    public string Endpoint { get; set; } = string.Empty;
    /// <summary>模型名称（用于核对是否在返回的模型列表中）。</summary>
    public string Model { get; set; } = string.Empty;
    /// <summary>API Key 明文（留空回退已存密钥/环境变量）。</summary>
    public string ApiKey { get; set; } = string.Empty;
}
