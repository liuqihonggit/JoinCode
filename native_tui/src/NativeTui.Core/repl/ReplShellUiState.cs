namespace NativeTui.Core.Repl;

/// <summary>渲染运行态 — 帧有效性、视口、动画与主循环开关的单一状态源。</summary>
internal sealed class ReplRenderState {
    /// <summary>是否支持同步输出。</summary>
    public bool SyncOutputSupported { get; set; }

    /// <summary>是否内联模式。</summary>
    public bool Inline { get; set; }

    /// <summary>是否启用 kitty 键盘协议。</summary>
    public bool KittyKeyboard { get; set; }

    /// <summary>前帧是否有效。</summary>
    public bool FrontValid { get; set; }

    /// <summary>是否强制全量重绘（清视口 + 清保存行 ED3 + 整帧重绘；ctrl+l / /clear 等显式清屏路径）。</summary>
    public bool ForceFullReset { get; set; }

    /// <summary>是否下帧软重锚定（清视口 + 光标归位整帧重绘，**不发 ED3** 保留终端 scrollback）。
    /// 退出浏览态 / 终端高度变化等相对光标模型失同步、但用户既有历史必须保留的场景。</summary>
    public bool SoftReanchor { get; set; }

    /// <summary>是否内联浏览模式。</summary>
    public bool InlineBrowse { get; set; }

    /// <summary>内联浏览待处理滚轮。</summary>
    public int InlineBrowsePendingWheel { get; set; }

    /// <summary>上一帧视口行数。</summary>
    public int LastViewportRows { get; set; }

    /// <summary>转录换行列数。</summary>
    public int TranscriptWrapCols { get; set; }

    /// <summary>引擎死锁忙等拍数。</summary>
    public int EngineDeadBusyTicks { get; set; }

    /// <summary>上一帧视口光标。</summary>
    public (int Row, int Col)? LastViewportCursor { get; set; }

    /// <summary>输入唤醒是否挂起。</summary>
    public bool InputWakePending { get; set; }

    /// <summary>动画时钟毫秒。</summary>
    public long AnimTimeMs { get; set; }

    /// <summary>主循环是否运行中。</summary>
    public bool Running { get; set; } = true;

    /// <summary>是否待清屏。</summary>
    public bool ScreenClearPending { get; set; }

    /// <summary>当前光标位置。</summary>
    public CursorPos Cursor { get; set; }
}

/// <summary>交互 UI 态 — 输入草稿、提交历史索引、退出/待机计时与搜索调度的单一状态源。</summary>
internal sealed class ReplUiState {
    /// <summary>是否程序化填充中。</summary>
    public bool ProgrammaticFill { get; set; }

    /// <summary>搜索前草稿。</summary>
    public string PreSearchDraft { get; set; } = string.Empty;

    /// <summary>上次 Escape 时间戳。</summary>
    public long LastEscapeMs { get; set; }

    /// <summary>忙时「再按一次 Esc 打断」的首按时间戳（0 = 未在确认窗口内）。与 <see cref="LastEscapeMs"/> 分开记：
    /// 那个管闲时双击清空输入，两个双击语义不同，共用会在忙闲切换时串扰。</summary>
    public long InterruptConfirmMs { get; set; }

    /// <summary>上次 Ctrl+D 退出时间戳。</summary>
    public long LastCtrlDExitMs { get; set; }

    /// <summary>上次 Ctrl+C 退出时间戳。</summary>
    public long LastCtrlCExitMs { get; set; }

    /// <summary>上次提交文本。</summary>
    public string LastSubmittedText { get; set; } = string.Empty;

    /// <summary>上次提交索引。</summary>
    public int LastSubmittedIndex { get; set; } = -1;

    /// <summary>暂存输入。</summary>
    public string StashedInput { get; set; } = string.Empty;

    /// <summary>是否请求取消提问。</summary>
    public bool AskQuestionCancelRequested { get; set; }

    /// <summary>剪贴板图片是否处理中。</summary>
    public bool ClipboardImageActive { get; set; }

    /// <summary>外部编辑器是否处理中。</summary>
    public bool ExternalEditorActive { get; set; }

    /// <summary>待导出文本。</summary>
    public string PendingExportText { get; set; } = string.Empty;

    /// <summary>待机返回是否永不触发。</summary>
    public bool IdleReturnNever { get; set; }

    /// <summary>待机返回阈值分钟。</summary>
    public int IdleReturnThresholdMinutes { get; set; }

    /// <summary>上次回合完成时间戳。</summary>
    public long LastTurnCompletionMs { get; set; } = -1;

    /// <summary>待机返回 token 阈值。</summary>
    public long IdleReturnTokenThreshold { get; set; }

    /// <summary>全局搜索挂起起始时间戳。</summary>
    public long GlobalSearchPendingSinceMs { get; set; }

    /// <summary>全局搜索已派发查询。</summary>
    public string GlobalSearchDispatchedQuery { get; set; } = string.Empty;

    /// <summary>/reload-tui 键位重载错误数（TASK416 — 异步主题重读完成后一并汇报）。</summary>
    public int ReloadTuiKeyErrors { get; set; }

    /// <summary>/reload-tui 键位重载首条错误文本（无错误为 null）。</summary>
    public string? ReloadTuiFirstKeyError { get; set; }
}