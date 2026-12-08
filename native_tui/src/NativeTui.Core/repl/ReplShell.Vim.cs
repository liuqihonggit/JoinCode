namespace NativeTui.Core.Repl;

/// <summary>ReplShell — Vim 模式（partial；行为已迁入 VimController）。</summary>
public sealed partial class ReplShell
{
    private readonly VimController _vimCtrl;
    private bool TryHandleVimKey(KeyPress key) => _vimCtrl.TryHandleVimKey(key);
    private bool HandleVimEscape(KeyPress key) => _vimCtrl.HandleVimEscape(key);
    private bool HandleVimPlainKey(KeyPress key) => _vimCtrl.HandleVimPlainKey(key);
    private void DispatchVimEffects(IReadOnlyList<VimEffect> effects) => _vimCtrl.DispatchVimEffects(effects);
    private void SyncVimMirror() => _vimCtrl.SyncVimMirror();
    private void RefreshVimFooter() => _vimCtrl.RefreshVimFooter();
}
