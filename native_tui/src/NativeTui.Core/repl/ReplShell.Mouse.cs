namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 鼠标事件与选区渲染（partial；行为已迁入 MouseController）。</summary>
public sealed partial class ReplShell
{
    private readonly MouseController _mouse;

    public void HandleMouseEvent(MouseEvent evt) => _mouse.HandleMouseEvent(evt);

    internal void ApplySelectionHighlight(Screen screen, SelectionState selection) => _mouse.ApplySelectionHighlight(screen, selection);

    /// <summary>鼠标事件与选区行为 — 从 ReplShell 迁出的独立控制器（持有宿主引用访问共享状态）。</summary>
}
