namespace NativeTui.Core.Repl;

/// <summary>对话框挂载态 — 命令/问答/模型选择/导出/快速打开/搜索/会话/待机返回的单一持有者。</summary>
internal sealed class ReplDialogState {
    /// <summary>命令交互对话框协调器。</summary>
    public CommandDialogCoordinator CommandDialog { get; set; } = new();

    /// <summary>问答对话框协调器。</summary>
    public AskQuestionCoordinator AskQuestions { get; set; } = new();

    /// <summary>模型选择器协调器。</summary>
    public ModelPickerCoordinator ModelPicker { get; set; } = new();

    /// <summary>模型选择回调。</summary>
    public Action<string?>? ModelPickerCallback { get; set; }

    /// <summary>模型推理等级选择回调。</summary>
    public Action<PickerEffortLevel?>? ModelPickerEffortCallback { get; set; }

    /// <summary>导出对话框。</summary>
    public ExportDialog? ExportDialog { get; set; }

    /// <summary>快速打开对话框。</summary>
    public QuickOpenDialog? QuickOpenDialog { get; set; }

    /// <summary>全局搜索对话框。</summary>
    public GlobalSearchDialog? GlobalSearchDialog { get; set; }

    /// <summary>会话选择对话框。</summary>
    public SessionPickerDialog? SessionPickerDialog { get; set; }

    /// <summary>待机返回对话框。</summary>
    public IdleReturnDialog? IdleReturnDialog { get; set; }

    /// <summary>待机返回时暂存的输入。</summary>
    public (string Display, string Expanded)? IdleReturnPendingInput { get; set; }

    /// <summary>后台任务详情是否打开。</summary>
    public bool BackgroundTaskDetailOpen { get; set; }
}

/// <summary>后台任务态 — 异步结果队列、取消源、外部编辑器/导出回调与前台查询标识的单一持有者。</summary>
internal sealed class ReplBackgroundWorkState {
    /// <summary>bash 直通结果队列。</summary>
    public AsyncResultQueue<BashDirectResult> BashResults { get; set; } = new();

    /// <summary>权限解释结果队列。</summary>
    public AsyncResultQueue<PermissionExplanationView?> ExplanationResults { get; set; } = new();

    /// <summary>权限解释取消源。</summary>
    public CancellationTokenSource? ExplanationCts { get; set; }

    /// <summary>剪贴板图片任务。</summary>
    public Task? ClipboardImageTask { get; set; }

    /// <summary>剪贴板图片结果队列。</summary>
    public AsyncResultQueue<ImageAttachment?> ClipboardImageResults { get; set; } = new();

    /// <summary>外部编辑器任务。</summary>
    public Task? ExternalEditorTask { get; set; }

    /// <summary>外部编辑器结果队列。</summary>
    public AsyncResultQueue<(string Original, string? Edited)> ExternalEditorResults { get; set; } = new();

    /// <summary>导出写盘结果队列。</summary>
    public AsyncResultQueue<string?> ExportFileResults { get; set; } = new();

    /// <summary>全局搜索取消源。</summary>
    public CancellationTokenSource? GlobalSearchCts { get; set; }

    /// <summary>前台查询标识。</summary>
    public QueryId? ForegroundQueryId { get; set; }

    /// <summary>工作区根目录。</summary>
    public string? WorkspaceRoot { get; set; }

    /// <summary>导出写盘委托。</summary>
    public Func<string, Task<string?>>? SaveExportAsync { get; set; }

    /// <summary>外部编辑器启动委托。</summary>
    public Func<string, Task<string?>>? LaunchExternalEditor { get; set; }

    /// <summary>主题保存委托。</summary>
    public Func<string, Task>? SaveThemeAsync { get; set; }

    /// <summary>TASK416 — /reload-tui 主题重读委托（宿主重读 theme 设置 + 终端背景探测）。</summary>
    public Func<Task<string?>>? ReloadTuiAsync { get; set; }

    /// <summary>TASK416 — /reload-tui 重读结果队列（解析后的主题名；null = 主题未变更）。</summary>
    public AsyncResultQueue<string?> ReloadTuiResults { get; set; } = new();

    /// <summary>停止任务回调。</summary>
    public Action<string, string>? OnStopTask { get; set; }
}