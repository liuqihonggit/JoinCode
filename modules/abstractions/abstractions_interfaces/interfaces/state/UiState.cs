namespace JoinCode.Abstractions.State;

/// <summary>
/// UI 状态
/// </summary>
public sealed record UiState {
    /// <summary>
    /// 状态栏文本
    /// </summary>
    public string? StatusLineText { get; init; }

    /// <summary>
    /// 当前展开的视图
    /// </summary>
    public string ExpandedView { get; init; } = "none";

    /// <summary>
    /// 选中的 Agent 索引
    /// </summary>
    public int SelectedAgentIndex { get; init; } = -1;

    /// <summary>
    /// 选中的任务索引
    /// </summary>
    public int SelectedTaskIndex { get; init; } = -1;

    /// <summary>
    /// 当前视图选择模式
    /// </summary>
    public string ViewSelectionMode { get; init; } = "none";

    /// <summary>
    /// 是否显示加载动画
    /// </summary>
    public bool IsLoading { get; init; }

    /// <summary>
    /// 加载提示文本
    /// </summary>
    public string? SpinnerTip { get; init; }

    /// <summary>
    /// 当前通知消息
    /// </summary>
    public NotificationState? CurrentNotification { get; init; }

    /// <summary>
    /// 通知队列
    /// </summary>
    public ImmutableList<NotificationState> NotificationQueue { get; init; } = ImmutableList<NotificationState>.Empty;
}
