namespace JoinCode.Gui.WebHost;

/// <summary>pluginManager/listVersionExemptions 结果（本部署无豁免配置）</summary>
internal sealed class DshPluginVersionExemptions {
    /// <summary>按包名分组的豁免版本</summary>
    public Dictionary<string, List<string>> Exemptions { get; set; } = [];
    /// <summary>读取告警（无配置时为空）</summary>
    public List<string> Warnings { get; set; } = [];
}
