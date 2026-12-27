namespace JoinCode.Gui;

/// <summary>
/// Programm entry — Avalonia desktop host.
/// </summary>
internal static class Program {
    /// <summary>程序主入口 — 启动 Avalonia 桌面生命周期；--dsh-smoke 无窗口验证 DSH 宿主，--version 打印版本。</summary>
    [STAThread]
    public static int Main(string[] args) {
        if (args.Contains("--version")) return ShowVersion();
        if (args.Contains("--dsh-smoke"))
            return WebHost.DshSmokeRunner.RunAsync().GetAwaiter().GetResult();  // style-allow: sync-block — GUI 宿主进程入口: Main 同步等待 WebHost 生命周期

        // 正常桌面启动走单实例：重复启动只唤起已运行窗口后退出 0；冒烟/探针入口各跑各的，不占实例。
        var isProbe = args.Contains("--webui-smoke");
        using var singleInstance = isProbe ? null : GuiSingleInstance.TryAcquire();
        if (!isProbe && singleInstance is null) {
            App.LogDiag("[Main] duplicate instance → activate existing window");
            return 0;
        }
        App.SingleInstance = singleInstance;

        // ADR 0254：上次自动更新已下载整包 → 在显示窗口前拉起更新器并退出，由更新器替换并重启新版本
        if (!isProbe && IO.Services.Update.PendingUpdateBootstrap.TryApplyAsync(IO.FileSystem.FileSystemFactory.Create()).GetAwaiter().GetResult()) {  // style-allow: sync-block — GUI 宿主进程入口: Main 同步等待
            App.LogDiag("[Main] pending update → updater launched, exit for replace");
            return 0;
        }

        App.LogDiag("[Main] entry");
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        App.LogDiag("[Main] exit");
        return exitCode;
    }

    /// <summary>命令行版本查询（发布校验用）：输出与 jcc --version 同口径。</summary>
    private static int ShowVersion() {
        var version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        Console.WriteLine($"JoinCode v{version}");
        Console.WriteLine($"运行时: .NET {Environment.Version}");
        return 0;
    }

    /// <summary>
    /// Avalonia app builder — keep single instance for testing reuse.
    /// </summary>
    private static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
