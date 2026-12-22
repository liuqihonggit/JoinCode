namespace JoinCode.Hands.Desktop.Native;

/// <summary>
/// 进程 DPI 感知引导与查询 — 让 GetSystemMetrics / SetCursorPos / GetCursorPos / BitBlt
/// 统一使用物理像素，避免 DPI 虚拟化导致的截图与坐标错位（TASK343）。
/// </summary>
public static class DpiAwareness {
    /// <summary>PerMonitorV2 感知（Win10 1703+，跨屏缩放下坐标均为物理像素）</summary>
    public const string PerMonitorV2 = "PerMonitorV2";
    /// <summary>PerMonitor 感知（Win8.1+）</summary>
    public const string PerMonitor = "PerMonitor";
    /// <summary>System 级感知</summary>
    public const string SystemAware = "SystemAware";
    /// <summary>非感知（被系统 DPI 虚拟化）</summary>
    public const string Unaware = "Unaware";
    /// <summary>查询失败</summary>
    public const string Unknown = "Unknown";

    /// <summary>
    /// 声明当前进程为 PerMonitorV2 DPI 感知；不可用时逐级降级。
    /// 必须在创建任何窗口 / 读取屏幕指标之前调用（重复调用安全）。
    /// </summary>
    public static string Enable() {
        try {
            if (User32NativeMethods.SetProcessDpiAwarenessContext(NativeConstants.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                return PerMonitorV2;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DpiAwareness] SetProcessDpiAwarenessContext 不可用，降级: {ex.Message}");
        }
        try {
            if (User32NativeMethods.SetProcessDpiAwareness(NativeConstants.PROCESS_PER_MONITOR_DPI_AWARE) == 0)
                return PerMonitor;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DpiAwareness] SetProcessDpiAwareness 不可用，降级: {ex.Message}");
        }
        try {
            if (User32NativeMethods.SetProcessDPIAware())
                return SystemAware;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DpiAwareness] SetProcessDPIAware 不可用: {ex.Message}");
        }
        return Unknown;
    }

    /// <summary>读取当前进程的 DPI 感知级别（Unaware / SystemAware / PerMonitor / Unknown）。</summary>
    public static string Describe() {
        try {
            if (User32NativeMethods.GetProcessDpiAwareness(IntPtr.Zero, out var level) == 0)
                return level switch {
                    0 => Unaware,
                    1 => SystemAware,
                    2 => PerMonitor,
                    _ => Unknown,
                };
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DpiAwareness] GetProcessDpiAwareness 失败: {ex.Message}");
        }
        return Unknown;
    }

    /// <summary>读取系统 DPI（主屏缩放后的 DPI；失败时回退 96）。</summary>
    public static uint GetSystemDpi() {
        try {
            var dpi = User32NativeMethods.GetDpiForSystem();
            return dpi == 0 ? 96u : dpi;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DpiAwareness] GetDpiForSystem 失败，回退 96: {ex.Message}");
            return 96;
        }
    }
}
