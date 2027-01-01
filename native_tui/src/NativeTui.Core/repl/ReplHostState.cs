namespace NativeTui.Core.Repl;

/// <summary>ReplShell 宿主状态 — 搜索/帮助/输入模式/通知/权限/终端状态等可变 UI 状态的单一持有者。</summary>
internal sealed class ReplHostState {
    /// <summary>启动行。</summary>
    public List<(string Text, StartupLineKind Kind)> StartupLines { get; } = [];
    /// <summary>通知中心。</summary>
    public ReplNotifications Notifications { get; } = new();
    /// <summary>历史搜索态。</summary>
    public HistorySearch? Search { get; set; }
    /// <summary>搜索源。</summary>
    public ISearchSource? SearchSource { get; set; }
    /// <summary>状态行模板。</summary>
    public string? StatusLineTemplate { get; set; }

    /// <summary>状态行对齐方式（statusline.align 读取；默认 Right = 旧行为右对齐）。</summary>
    public StatusLineAlign StatusLineAlignment { get; set; } = StatusLineAlign.Right;
    /// <summary>TASK417 — 常驻页脚提示（种子时投影到 <see cref="FooterState.Notification"/>，右下 dim；null = 不显示）。</summary>
    public string? FooterHint { get; set; }
    /// <summary>序列首键。</summary>
    public KeyPress? SequenceFirstKey { get; set; }
    /// <summary>帮助面板是否打开。</summary>
    public bool HelpOpen { get; set; }
    /// <summary>是否失焦。</summary>
    public bool FocusBlurred { get; set; }
    /// <summary>输入模式。</summary>
    public InputMode InputMode { get; set; } = InputMode.Prompt;
    /// <summary>排队输入。</summary>
    public List<(string Display, string Expanded, IReadOnlyList<ImageAttachment> Attachments)> QueuedInputs { get; } = [];
    /// <summary>权限协调器。</summary>
    public PermissionCoordinator Permission { get; } = new();
    /// <summary>终端状态协调器。</summary>
    public TerminalStatusCoordinator? TerminalStatus { get; set; }
    /// <summary>备用屏控制器。</summary>
    public AlternateScreenController? AlternateScreen { get; set; }
    /// <summary>斜杠命令参数补全总开关（TASK407）。</summary>
    public bool SlashArgumentCompletion { get; set; }
    /// <summary>斜杠命令参数补全-回车按原文执行子开关（TASK407）。</summary>
    public bool SlashArgumentEnterTyped { get; set; }
    /// <summary>撤销重做总开关（TASK407）。</summary>
    public bool ComposerUndoRedo { get; set; }
    /// <summary>Vim 扩展键总开关（TASK407）。</summary>
    public bool VimExtraBindings { get; set; }
    /// <summary>Vim 扩展键-重做子开关（TASK407，已按父开关门控）。</summary>
    public bool VimRedoKey { get; set; }
    /// <summary>专注模式总开关（TASK407）。</summary>
    public bool TuiFocusMode { get; set; }
    /// <summary>专注模式-隐藏辅助面板子开关（TASK407，已按父开关门控）。</summary>
    public bool TuiFocusHidePanels { get; set; }
    /// <summary>专注模式当前是否开启。</summary>
    public bool FocusMode { get; set; }
    /// <summary>transcript 选择模式总开关（TASK407，已含父开关语义）。</summary>
    public bool TuiTranscriptSelect { get; set; }
    /// <summary>transcript 选择模式-复制子开关（TASK407，已按父开关门控）。</summary>
    public bool TuiTranscriptYank { get; set; }
    /// <summary>TUI 工作区总开关（TASK407）。</summary>
    public bool TuiWorkspace { get; set; }
    /// <summary>TUI 工作区-文件预览子开关（TASK407，已按父开关门控）。</summary>
    public bool TuiWorkspacePreview { get; set; }
    /// <summary>TUI 工作区-子代理转录子开关（TASK407，已按父开关门控）。</summary>
    public bool TuiWorkspaceSubagent { get; set; }
    /// <summary>transcript 模态内 Ctrl+X 序列前缀（等待第二键 [ 进入选择模式）。</summary>
    public bool TranscriptSequencePending { get; set; }
    /// <summary>上一回合失败/中断标记（Composer.FailureHint 消费 — 失败后空输入框占位提示判定源）；
    /// ReplBridgeDriver 事件置视图镜像，本宿主态在提交/首字符键入时双写清零。</summary>
    public bool TurnFailed { get; set; }
}
