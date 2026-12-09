namespace JoinCode.Gui.WebHost;

/// <summary>
/// <c>llm/listConfigurableProviders</c> 声明项（TASK066 C8）：把引擎可路由供应商声明成
/// 「在某设置命名空间的某路径下可编辑」，前端据此把模型页的行接到 settings 编辑卡片。
/// </summary>
internal sealed class DshConfigurableProvider {
    /// <summary>供应商路由 ID（与 llm/listProviders 的 id 对齐）</summary>
    public string Provider { get; set; } = "";
    /// <summary>显示名（宿主暂用路由 ID）</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>承载该供应商配置的 settings 命名空间</summary>
    public string SettingsNs { get; set; } = "";
    /// <summary>命名空间值中的路径（profiles/{vendor}）</summary>
    public List<string> SettingsPath { get; set; } = [];
}
