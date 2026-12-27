namespace JoinCode.Gui.Theming;

/// <summary>
/// 应用图标（窗口标题栏 / 任务栏 / 右下角托盘共用）。PNG 经 csproj AvaloniaResource 嵌入程序集，
/// 单 exe 发布不依赖旁路文件；csproj 的 ApplicationIcon 用同一设计的 .ico 作为 exe 资源图标。
/// </summary>
internal static class GuiAppIcon {
    private static WindowIcon? _shared;

    /// <summary>窗口与托盘共用的图标实例（懒加载一次；须在 UI 线程首次访问）。</summary>
    internal static WindowIcon Shared => _shared ??= Load();

    private static WindowIcon Load() {
        using var stream = AssetLoader.Open(new Uri("avares://jcc-gui/Assets/jcc-256.png"));
        return new WindowIcon(stream);
    }
}
