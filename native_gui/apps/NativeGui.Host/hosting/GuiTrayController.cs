namespace JoinCode.Gui.Hosting;

/// <summary>
/// 系统托盘宿主（右下角常驻图标）：关闭主窗口只隐藏到托盘，进程与引擎继续运行（不打断在跑回合）；
/// 托盘单击或菜单「显示主窗口」恢复窗口，菜单「退出 JoinCode」才真正结束进程。
/// </summary>
internal sealed class GuiTrayController : IDisposable {
    private readonly Window _window;
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly TrayIcon _tray;
    private bool _exitRequested;
    private int _disposed;

    private GuiTrayController(Window window, IClassicDesktopStyleApplicationLifetime desktop, TrayIcon tray) {
        _window = window;
        _desktop = desktop;
        _tray = tray;
    }

    /// <summary>给主窗口挂上托盘图标与关闭到托盘行为（必须在应用生命周期初始化期间调用）。</summary>
    internal static GuiTrayController Attach(Window window, IClassicDesktopStyleApplicationLifetime desktop) {
        var showItem = new NativeMenuItem("显示主窗口");
        var exitItem = new NativeMenuItem("退出 JoinCode");
        var menu = new NativeMenu();
        menu.Items.Add(showItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        var tray = new TrayIcon {
            Icon = GuiAppIcon.Shared,
            ToolTipText = "JoinCode",
            Menu = menu,
            IsVisible = true,
        };
        var application = Application.Current ?? throw new InvalidOperationException("Application.Current 为空：托盘必须在应用初始化后挂接");
        TrayIcon.SetIcons(application, new TrayIcons { tray });
        var controller = new GuiTrayController(window, desktop, tray);
        showItem.Click += (_, _) => controller.ShowMainWindow();
        exitItem.Click += (_, _) => controller.ExitApplication();
        tray.Clicked += (_, _) => controller.ShowMainWindow();
        window.Closing += controller.OnWindowClosing;
        App.LogDiag("[tray] attached");
        return controller;
    }

    /// <summary>从托盘/最小化恢复主窗口并激活到前台。</summary>
    internal void ShowMainWindow() {
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>托盘菜单「退出」：真正关闭窗口并结束消息循环（引擎/宿主随窗口关闭释放）。</summary>
    internal void ExitApplication() {
        _exitRequested = true;
        _desktop.Shutdown();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e) {
        // 退出菜单与系统关机/注销放行；用户点窗口关闭按钮则隐藏到托盘。
        if (_exitRequested || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        e.Cancel = true;
        _window.Hide();
        App.LogDiag("[tray] window hidden to tray");
    }

    /// <summary>移除托盘图标并解除窗口关闭挂钩（幂等）。</summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _window.Closing -= OnWindowClosing;
        _tray.IsVisible = false;
        TrayIcon.SetIcons(Application.Current ?? throw new InvalidOperationException("Application.Current 为空：托盘必须在应用初始化后卸载"), null);
        App.LogDiag("[tray] disposed");
    }
}
