namespace JoinCode.Gui;

/// <summary>
/// GUI 单实例门：桌面主程序只允许一个实例。重复启动时向已运行实例发出唤起信号后立即退出，
/// 由已运行实例把窗口从托盘/后台拉回前台。
/// 实例占用 = 命名事件对象的首个创建权（<c>createdNew</c>）：句柄随进程退出/崩溃由内核自动释放，无残留锁文件。
/// </summary>
internal sealed class GuiSingleInstance : IDisposable {
    private readonly EventWaitHandle _instanceToken;
    private readonly EventWaitHandle _activateSignal;
    private RegisteredWaitHandle? _activationWait;
    private int _disposed;

    private GuiSingleInstance(EventWaitHandle instanceToken, EventWaitHandle activateSignal) {
        _instanceToken = instanceToken;
        _activateSignal = activateSignal;
    }

    /// <summary>尝试成为唯一实例；已有实例在运行时发唤起信号并返回 null（调用方直接退出 0）。</summary>
    /// <param name="scope">内核对象命名作用域（测试注入唯一名，避免与真实实例相撞）</param>
    internal static GuiSingleInstance? TryAcquire(string scope = "JoinCode.Gui") {
        EventWaitHandle? token = null;
        EventWaitHandle? signal = null;
        try {
            token = new EventWaitHandle(false, EventResetMode.ManualReset, $"{scope}.Instance", out var createdNew);
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, $"{scope}.Activate");
            if (createdNew) return new GuiSingleInstance(token, signal);
            // 已有实例在运行（它持有 .Instance 句柄）→ 唤起其窗口，本实例退出。
            signal.Set();
            signal.Dispose();
            token.Dispose();
            return null;
        } catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException) {
            // 命名内核对象不可用（受限会话/平台）时退化为单进程模式，不阻断 GUI 启动。
            App.LogDiag($"[single-instance] degraded: {ex.Message}");
            token?.Dispose();
            signal?.Dispose();
            return new GuiSingleInstance(new EventWaitHandle(false, EventResetMode.ManualReset), new EventWaitHandle(false, EventResetMode.AutoReset));
        }
    }

    /// <summary>监听唤起信号（线程池等待，回调在后台线程 —— 调用方自行切回 UI 线程）。</summary>
    internal void Listen(Action onActivate) {
        _activationWait = ThreadPool.RegisterWaitForSingleObject(
            _activateSignal, (_, _) => onActivate(), state: null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>释放实例占用与唤起监听（幂等）。</summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _activationWait?.Unregister(null);
        _activateSignal.Dispose();
        _instanceToken.Dispose();
    }
}
