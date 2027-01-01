namespace NativeTui.Core.Repl;

/// <summary>ReplShell — Vim 模式（partial；行为已迁入 VimController）。</summary>
public sealed partial class ReplShell
{
    private VimController _vimCtrl;
    internal bool TryHandleVimKey(KeyPress key) => _vimCtrl.TryHandleVimKey(key);
    internal bool HandleVimEscape(KeyPress key) => _vimCtrl.HandleVimEscape(key);
    internal bool HandleVimPlainKey(KeyPress key) => _vimCtrl.HandleVimPlainKey(key);
    internal void DispatchVimEffects(IReadOnlyList<VimEffect> effects) => _vimCtrl.DispatchVimEffects(effects);
    internal void SyncVimMirror() => _vimCtrl.SyncVimMirror();
    internal void RefreshVimFooter() => _vimCtrl.RefreshVimFooter();
    internal void ApplyVimCursorShape() => _vimCtrl.ApplyCursorShape();
    internal void ResetVimCursorShape() => _vimCtrl.ResetCursorShape();
}
