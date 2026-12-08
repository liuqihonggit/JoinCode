namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 输入事件与编辑（partial；行为已迁入 InputController）。</summary>
public sealed partial class ReplShell
{
    private readonly InputController _inputCtrl;
    internal bool TryMoveInputVisual(int dy) => _inputCtrl.TryMoveInputVisual(dy);
    internal bool DrainInput() => _inputCtrl.DrainInput();
    internal bool IsBackslashContinue() => _inputCtrl.IsBackslashContinue();
    internal void HandleKey(ConsoleKeyInfo keyInfo) => _inputCtrl.HandleKey(keyInfo);
    internal void HandleRawKeyPress(KeyPress key) => _inputCtrl.HandleRawKeyPress(key);
    internal void HandleKeyPress(KeyPress key) => _inputCtrl.HandleKeyPress(key);
    internal void HandlePaste(string? pastedText) => _inputCtrl.HandlePaste(pastedText);
    internal void PruneOrphanedAttachments() => _inputCtrl.PruneOrphanedAttachments();
    internal void HandleCtrlKey(KeyPress key) => _inputCtrl.HandleCtrlKey(key);
    internal bool DispatchCtrlAction(KeybindingAction action) => _inputCtrl.DispatchCtrlAction(action);
    internal void HandleMetaKey(KeyPress key) => _inputCtrl.HandleMetaKey(key);
    internal void MoveWord(int direction) => _inputCtrl.MoveWord(direction);
}
