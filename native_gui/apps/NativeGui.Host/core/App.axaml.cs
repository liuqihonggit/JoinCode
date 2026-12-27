namespace JoinCode.Gui;

/// <summary>
/// Avalonia 应用入口定义。
/// </summary>
public sealed partial class App : Application {
    private GuiTrayController? _tray;

    /// <summary>桌面主程序单实例门（Program 抢锁后挂这里；App 负责监听重复启动的唤起信号）。</summary>
    internal static GuiSingleInstance? SingleInstance { get; set; }

    /// <summary>桌面生命周期（RequestExit 用：/exit、/upgrade apply 拉起更新器后退出主进程）。</summary>
    private static IClassicDesktopStyleApplicationLifetime? s_desktop;

    /// <summary>请求结束桌面进程（由 UI 线程调用；窗口按 ApplicationShutdown 放行、托盘随 Exit 释放）。</summary>
    internal static void RequestExit() {
        App.LogDiag("[App] exit requested");
        s_desktop?.Shutdown();
    }

    /// <summary>初始化应用</summary>
    public override void Initialize() {
        App.LogDiag("[App] Initialize begin");
        AvaloniaXamlLoader.Load(this);
        GuiAppResources.Register(this);
        App.LogDiag("[App] Initialize end");
    }

    /// <summary>框架初始化完成时处理</summary>
    public override void OnFrameworkInitializationCompleted() {
        App.LogDiag("[App] OnFrameworkInitializationCompleted begin");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog(e.ExceptionObject as Exception ?? new Exception("未知"));
        TaskScheduler.UnobservedTaskException += (_, e) => {
            WriteCrashLog(e.Exception);
            e.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            s_desktop = desktop;
            var args = Environment.GetCommandLineArgs();
            if (args.Contains("--webui-smoke")) {
                // 自研 WebUI 冒烟（ADR 0138 遗留对照路径，file:// + chrome.webview 桥）
                var pagePath = Path.Combine(AppContext.BaseDirectory, "webui", "index.html");
                desktop.MainWindow = new WebUiWindow(new Uri(pagePath).AbsoluteUri, ResolveWebViewProfile(), smoke: true);
                App.LogDiag("[App] WebUiWindow(smoke) created");
            } else {
                // DSH 前端整体托管（ADR 0143）— 默认路径：回环 HTTP/WS 宿主 + WebView2
                var window = new DshWebUiWindow(ResolveWebViewProfile());
                desktop.MainWindow = window;
                // 托盘常驻：默认 OnLastWindowClose 会在窗口隐藏到托盘时直接退出，改为显式 Shutdown（托盘菜单「退出」）。
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _tray = GuiTrayController.Attach(window, desktop);
                SingleInstance?.Listen(() => Dispatcher.UIThread.Post(() => _tray?.ShowMainWindow()));
                App.LogDiag("[App] DshWebUiWindow created");
            }
            desktop.Exit += (_, _) => {
                s_desktop = null;
                _tray?.Dispose();
                _tray = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
        App.LogDiag("[App] OnFrameworkInitializationCompleted end");
    }

    /// <summary>
    /// WebView2 用户数据目录：默认 <c>~/.jcc/webview2</c>；
    /// 环境变量 <c>JCC_WEBVIEW_DATA_DIR</c> 可覆盖（E2E 用干净配置目录，避免上次运行的 localStorage/IndexedDB 状态干扰断言）。
    /// </summary>
    private static string ResolveWebViewProfile() =>
        Environment.GetEnvironmentVariable("JCC_WEBVIEW_DATA_DIR") is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(AppDataConstants.Paths.JccDirectory, "webview2");

    /// <summary>临时诊断日志：委托 Core 的 <see cref="GuiDiag"/>（ADR 0145 拆分后实现单点在 Core），用于定位启动耗时</summary>
    internal static void LogDiag(string message) => GuiDiag.Log(message);

    /// <summary>将未处理异常写入日志（GUI 进程无控制台，崩溃时便于诊断）</summary>
    private static void WriteCrashLog(Exception ex) => _ = WriteCrashLogAsync(ex);

    private static async Task WriteCrashLogAsync(Exception ex) {
        try {
            var dir = AppDataConstants.Paths.DumpsDirectory;
            Directory.CreateDirectory(dir);
            await SafeFileIO.WriteAllText(
                Path.Combine(dir, $"crash_{DateTime.Now:yyyyMMdd_HHmmss}.log"),
                $"{DateTime.Now:O}\n{ex}");
        } catch (Exception logEx) {
            // 崩溃日志文件写入失败时，退回标准错误流，保证崩溃原因不被完全吞掉
            Console.Error.WriteLine($"[crash] {ex} | [log-fail] {logEx}");
        }
    }
}
