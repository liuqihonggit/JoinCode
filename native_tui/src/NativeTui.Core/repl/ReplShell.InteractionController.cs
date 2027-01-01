namespace NativeTui.Core.Repl;

internal sealed partial class InteractionController(ReplShell host)
    {
    /// <summary>transcript 模态按键（S6 收敛 — S5 TranscriptController 唯一引擎）：
    /// 分派契约 `IsActive ? (TryHandleKey || toggle) : toggle` — Controller 未消费
    ///（less 键位/搜索/退出之外）且命中 app:toggleTranscript 绑定时切换退出（默认 ctrl+o —
    /// B4 表驱动与外层进入键同源；搜索栏打开时该键故意穿透供此路径退出）；
    /// ctrl+c 穿透回宿主继续分派（TranscriptController 注释契约 — 复制/全局路径）；
    /// 其余未消费键吞掉（模态 — 字符不进输入框）。
    /// 每键后同步视图投影（滚动/搜索/进出态立即反映 — 渲染帧兜底刷新）。</summary>
    public void HandleTranscriptKey(KeyPress key)
    {
        // TASK407 — transcript 模态内 Ctrl+X [ 序列进入选择模式（与主输入区键位表同键位）。
        if (host._hostState.TuiTranscriptSelect)
        {
            if (host._hostState.TranscriptSequencePending)
            {
                host._hostState.TranscriptSequencePending = false;
                if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false, Input: "[" })
                {
                    ToggleTranscriptSelectMode();
                    return;
                }
            }
            else if (key is { Kind: KeyKind.Char, Ctrl: true, Meta: false, Input: "x" })
            {
                host._hostState.TranscriptSequencePending = true;
                return;
            }
        }

        // TASK066 C3 — 捕获翻转前激活态：q/Esc 在 Controller 内部退出（ExitTranscript）不经过
        // ToggleTranscript，消费后统一经 SyncAlternateScreen 对称收口备用屏
        var wasActive = host._transcript.IsActive;
        if (host._transcript.TryHandleKey(key))
        {
            SyncAlternateScreen(wasActive);
            DumpTranscriptToScrollbackIfPending();
            SyncTranscriptView();
            return;
        }

        // TASK066 B4 — transcript 退出切换键走表（app:toggleTranscript 默认 ctrl+o — 用户表
        // 改绑后进出键一致；Transcript 桶键级回退 Global，less 键位等模态内部键保持硬编码）
        if (host._keybindings.MatchAction(KeybindingContext.Transcript, key) == KeybindingAction.AppToggleTranscript)
        {
            ToggleTranscript();
            return;
        }

        if (key.Ctrl && key is { Kind: KeyKind.Char, Input: "c" })
        {
            // TranscriptController 契约兑现 — ctrl+c 不吞键，穿透回宿主全局分派（TASK059 复制路径）
            host.HandleCtrlKey(key);
        }

        // 其余未消费键吞掉（模态 — 修饰组合穿透回宿主仅 toggle 绑定/ctrl+c 语义）
    }

    /// <summary>切换 transcript 模态 + 视图投影同步 — 进入整屏独占模态时清除建议态
    /// （防激活期建议劫持 Up/Tab/Enter/Esc — 独占不变量：transcript 激活时建议不可达）；
    /// TASK066 C3 — 翻转后备用屏对称收口（进入 Enter 升级真备用屏独占 / 退出 Exit 恢复主屏）。</summary>
    public void ToggleTranscript()
    {
        var wasActive = host._transcript.IsActive;
        host._hostState.TranscriptSequencePending = false;
        host._transcript.Toggle();
        if (host._transcript.IsActive)
        {
            host._inputState.Suggester?.Dismiss();
            host._atState.Items = null;
        }

        SyncAlternateScreen(wasActive);
        SyncTranscriptView();

    }

    /// <summary>/find 命令接线（TASK416 — 对齐 Kimi Code 2.9 会话内查找）：未在详细转录时先切换进入
    /// （冻结快照 + 备用屏 + verbose），随后打开搜索栏；query 非空时预填并跳到最近匹配，栏保持打开可继续编辑。</summary>
    /// <param name="query">搜索关键词（空串只打开空搜索栏等待输入）。</param>
    public void OpenTranscriptFind(string query)
    {
        if (!host._transcript.IsActive)
        {
            ToggleTranscript();
        }

        host._transcript.OpenSearch(query);
        SyncTranscriptView();
    }

    /// <summary>切换 transcript 选择模式（TASK407 — Ctrl+X [ 触发；未激活时先进入 transcript 模态）。</summary>
    public void ToggleTranscriptSelectMode()
    {
        if (!host._hostState.TuiTranscriptSelect)
        {
            return;
        }

        var wasActive = host._transcript.IsActive;
        host._transcript.ToggleSelectMode();
        SyncAlternateScreen(wasActive);
        SyncTranscriptView();
        var selection = host._transcript.Selection;
        host._hostState.Notifications.Enqueue(selection.IsSelectModeActive
            ? "transcript 选择模式：hjkl/方向键 移动 · v/V 选区 · y 复制 · Esc 取消 · q 退出"
            : "已退出 transcript 选择模式");
    }

    /// <summary>备用屏与 transcript 激活态同步（TASK066 C3 统一收口点）— 翻转时对称
    /// Enter（进入真备用屏）/ Exit（恢复主屏）；无翻转或 controller 为 null 时零输出。
    /// 调用方：ToggleTranscript（ctrl+o 路径）+ HandleTranscriptKey（q/Esc Controller
    /// 内部退出路径 — 翻转前激活态由调用方捕获传入）。</summary>
    /// <param name="wasActive">翻转前 transcript 激活态（与当前态比对判定进出方向）。</param>
    public void SyncAlternateScreen(bool wasActive)
    {
        if (host._hostState.AlternateScreen is null || wasActive == host._transcript.IsActive)
        {
            return;
        }

        if (host._transcript.IsActive)
        {
            host._hostState.AlternateScreen.Enter();
        }
        else
        {
            host._hostState.AlternateScreen.Exit();
            // TASK077 — 备用屏退出禁用了所有鼠标模式，主屏需重新启用（否则点击/hover 失效）
            // 开关 JCC_NO_MOUSE_TRACKING — 设置时跳过（用户选择原生选区）
            if (TuiDisplayFlags.MouseTrackingEnabled)
            {
                host._output.Write(
                    DecPrivateMode.Enable(DecPrivateModeKind.MouseClickTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseEventTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseAnyEventTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseSgrEncoding));
            }
            // TASK077 — DEC 1049 不保存 scrollback，退出后清屏 + 首帧重绘恢复主屏内容。
            // 启动诊断行已作为 StartupLineItem 纫入 TUI 渲染，无需重输出到 scrollback。
            if (host._hostState.StartupLines.Count > 0)
            {
                host._output.Write(Sgr.Reset + Csi.EraseScreen() + Csi.EraseSavedLines() + Csi.CursorPosition(1, 1));

                host._renderState.FrontValid = false;
                host._screenBuffers.PrevOverride = null;
                host._renderState.Cursor = new CursorPos(Col: 0, Row: 0);
            }

            // TASK077/TASK145 — 清除 hover 拘留（退出备用屏时光标不在主屏注入项上）
            foreach (var item in host._collab.View.Messages.Items.OfType<PromptContextItem>())
            {
                item.IsHovered = false;
            }

            foreach (var item in host._collab.View.Messages.Items.OfType<UserMessageItem>())
            {
                item.IsHovered = false;
            }
        }
    }

    /// <summary>transcript dump-to-scrollback（TASK073 — 基准 REPL.tsx:4332-4338 [ Diagnostic escape hatch）：
    /// [ 键退出 transcript 时把全文写到主屏 scrollback（已退出备用屏 — SyncAlternateScreen 已调），
    /// 让终端原生 cmd-F/tmux 搜索能找到 transcript 内容。无待 dump 时零操作。</summary>
    public void DumpTranscriptToScrollbackIfPending()
    {
        var dumpText = host._transcript.TakePendingDump();
        if (dumpText is null)
        {
            return;
        }

        host._output.Write(dumpText);
    }
}
