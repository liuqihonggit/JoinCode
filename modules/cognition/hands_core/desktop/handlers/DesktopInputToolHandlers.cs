namespace Tools.Handlers;

/// <summary>
/// 桌面输入工具处理器 — 鼠标键盘操作暴露为 MCP 工具
/// </summary>
[McpToolDispatch(ToolCategory.DesktopControl)]
public class DesktopInputToolHandlers {
    /// <summary>长按最大时长（毫秒，防误传秒数，ADR 0216）</summary>
    private static readonly int MaxHoldMs = FeatureFlagCatalog.GetInt("DesktopInputToolHandlers.MaxHoldMs"); // yaml默认 60000
    private const int VkHome = 0x24;
    private const int VkRight = 0x27;
    private readonly IDesktopInputService _input;
    private readonly ILogger<DesktopInputToolHandlers>? _logger;
    private readonly IScreenCaptureService? _capture;

    /// <summary>构造桌面输入工具处理器实例。</summary>
    /// <param name="input">桌面输入服务，用于执行鼠标点击、移动、拖拽、按键与文本输入。</param>
    /// <param name="logger">可选的日志记录器，传入 null 时静默运行。</param>
    /// <param name="capture">可选的屏幕截图服务，用于 cursor_probe 返回带标记的截图。</param>
    public DesktopInputToolHandlers(IDesktopInputService input, ILogger<DesktopInputToolHandlers>? logger = null, IScreenCaptureService? capture = null) {
        _input = input;
        _logger = logger;
        _capture = capture;
    }

    /// <summary>鼠标点击（TASK345：x/y 可省略=当前光标、modifiers 修饰键）</summary>
    [McpTool("mouse_click", "在屏幕坐标执行鼠标点击（x/y 可省略=当前光标，modifiers 带修饰键；需 MouseInputExtended 开关）", "desktop")]
    public async Task<ToolResult> MouseClickAsync(
        [McpToolParameter("X 坐标（像素；省略=当前光标，需 JCC_MOUSE_INPUT_EXTENDED）", Required = false)] int? x = null,
        [McpToolParameter("Y 坐标（像素；省略=当前光标，需 JCC_MOUSE_INPUT_EXTENDED）", Required = false)] int? y = null,
        [McpToolParameter("动作: click/right_click/double_click/triple_click/middle/left_down/left_up（triple_click 受 ComputerUseExtended 开关控制）", Required = false)] string action = "click",
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        CancellationToken ct = default) {
        var mouseAction = ParseMouseAction(action);
        var mod = ParseKeyModifier(modifiers);
        if (CheckMouseModifiers(mod) is { } modError)
            return ToolResultBuilder.Error().WithText(modError).Build();
        if (!TryResolveClickPoint("mouse_click", x, y, out var rx, out var ry, out var coordError))
            return ToolResultBuilder.Error().WithText(coordError ?? "坐标解析失败").Build();
        // 开关关闭时三击回退为单击（安全回退，与 repeat OFF→x1 一致）。
        var fellBack = mouseAction == MouseAction.TripleClick && !FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended);
        if (fellBack) mouseAction = MouseAction.Click;
        var op = await _input.ClickAsync(rx, ry, mouseAction, mod, ct).ConfigureAwait(false);
        var actionLabel = fellBack ? $"{action}→click（已回退）" : action;
        return ToolResultBuilder.Success().WithText($"鼠标{actionLabel} ({rx},{ry}){FormatModifierSuffix(mod, modifiers)}: {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>三击（Claude computer_toolset 独立成员 triple_click，TASK343；TASK345 补修饰键与可选坐标）</summary>
    [McpTool("triple_click", "在指定坐标执行左键三击（x/y 可省略=当前光标，modifiers 带修饰键；对齐 Claude triple_click 独立成员）", "desktop")]
    public async Task<ToolResult> TripleClickAsync(
        [McpToolParameter("X 坐标（像素；省略=当前光标，需 JCC_MOUSE_INPUT_EXTENDED）", Required = false)] int? x = null,
        [McpToolParameter("Y 坐标（像素；省略=当前光标，需 JCC_MOUSE_INPUT_EXTENDED）", Required = false)] int? y = null,
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("triple_click 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        var mod = ParseKeyModifier(modifiers);
        if (CheckMouseModifiers(mod) is { } modError)
            return ToolResultBuilder.Error().WithText(modError).Build();
        if (!TryResolveClickPoint("triple_click", x, y, out var rx, out var ry, out var coordError))
            return ToolResultBuilder.Error().WithText(coordError ?? "坐标解析失败").Build();
        var op = await _input.ClickAsync(rx, ry, MouseAction.TripleClick, mod, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"鼠标三击 ({rx},{ry}){FormatModifierSuffix(mod, modifiers)}: {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>鼠标移动</summary>
    [McpTool("mouse_move", "移动光标到指定坐标", "desktop")]
    public async Task<ToolResult> MouseMoveAsync(
        [McpToolParameter("X 坐标", Required = true)] int x,
        [McpToolParameter("Y 坐标", Required = true)] int y,
        CancellationToken ct = default) {
        var op = await _input.MoveToAsync(x, y, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"移动到 ({x},{y}): {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>鼠标拖拽（TASK345：modifiers 拖拽期间按住修饰键）</summary>
    [McpTool("mouse_drag", "从起点拖拽到终点（modifiers 拖拽期间按住修饰键；需 MouseInputExtended 开关）", "desktop")]
    public async Task<ToolResult> MouseDragAsync(
        [McpToolParameter("起点 X", Required = true)] int fromX,
        [McpToolParameter("起点 Y", Required = true)] int fromY,
        [McpToolParameter("终点 X", Required = true)] int toX,
        [McpToolParameter("终点 Y", Required = true)] int toY,
        [McpToolParameter("终点悬停毫秒（等待弹出）", Required = false)] int? hoverMs = null,
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        CancellationToken ct = default) {
        var mod = ParseKeyModifier(modifiers);
        if (CheckMouseModifiers(mod) is { } modError)
            return ToolResultBuilder.Error().WithText(modError).Build();
        var op = await _input.DragAsync(fromX, fromY, toX, toY, hoverMs, mod, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"拖拽 ({fromX},{fromY})→({toX},{toY}){FormatModifierSuffix(mod, modifiers)}: {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>按键</summary>
    [McpTool("key_press", "按下按键（虚拟键码）", "desktop")]
    public async Task<ToolResult> KeyPressAsync(
        [McpToolParameter("Win32 虚拟键码（如 0x0D=回车）", Required = true)] int virtualKey,
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        [McpToolParameter("重复次数（≥1，对齐 Claude key.repeat；开关关闭时忽略并视为 1）", Required = false)] int repeat = 1,
        CancellationToken ct = default) {
        var mod = ParseKeyModifier(modifiers);
        var effectiveRepeat = FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended) ? Math.Max(1, repeat) : 1;
        var op = await _input.KeyPressAsync(virtualKey, mod, effectiveRepeat, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"按键 VK_{virtualKey:X2}+{modifiers}x{effectiveRepeat}: {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>长按（对齐 Claude hold_key，TASK343）</summary>
    [McpTool("hold_key", "长按按键指定时长后松开（对齐 Claude hold_key）", "desktop")]
    public async Task<ToolResult> HoldKeyAsync(
        [McpToolParameter("Win32 虚拟键码（如 0x0D=回车）", Required = true)] int virtualKey,
        [McpToolParameter("按住时长（毫秒，1-60000）", Required = true)] int durationMs,
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("hold_key 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        var clamped = Math.Clamp(durationMs, 1, MaxHoldMs);
        var mod = ParseKeyModifier(modifiers);
        var op = await _input.KeyHoldAsync(virtualKey, clamped, mod, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"长按 VK_{virtualKey:X2} {clamped}ms: {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>输入文本</summary>
    [McpTool("type_text", "输入文本（支持 Unicode 中文）", "desktop")]
    public async Task<ToolResult> TypeTextAsync(
        [McpToolParameter("要输入的文本", Required = true)] string text,
        CancellationToken ct = default) {
        var op = await _input.TypeTextAsync(text, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"输入文本「{text}」: {(op.Succeeded ? "成功" : "失败")}").Build();
    }

    /// <summary>键盘精确选区（TASK344）：按字符区间选中焦点文本框内的子串，不依赖字体/字符像素宽度</summary>
    [McpTool("select_text", "在当前聚焦的文本框内按字符区间选中文本（start 从文本开头 0 起，length 为字符数）；键盘导航，中英文/数字宽度不同也不受影响", "desktop")]
    public async Task<ToolResult> SelectTextAsync(
        [McpToolParameter("起始字符偏移（0 起，从文本开头计；默认 0）", Required = false)] int start,
        [McpToolParameter("选中的字符数（≥1）", Required = true)] int length,
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("select_text 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        if (start < 0 || length < 1)
            return ToolResultBuilder.Error().WithText($"select_text 参数非法: start={start}, length={length}（要求 start≥0，length≥1）").Build();

        foreach (var (virtualKey, modifiers, repeat) in BuildSelectTextSteps(start, length)) {
            var op = await _input.KeyPressAsync(virtualKey, modifiers, repeat, ct).ConfigureAwait(false);
            if (!op.Succeeded)
                return ToolResultBuilder.Error().WithText($"select_text 按键失败 VK_{virtualKey:X2}×{repeat}: {op.Error}").Build();
        }
        return ToolResultBuilder.Success().WithText($"已选中字符区间 [{start},{start + length})（{length} 字符）").Build();
    }

    /// <summary>选区按键序列（纯逻辑）：Ctrl+Home 回文本头 → 右移 start → Shift+右移 length；TASK344</summary>
    internal static IReadOnlyList<(int VirtualKey, KeyModifier Modifiers, int Repeat)> BuildSelectTextSteps(int start, int length) {
        var steps = new List<(int, KeyModifier, int)>(3) { (VkHome, KeyModifier.Control, 1) };
        if (start > 0) steps.Add((VkRight, KeyModifier.None, start));
        steps.Add((VkRight, KeyModifier.Shift, length));
        return steps;
    }

    /// <summary>滚轮滚动（对齐 Claude scroll / OpenAI scroll / 微软 wheel_mouse_input，TASK343）</summary>
    [McpTool("scroll", "在指定坐标滚动滚轮（方向 up/down/left/right，格数 amount）", "desktop")]
    public async Task<ToolResult> ScrollAsync(
        [McpToolParameter("X 坐标（像素）", Required = true)] int x,
        [McpToolParameter("Y 坐标（像素）", Required = true)] int y,
        [McpToolParameter("方向: up/down/left/right", Required = true)] string direction,
        [McpToolParameter("滚动格数（正整数，每格 120 delta）", Required = false)] int amount = 1,
        [McpToolParameter("修饰键: none/shift/control/alt/win（可组合用 |）", Required = false)] string modifiers = "none",
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("scroll 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        var dir = ParseScrollDirection(direction);
        var mod = ParseKeyModifier(modifiers);
        var op = await _input.ScrollAsync(x, y, dir, amount, mod, ct).ConfigureAwait(false);
        return ToolResultBuilder.Success().WithText($"滚动 {direction}x{amount} ({x},{y}): {(op.Succeeded ? "成功" : op.Error)}").Build();
    }

    /// <summary>坐标系探针（TASK343）：屏幕指标 + DPI 感知 + 四角/中心移动回读校验</summary>
    [McpTool("cursor_probe", "坐标系探针：输出屏幕/DPI 感知，四角+中心移动回读验证坐标 1:1；withScreenshot=true 返回带十字标记的截图", "desktop")]
    public async Task<ToolResult> CursorProbeAsync(
        [McpToolParameter("是否返回带光标十字标记的截图", Required = false)] bool withScreenshot = false,
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("cursor_probe 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();

        var screenW = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
        var screenH = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN);
        var vx = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_XVIRTUALSCREEN);
        var vy = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_YVIRTUALSCREEN);
        var vw = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CXVIRTUALSCREEN);
        var vh = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CYVIRTUALSCREEN);
        User32NativeMethods.GetCursorPos(out var origin);

        var sb = new StringBuilder();
        sb.Append($"屏幕: {screenW}x{screenH}；虚拟屏: {vw}x{vh} @({vx},{vy})");
        sb.Append($"\nDPI 感知: {DpiAwareness.Describe()}；系统 DPI: {DpiAwareness.GetSystemDpi()}");

        var points = BuildProbePoints(screenW, screenH);
        var mismatches = new List<string>();
        foreach (var (px, py) in points) {
            var op = await _input.MoveToAsync(px, py, ct).ConfigureAwait(false);
            if (!op.Succeeded) mismatches.Add($"({px},{py})→{op.Error}");
        }
        sb.Append($"\n探针: {points.Count - mismatches.Count}/{points.Count} 一致");
        if (mismatches.Count > 0) sb.Append($"；偏差: {string.Join(" | ", mismatches)}");

        // 还原光标
        await _input.MoveToAsync(origin.X, origin.Y, ct).ConfigureAwait(false);
        User32NativeMethods.GetCursorPos(out var final);
        sb.Append($"\n还原光标: ({final.X},{final.Y})");

        var builder = ToolResultBuilder.Success().WithText(sb.ToString());
        if (withScreenshot && _capture is not null) {
            var shot = await _capture.CaptureFullScreenAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(shot))
                builder = builder.WithImage(MarkCursorOnPng(shot, final.X, final.Y), "image/png");
        }
        return builder.Build();
    }

    /// <summary>四角+中心探针点（纯逻辑；屏幕尺寸无效返回空）。TASK343</summary>
    internal static IReadOnlyList<(int X, int Y)> BuildProbePoints(int screenW, int screenH) {
        if (screenW <= 1 || screenH <= 1) return Array.Empty<(int, int)>();
        var right = screenW - 1;
        var bottom = screenH - 1;
        return [(0, 0), (right, 0), (0, bottom), (right, bottom), (screenW / 2, screenH / 2)];
    }

    /// <summary>在截图上画十字+圆环标记（验证光标实际落点；TASK343）</summary>
    internal static string MarkCursorOnPng(string base64Png, int x, int y) {
        using var bitmap = SKBitmap.Decode(Convert.FromBase64String(base64Png));
        if (bitmap is null) return base64Png;
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint {
            Color = SKColors.Red, StrokeWidth = 3, IsAntialias = true, Style = SKPaintStyle.Stroke
        };
        const int r = 14;
        canvas.DrawLine(x - r, y, x + r, y, paint);
        canvas.DrawLine(x, y - r, x, y + r, paint);
        canvas.DrawCircle(x, y, r + 4, paint);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    /// <summary>解析点击坐标：给出坐标优先，省略项取当前光标（TASK345）</summary>
    internal static (int X, int Y) ResolvePoint(int? x, int? y, int cursorX, int cursorY) => (x ?? cursorX, y ?? cursorY);

    /// <summary>校验鼠标修饰键开关：开关关闭且携带修饰键时返回错误文本（TASK345）</summary>
    internal static string? CheckMouseModifiers(KeyModifier modifiers) =>
        modifiers != KeyModifier.None && !FeatureFlagCatalog.GetBool(JccFeatureFlag.MouseInputExtended)
            ? "鼠标修饰键已关闭（JCC_MOUSE_INPUT_EXTENDED=false）"
            : null;

    /// <summary>鼠标操作输出的修饰键后缀（none 为空以保持旧输出不变；TASK345）</summary>
    internal static string FormatModifierSuffix(KeyModifier modifiers, string raw) =>
        modifiers == KeyModifier.None ? string.Empty : $"+{raw}";

    /// <summary>按开关与当前光标解析点击坐标：开关关闭时 x/y 必填（TASK345）</summary>
    private static bool TryResolveClickPoint(string tool, int? x, int? y, out int rx, out int ry, out string? error) {
        rx = 0;
        ry = 0;
        if (x is not null && y is not null) {
            rx = x.Value;
            ry = y.Value;
            error = null;
            return true;
        }
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.MouseInputExtended)) {
            error = $"{tool} 缺少坐标（x/y 必填；JCC_MOUSE_INPUT_EXTENDED=false）";
            return false;
        }
        if (!User32NativeMethods.GetCursorPos(out var current)) {
            error = $"{tool} 无法获取当前光标位置";
            return false;
        }
        var point = ResolvePoint(x, y, current.X, current.Y);
        rx = point.X;
        ry = point.Y;
        error = null;
        return true;
    }

    /// <summary>解析鼠标动作字符串</summary>
    internal static MouseAction ParseMouseAction(string action) => action.ToLowerInvariant() switch {
        "click" => MouseAction.Click,
        "right_click" or "rightclick" => MouseAction.RightClick,
        "double_click" or "doubleclick" => MouseAction.DoubleClick,
        "triple_click" or "tripleclick" => MouseAction.TripleClick,
        "middle" or "middle_click" or "middleclick" => MouseAction.MiddleClick,
        "left_down" or "leftdown" => MouseAction.LeftDown,
        "left_up" or "leftup" => MouseAction.LeftUp,
        _ => MouseAction.Click,
    };

    /// <summary>解析滚动方向字符串（对齐 Claude scroll_direction）</summary>
    internal static ScrollDirection ParseScrollDirection(string direction) => direction.ToLowerInvariant() switch {
        "down" => ScrollDirection.Down,
        "left" => ScrollDirection.Left,
        "right" => ScrollDirection.Right,
        _ => ScrollDirection.Up,
    };

    /// <summary>解析修饰键字符串（支持 shift|control 组合）</summary>
    internal static KeyModifier ParseKeyModifier(string modifiers) {
        var result = KeyModifier.None;
        var parts = modifiers.ToLowerInvariant().Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts) {
            result |= part switch {
                "shift" => KeyModifier.Shift,
                "control" or "ctrl" => KeyModifier.Control,
                "alt" => KeyModifier.Alt,
                "win" or "windows" => KeyModifier.Win,
                _ => KeyModifier.None,
            };
        }
        return result;
    }
}