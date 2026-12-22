namespace JoinCode.Hands.Desktop;

/// <summary>
/// 桌面输入模拟服务 — Win32 SendInput/SetCursorPos 封装
/// </summary>
public sealed partial class Win32DesktopInputService : ServiceEntity, IDesktopInputService {
    private readonly IDesktopSafetyChecker _safetyChecker;
    private readonly ILogger<Win32DesktopInputService>? _logger;

    /// <summary>构造桌面输入模拟服务实例。</summary>
    /// <param name="safetyChecker">桌面安全检查器，用于拦截危险坐标的点击操作。</param>
    /// <param name="logger">可选的日志记录器，传入 null 时静默运行。</param>
    public Win32DesktopInputService(
        IDesktopSafetyChecker safetyChecker,
        ILogger<Win32DesktopInputService>? logger = null) {
        _safetyChecker = safetyChecker;
        _logger = logger;
    }

    /// <summary>移动光标到绝对像素坐标</summary>
    public Task<DesktopOperation> MoveToAsync(int x, int y, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return Task.FromResult(BuildOperation(DesktopOperationKind.Move, x, y, succeeded: false, error: env.Diagnostic));
        }

        if (!MoveCursorVerified(x, y, out var moveError))
            return Task.FromResult(BuildOperation(DesktopOperationKind.Move, x, y, succeeded: false, error: moveError));
        return Task.FromResult(BuildOperation(DesktopOperationKind.Move, x, y, succeeded: true));
    }

    /// <summary>移动光标并回读确认落点（DPI 虚拟化/ClipCursor/越界会导致落点不符；TASK343）。</summary>
    private bool MoveCursorVerified(int x, int y, out string? error) {
        if (!User32NativeMethods.SetCursorPos(x, y)) {
            error = "SetCursorPosFailed";
            _logger?.LogWarning("SetCursorPos 失败: ({X},{Y})", x, y);
            return false;
        }
        if (FeatureFlagCatalog.GetBool(JccFeatureFlag.CoordinateVerify)
            && User32NativeMethods.GetCursorPos(out var actual)
            && !IsCoordinateMatch(x, y, actual.X, actual.Y)) {
            error = FormatCoordinateMismatch(x, y, actual.X, actual.Y);
            _logger?.LogWarning("光标落点不符: {Error}", error);
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>执行鼠标动作（modifiers 为动作期间按住的修饰键，TASK345）</summary>
    public async Task<DesktopOperation> ClickAsync(int x, int y, MouseAction action, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return BuildOperation(DesktopOperationKind.Click, x, y, mouseAction: action, modifiers: modifiers, succeeded: false, error: env.Diagnostic);
        }

        var risk = await _safetyChecker.CheckClickAsync(x, y, cancellationToken).ConfigureAwait(false);
        if (risk == UnsafeOperationKind.DangerousCoordinate) {
            _logger?.LogWarning("点击坐标 ({X},{Y}) 命中危险区域，已拦截", x, y);
            return BuildOperation(DesktopOperationKind.Click, x, y, mouseAction: action, modifiers: modifiers, succeeded: false, error: "DangerousCoordinate");
        }

        if (!MoveCursorVerified(x, y, out var moveError))
            return BuildOperation(DesktopOperationKind.Click, x, y, mouseAction: action, modifiers: modifiers, succeeded: false, error: moveError);
        var modKeys = KeyModifierToVirtualKeys(modifiers);
        foreach (var vk in modKeys) SendKeyEvent(vk, down: true);
        try {
            var (downFlag, upFlag) = MouseActionToFlags(action);

            if (downFlag != 0) SendMouseEvent(downFlag);
            if (upFlag != 0) {
                await Task.Delay(ClickIntervalMs, cancellationToken).ConfigureAwait(false);
                SendMouseEvent(upFlag);
            }

            // 双击/三击：首次 down/up 已发出，其余次数在此补发（对齐 Claude double_click/triple_click 独立动作）。
            var extraClicks = ExtraClickCount(action);
            for (var i = 0; i < extraClicks; i++) {
                await Task.Delay(ClickIntervalMs, cancellationToken).ConfigureAwait(false);
                SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTDOWN);
                await Task.Delay(ClickIntervalMs, cancellationToken).ConfigureAwait(false);
                SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTUP);
            }
        } finally {
            for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);
        }

        return BuildOperation(DesktopOperationKind.Click, x, y, mouseAction: action, modifiers: modifiers, succeeded: true);
    }

    /// <summary>拖拽：按下→移动→松开（modifiers 拖拽期间按住，TASK345）</summary>
    public async Task<DesktopOperation> DragAsync(int fromX, int fromY, int toX, int toY, int? hoverMsAtTarget = null, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return BuildOperation(DesktopOperationKind.Drag, toX, toY, modifiers: modifiers, succeeded: false, error: env.Diagnostic);
        }

        if (!MoveCursorVerified(fromX, fromY, out var moveError))
            return BuildOperation(DesktopOperationKind.Drag, toX, toY, modifiers: modifiers, succeeded: false, error: moveError);
        var modKeys = KeyModifierToVirtualKeys(modifiers);
        foreach (var vk in modKeys) SendKeyEvent(vk, down: true);
        try {
            SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTDOWN);

            var steps = DragStepCount;
            for (var i = 1; i <= steps; i++) {
                var x = fromX + (toX - fromX) * i / steps;
                var y = fromY + (toY - fromY) * i / steps;
                User32NativeMethods.SetCursorPos(x, y);
                await Task.Delay(DragStepDelayMs, cancellationToken).ConfigureAwait(false);
            }

            if (hoverMsAtTarget is { } hover)
                await Task.Delay(hover, cancellationToken).ConfigureAwait(false);

            SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTUP);
        } finally {
            for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);
        }
        return BuildOperation(DesktopOperationKind.Drag, toX, toY, modifiers: modifiers, succeeded: true);
    }

    /// <summary>按键（单键或组合键，支持重复次数）</summary>
    public Task<DesktopOperation> KeyPressAsync(int virtualKey, KeyModifier modifiers = KeyModifier.None, int repeat = 1, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return Task.FromResult(BuildOperation(DesktopOperationKind.KeyPress, x: 0, y: 0, text: $"VK_{virtualKey:X2}x{repeat}", modifiers: modifiers, succeeded: false, error: env.Diagnostic));
        }
        if (repeat < 1) {
            return Task.FromResult(BuildOperation(DesktopOperationKind.KeyPress, x: 0, y: 0, text: $"VK_{virtualKey:X2}x{repeat}", modifiers: modifiers, succeeded: false, error: "InvalidRepeat"));
        }

        var modKeys = KeyModifierToVirtualKeys(modifiers);
        foreach (var vk in modKeys) SendKeyEvent(vk, down: true);

        for (var r = 0; r < repeat; r++) {
            SendKeyEvent((ushort)virtualKey, down: true);
            SendKeyEvent((ushort)virtualKey, down: false);
        }

        for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);

        return Task.FromResult(BuildOperation(DesktopOperationKind.KeyPress, x: 0, y: 0, text: $"VK_{virtualKey:X2}x{repeat}", modifiers: modifiers, succeeded: true));
    }

    /// <summary>长按（按住持续时长后松开，对齐 Claude hold_key）</summary>
    public async Task<DesktopOperation> KeyHoldAsync(int virtualKey, int durationMs, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return BuildOperation(DesktopOperationKind.KeyHold, x: 0, y: 0, text: $"VK_{virtualKey:X2}/{durationMs}ms", modifiers: modifiers, succeeded: false, error: env.Diagnostic);
        }
        if (durationMs < 1) {
            return BuildOperation(DesktopOperationKind.KeyHold, x: 0, y: 0, text: $"VK_{virtualKey:X2}/{durationMs}ms", modifiers: modifiers, succeeded: false, error: "InvalidDuration");
        }

        var modKeys = KeyModifierToVirtualKeys(modifiers);
        foreach (var vk in modKeys) SendKeyEvent(vk, down: true);
        SendKeyEvent((ushort)virtualKey, down: true);
        await Task.Delay(durationMs, cancellationToken).ConfigureAwait(false);
        SendKeyEvent((ushort)virtualKey, down: false);
        for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);

        return BuildOperation(DesktopOperationKind.KeyHold, x: 0, y: 0, text: $"VK_{virtualKey:X2}/{durationMs}ms", modifiers: modifiers, succeeded: true);
    }

    /// <summary>输入文本（Unicode 逐字符注入）</summary>
    public Task<DesktopOperation> TypeTextAsync(string text, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return Task.FromResult(BuildOperation(DesktopOperationKind.TypeText, x: 0, y: 0, text: text, succeeded: false, error: env.Diagnostic));
        }

        foreach (var ch in text) {
            SendUnicodeChar(ch, down: true);
            SendUnicodeChar(ch, down: false);
        }

        return Task.FromResult(BuildOperation(DesktopOperationKind.TypeText, x: 0, y: 0, text: text, succeeded: true));
    }

    /// <summary>滚轮滚动（方向+格数转 WHEEL_DELTA 增量，支持修饰键）</summary>
    public Task<DesktopOperation> ScrollAsync(int x, int y, ScrollDirection direction, int amount, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default) {
        var env = DesktopEnvironmentGuard.CheckInteractiveDesktop();
        if (!env.IsInteractive) {
            _logger?.LogWarning("桌面操作被环境守卫拦截: {Diagnostic}", env.Diagnostic);
            return Task.FromResult(BuildOperation(DesktopOperationKind.Scroll, x, y, text: $"{direction}x{amount}", modifiers: modifiers, succeeded: false, error: env.Diagnostic));
        }
        if (amount <= 0) {
            return Task.FromResult(BuildOperation(DesktopOperationKind.Scroll, x, y, text: $"{direction}x{amount}", modifiers: modifiers, succeeded: false, error: "InvalidAmount"));
        }

        var (flags, mouseData) = ScrollToWheelInput(direction, amount);
        var modKeys = KeyModifierToVirtualKeys(modifiers);
        foreach (var vk in modKeys) SendKeyEvent(vk, down: true);

        if (!MoveCursorVerified(x, y, out var moveError)) {
            for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);
            return Task.FromResult(BuildOperation(DesktopOperationKind.Scroll, x, y, text: $"{direction}x{amount}", modifiers: modifiers, succeeded: false, error: moveError));
        }
        var input = BuildWheelInput(flags, mouseData);
        User32NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());

        for (var i = modKeys.Count - 1; i >= 0; i--) SendKeyEvent(modKeys[i], down: false);

        return Task.FromResult(BuildOperation(DesktopOperationKind.Scroll, x, y, text: $"{direction}x{amount}", modifiers: modifiers, succeeded: true));
    }

    /// <summary>释放桌面输入服务资源 — 无外部资源需释放。</summary>
    public override void Dispose() => base.Dispose();

    // ---------- 可测试的 internal static 纯方法 ----------

    /// <summary>鼠标动作转 SendInput 标志（downFlag, upFlag）</summary>
    internal static (uint downFlag, uint upFlag) MouseActionToFlags(MouseAction action) => action switch {
        MouseAction.Click => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP),
        MouseAction.RightClick => (NativeConstants.MOUSEEVENTF_RIGHTDOWN, NativeConstants.MOUSEEVENTF_RIGHTUP),
        MouseAction.DoubleClick => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP),
        MouseAction.TripleClick => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP),
        MouseAction.MiddleClick => (NativeConstants.MOUSEEVENTF_MIDDLEDOWN, NativeConstants.MOUSEEVENTF_MIDDLEUP),
        MouseAction.LeftDown => (NativeConstants.MOUSEEVENTF_LEFTDOWN, 0u),
        MouseAction.LeftUp => (0u, NativeConstants.MOUSEEVENTF_LEFTUP),
        MouseAction.RightDown => (NativeConstants.MOUSEEVENTF_RIGHTDOWN, 0u),
        MouseAction.RightUp => (0u, NativeConstants.MOUSEEVENTF_RIGHTUP),
        MouseAction.Move => (0u, 0u),
        _ => (0u, 0u),
    };

    /// <summary>连击需补发的次数（首次 down/up 已在主流程发出）：双击补 1、三击补 2。</summary>
    internal static int ExtraClickCount(MouseAction action) => action switch {
        MouseAction.DoubleClick => 1,
        MouseAction.TripleClick => 2,
        _ => 0,
    };

    /// <summary>回读坐标是否与目标一致（落点校验，TASK343）。</summary>
    internal static bool IsCoordinateMatch(int targetX, int targetY, int actualX, int actualY)
        => targetX == actualX && targetY == actualY;

    /// <summary>落点不符时的统一错误文本（含目标与实际坐标，供诊断 DPI 虚拟化/ClipCursor）。</summary>
    internal static string FormatCoordinateMismatch(int targetX, int targetY, int actualX, int actualY)
        => $"CoordinateMismatch(target=({targetX},{targetY}),actual=({actualX},{actualY}))";

    /// <summary>修饰键转虚拟键码序列（按下顺序：Shift→Ctrl→Alt→Win）</summary>
    internal static List<ushort> KeyModifierToVirtualKeys(KeyModifier modifiers) {
        var keys = new List<ushort>(4);
        if ((modifiers & KeyModifier.Shift) != 0) keys.Add(VkShift);
        if ((modifiers & KeyModifier.Control) != 0) keys.Add(VkControl);
        if ((modifiers & KeyModifier.Alt) != 0) keys.Add(VkMenu);
        if ((modifiers & KeyModifier.Win) != 0) keys.Add(VkLWin);
        return keys;
    }

    /// <summary>
    /// 滚动方向+格数转 SendInput 标志与 mouseData 增量（可测试的纯方法）。
    /// 纵向用 MOUSEEVENTF_WHEEL（向上为正），横向用 MOUSEEVENTF_HWHEEL（向右为正）。
    /// </summary>
    internal static (uint flags, int mouseData) ScrollToWheelInput(ScrollDirection direction, int amount) {
        var notches = checked(amount * NativeConstants.WHEEL_DELTA);
        return direction switch {
            ScrollDirection.Up => (NativeConstants.MOUSEEVENTF_WHEEL, notches),
            ScrollDirection.Down => (NativeConstants.MOUSEEVENTF_WHEEL, -notches),
            ScrollDirection.Right => (NativeConstants.MOUSEEVENTF_HWHEEL, notches),
            ScrollDirection.Left => (NativeConstants.MOUSEEVENTF_HWHEEL, -notches),
            _ => (NativeConstants.MOUSEEVENTF_WHEEL, notches),
        };
    }

    /// <summary>构造鼠标 INPUT 结构</summary>
    internal static INPUT BuildMouseInput(uint flags) => new() {
        type = NativeConstants.INPUT_MOUSE,
        u = new InputUnion {
            mi = new MOUSEINPUT { dx = 0, dy = 0, mouseData = 0, dwFlags = flags, time = 0, dwExtraInfo = IntPtr.Zero }
        }
    };

    /// <summary>构造滚轮 INPUT 结构 — 增量放在 mouseData（有符号，按 uint 位模式传递）</summary>
    internal static INPUT BuildWheelInput(uint flags, int mouseData) => new() {
        type = NativeConstants.INPUT_MOUSE,
        u = new InputUnion {
            mi = new MOUSEINPUT { dx = 0, dy = 0, mouseData = unchecked((uint)mouseData), dwFlags = flags, time = 0, dwExtraInfo = IntPtr.Zero }
        }
    };

    /// <summary>构造键盘 INPUT 结构（导航/编辑类扩展键带 KEYEVENTF_EXTENDEDKEY，缺失会导致 Shift+方向键等组合不选区，TASK344）</summary>
    internal static INPUT BuildKeyInput(ushort vk, bool down) {
        var flags = down ? 0u : NativeConstants.KEYEVENTF_KEYUP;
        if (IsExtendedVirtualKey(vk)) flags |= NativeConstants.KEYEVENTF_EXTENDEDKEY;
        return new() {
            type = NativeConstants.INPUT_KEYBOARD,
            u = new InputUnion {
                ki = new KEYBDINPUT {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }

    /// <summary>是否扩展虚拟键（方向/Home/End/Insert/Delete/PgUp/PgDn/PrintScreen/Win/Apps/小键盘除号/NumLock/右 Alt/右 Ctrl；TASK344）</summary>
    internal static bool IsExtendedVirtualKey(ushort vk) => vk switch {
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28
            or 0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D
            or 0x6F or 0x90 or 0xA3 or 0xA5 => true,
        _ => false,
    };

    /// <summary>构造 Unicode 字符 INPUT 结构</summary>
    internal static INPUT BuildUnicodeInput(ushort scan, bool down) => new() {
        type = NativeConstants.INPUT_KEYBOARD,
        u = new InputUnion {
            ki = new KEYBDINPUT {
                wVk = 0,
                wScan = scan,
                dwFlags = NativeConstants.KEYEVENTF_UNICODE | (down ? 0u : NativeConstants.KEYEVENTF_KEYUP),
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        }
    };

    // ---------- 私有发送封装 ----------

    private static void SendMouseEvent(uint flags) {
        var input = BuildMouseInput(flags);
        User32NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    private static void SendKeyEvent(ushort vk, bool down) {
        var input = BuildKeyInput(vk, down);
        User32NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    private static void SendUnicodeChar(char ch, bool down) {
        var input = BuildUnicodeInput((ushort)ch, down);
        User32NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    private static DesktopOperation BuildOperation(
        DesktopOperationKind kind, int x, int y,
        string? text = null, MouseAction? mouseAction = null, KeyModifier? modifiers = null,
        bool succeeded = true, string? error = null) =>
        new(kind, x, y, text, mouseAction, modifiers, DateTimeOffset.UtcNow, succeeded, error);

    // ---------- 常量 ----------

    private static readonly int ClickIntervalMs = FeatureFlagCatalog.GetInt("Win32DesktopInputService.ClickIntervalMs"); // yaml默认 50
    private static readonly int DragStepCount = FeatureFlagCatalog.GetInt("Win32DesktopInputService.DragStepCount"); // yaml默认 20
    private static readonly int DragStepDelayMs = FeatureFlagCatalog.GetInt("Win32DesktopInputService.DragStepDelayMs"); // yaml默认 10
    private const ushort VkShift = 0x10;
    private const ushort VkControl = 0x11;
    private const ushort VkMenu = 0x12;
    private const ushort VkLWin = 0x5B;
}