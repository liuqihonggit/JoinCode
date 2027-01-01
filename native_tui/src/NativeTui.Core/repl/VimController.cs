namespace NativeTui.Core.Repl;

/// <summary>Vim 模式控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class VimController(ReplShell host)
{
    /// <summary>Vim 光标形状切换启用（<c>Vim.CursorShape</c>，默认 0 关闭；关闭零序列发射）。</summary>
    internal static bool CursorShapeEnabled => TuiParams.GetInt("Vim.CursorShape") != 0;

    /// <summary>退出/崩溃兜底复位序列（开关开启 = DECSCUSR 0 q；关闭 = 空串，旧退出序列逐字不变）。</summary>
    internal static string CursorShapeResetSequence => CursorShapeEnabled ? Csi.CursorShapeDefault() : string.Empty;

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
            ApplyCursorShape(vimEngine.Mode);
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
                case VimEffectKind.RedoRequested:
                    host._inputState.Input.Redo();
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

    /// <summary>按当前 Vim 模式同步终端光标形状（开关关闭零发射；引擎未装配直接返回）。</summary>
    internal void ApplyCursorShape()
    {
        if (host._inputState.VimEngine is not { } vimEngine)
        {
            return;
        }

        ApplyCursorShape(vimEngine.Mode);
    }

    /// <summary>按指定模式发射光标形状序列（NORMAL 稳定块状 / INSERT 稳定竖线；发射即 Flush）。</summary>
    private void ApplyCursorShape(VimMode mode)
    {
        if (!CursorShapeEnabled)
        {
            return;
        }

        host._output.Write(mode == VimMode.Normal
            ? Csi.CursorShapeBlockSteady()
            : Csi.CursorShapeBarSteady());
        host._output.Flush();
    }

    /// <summary>恢复终端默认光标形状（退出 Vim 模式/外壳销毁路径调用；开关关闭零发射）。</summary>
    internal void ResetCursorShape()
    {
        if (!CursorShapeEnabled)
        {
            return;
        }

        host._output.Write(Csi.CursorShapeDefault());
        host._output.Flush();
    }
}
