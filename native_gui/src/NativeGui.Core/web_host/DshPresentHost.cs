namespace JoinCode.Gui.WebHost;

/// <summary>
/// 宿主桌面能力（<c>GET /api/present.host</c>）：交付卡片据此决定是否显示「打开」动作，
/// <see cref="FileManager"/> 只用前端接受的三值（finder/explorer/directory）。
/// </summary>
internal sealed class DshPresentHost {
    /// <summary>宿主名称（展示用）</summary>
    public string Name { get; set; } = "";
    /// <summary>当前环境是否能把文件交给桌面应用</summary>
    public bool Available { get; set; }
    /// <summary>文件管理器种类（null 表示无）</summary>
    public string? FileManager { get; set; }
}
