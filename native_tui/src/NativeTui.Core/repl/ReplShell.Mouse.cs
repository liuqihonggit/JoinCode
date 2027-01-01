namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 鼠标事件与选区渲染（partial；行为已迁入 MouseController）。</summary>
public sealed partial class ReplShell
{
    private MouseController _mouse;

    public void HandleMouseEvent(MouseEvent evt) => _mouse.HandleMouseEvent(evt);

    /// <summary>复制当前选中文本并清除选区（TASK412 — Ctrl+C 有选区时复制；false = 无选区/无选中文本/无复制委托）。</summary>
    internal bool TryCopySelection() => _mouse.TryCopyCurrentSelection();

    internal void ApplySelectionHighlight(Screen screen, SelectionState selection) => _mouse.ApplySelectionHighlight(screen, selection);

    /// <summary>鼠标事件与选区行为 — 从 ReplShell 迁出的独立控制器（持有宿主引用访问共享状态）。</summary>
}
