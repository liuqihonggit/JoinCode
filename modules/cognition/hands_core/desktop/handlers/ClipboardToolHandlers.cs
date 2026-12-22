namespace Tools.Handlers;

/// <summary>
/// 通用桌面剪贴板工具 — 包装既有 IClipboardService，暴露读写为 MCP 工具（TASK342）。
/// 对齐 Claude 扩展工具集 read_clipboard/write_clipboard 与微软 W365 桌面族 clipboard。
/// </summary>
[McpToolDispatch(ToolCategory.DesktopControl)]
public class ClipboardToolHandlers {
    private readonly IClipboardService _clipboard;
    private readonly ILogger<ClipboardToolHandlers>? _logger;

    /// <summary>构造剪贴板工具处理器实例。</summary>
    /// <param name="clipboard">跨平台剪贴板服务（生成器已注册为单例）。</param>
    /// <param name="logger">可选的日志记录器。</param>
    public ClipboardToolHandlers(
        IClipboardService clipboard,
        ILogger<ClipboardToolHandlers>? logger = null) {
        _clipboard = clipboard;
        _logger = logger;
    }

    /// <summary>读取系统剪贴板文本</summary>
    [McpTool("clipboard_read", "读取系统剪贴板的文本内容", "desktop")]
    public async Task<ToolResult> ReadAsync(CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("clipboard_read 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        var text = await _clipboard.GetTextAsync(ct).ConfigureAwait(false);
        if (text is null)
            return ToolResultBuilder.Success().WithText("剪贴板为空或不可读").Build();
        return ToolResultBuilder.Success().WithText($"剪贴板内容:\n{text}").Build();
    }

    /// <summary>写入系统剪贴板文本</summary>
    [McpTool("clipboard_write", "写入文本到系统剪贴板", "desktop")]
    public async Task<ToolResult> WriteAsync(
        [McpToolParameter("要写入剪贴板的文本", Required = true)] string text,
        CancellationToken ct = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.ComputerUseExtended))
            return ToolResultBuilder.Error().WithText("clipboard_write 已关闭（JCC_COMPUTER_USE_EXTENDED=false）").Build();
        await _clipboard.SetTextAsync(text, ct).ConfigureAwait(false);
        _logger?.LogDebug("剪贴板已写入 {Length} 字符", text.Length);
        return ToolResultBuilder.Success().WithText($"已写入剪贴板（{text.Length} 字符）").Build();
    }
}
