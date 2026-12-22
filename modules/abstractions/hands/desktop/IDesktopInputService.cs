namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 桌面输入模拟服务 — 鼠标键盘事件注入（Win32 SendInput 封装）
/// </summary>
public interface IDesktopInputService {
    /// <summary>移动光标到绝对坐标</summary>
    Task<DesktopOperation> MoveToAsync(int x, int y, CancellationToken cancellationToken = default);

    /// <summary>执行鼠标动作（单击/双击/右键/中键/按下/松开），modifiers 为动作期间按住的修饰键（TASK345）</summary>
    Task<DesktopOperation> ClickAsync(int x, int y, MouseAction action, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default);

    /// <summary>拖拽：按下→移动到目标→松开，支持中途悬停等待弹出与修饰键（TASK345）</summary>
    Task<DesktopOperation> DragAsync(int fromX, int fromY, int toX, int toY, int? hoverMsAtTarget = null, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default);

    /// <summary>按键（单键或组合键），virtualKey 为 Win32 虚拟键码，repeat 为重复次数（≥1，对齐 Claude key.repeat）</summary>
    Task<DesktopOperation> KeyPressAsync(int virtualKey, KeyModifier modifiers = KeyModifier.None, int repeat = 1, CancellationToken cancellationToken = default);

    /// <summary>长按（按住 virtualKey 持续 durationMs 毫秒后松开，对齐 Claude hold_key）</summary>
    Task<DesktopOperation> KeyHoldAsync(int virtualKey, int durationMs, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default);

    /// <summary>输入文本（Unicode，逐字符 SendInput 注入，支持中文）</summary>
    Task<DesktopOperation> TypeTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// 滚轮滚动（对齐 Claude scroll / OpenAI scroll / 微软 wheel_mouse_input）。
    /// <paramref name="direction"/> 决定轴与符号，<paramref name="amount"/> 为滚轮格数（正数，每格 WHEEL_DELTA=120）。
    /// </summary>
    Task<DesktopOperation> ScrollAsync(int x, int y, ScrollDirection direction, int amount, KeyModifier modifiers = KeyModifier.None, CancellationToken cancellationToken = default);
}