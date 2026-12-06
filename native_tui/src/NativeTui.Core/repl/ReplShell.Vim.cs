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

    private sealed class VimController(ReplShell host)
    {
    public bool TryHandleVimKey(KeyPress key)
    {
        if (host._inputState.VimEngine is not { } vimEngine)
        {
            return false;
        }

        var modeBefore = vimEngine.Mode;
        var consumed = key.Kind == KeyKind.Escape ? HandleVimEscape(key) : HandleVimPlainKey(key);
        if (vimEngine.Mode != modeBefore)
        {
            RefreshVimFooter();
        }

        return consumed;
    }

    public bool HandleVimEscape(KeyPress key)
    {
        if (host._inputState.VimEngine is not { } vimEngine)
        {
            return false;
        }

        if (vimEngine.Mode == VimMode.Insert)
        {
            DispatchVimEffects(vimEngine.HandleKey(key));
            return true;
        }

        vimEngine.HandleKey(key);
        if (host.IsBusy)
        {
            host.HandleEscape();
        }

        return true;
    }

    public bool HandleVimPlainKey(KeyPress key)
    {
        if (host._inputState.VimEngine is not { } vimEngine)
        {
            return false;
        }

        var effects = vimEngine.HandleKey(key);
        if (effects.Count == 1 && effects[0].Kind == VimEffectKind.PassThrough)
        {
            return false;
        }

        DispatchVimEffects(effects);
        return true;
    }

    public void DispatchVimEffects(IReadOnlyList<VimEffect> effects)
    {
        foreach (var effect in effects)
        {
            switch (effect.Kind)
            {
                case VimEffectKind.ApplyText:
                    // vim 文本编辑强制开新 undo 组（u 撤单步 — 打字时间窗合并不吞并 vim 步骤）
                    host._inputState.Input.ForceNewUndoGroup();
                    host._inputState.Input.ReplaceAt(effect.Text ?? string.Empty, effect.Offset);
                    SyncVimMirror();
                    break;
                case VimEffectKind.MoveCursor:
                    host._inputState.Input.SetCursor(effect.Offset);
                    SyncVimMirror();
                    break;
                case VimEffectKind.EnterInsert:
                    host._inputState.Input.SetCursor(effect.Offset);
                    SyncVimMirror();
                    break;
                case VimEffectKind.UndoRequested:
                    host._inputState.Input.Undo();
                    SyncVimMirror();
                    break;
                case VimEffectKind.PassThrough:
                case VimEffectKind.None:
                    // PassThrough 已在 HandleVimPlainKey 分流透传不达此处（防御无动作）；
                    // None = 纯内部状态变化无接线动作（VimTypes.cs:269-270）
                    break;
            }
        }
    }

    public void SyncVimMirror()
    {
        if (host._inputState.VimEngine is null)
        {
            return;
        }

        host._inputState.VimEngine.WrapWidth = Math.Max(1, host._sizeSource.Current.Cols - PromptInputBox.PromptWidth);
        host._inputState.VimEngine.Sync(host._inputState.Input.Text, host._inputState.Input.CursorCol);
    }

    public void RefreshVimFooter()
    {
        if (host._inputState.VimEngine is null)
        {
            return;
        }

        host._collab.View.Footer = host._collab.View.Footer with
        {
            VimMode = host._inputState.VimEngine.Mode == VimMode.Insert ? host._inputState.VimEngine.StatusLine : null,
        };
    }
    }
}
