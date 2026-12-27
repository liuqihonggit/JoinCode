namespace JoinCode.Gui.WebHost;

/// <summary>vendors/activate 参数</summary>
internal sealed class DshVendorActivateArgs {
    /// <summary>要切换为当前供应商的名称（预设或自定义）。</summary>
    public string Vendor { get; set; } = string.Empty;
}
