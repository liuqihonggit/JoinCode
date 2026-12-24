namespace Core.Hooks.ToolPermission;

/// <summary>
/// 权限队列项 — 表示一个待处理的权限请求及其回调
/// </summary>
public sealed class PermissionQueueItem {
    /// <summary>
    /// 工具使用ID
    /// </summary>
    public required ToolUseId ToolUseId { get; init; }

    /// <summary>
    /// 工具名称
    /// </summary>
    public required string ToolName { get; init; }

    /// <summary>
    /// 工具描述
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// 工具输入参数
    /// </summary>
    public Dictionary<string, JsonElement> Input { get; init; } = [];

    /// <summary>
    /// 权限检查结果
    /// </summary>
    public PermissionResult? PermissionResult { get; init; }

    /// <summary>
    /// 权限提示开始时间
    /// </summary>
    public DateTimeOffset PermissionPromptStartTime { get; init; }

    /// <summary>
    /// 分类器检查是否进行中
    /// </summary>
    public bool ClassifierCheckInProgress { get; set; }

    /// <summary>
    /// 分类器是否自动批准
    /// </summary>
    public bool ClassifierAutoApproved { get; set; }

    /// <summary>
    /// 分类器匹配的规则名称
    /// </summary>
    public string? ClassifierMatchedRule { get; set; }

    /// <summary>
    /// 中止回调
    /// </summary>
    public Func<Task>? OnAbort { get; set; }

    /// <summary>
    /// 允许回调 — 参数为更新后的输入、权限更新列表、反馈文本
    /// </summary>
    public Func<Dictionary<string, JsonElement>?, List<PermissionUpdate>?, string?, Task>? OnAllow { get; set; }

    /// <summary>
    /// 拒绝回调 — 参数为反馈文本
    /// </summary>
    public Func<string?, Task>? OnReject { get; set; }

    /// <summary>
    /// 用户交互回调
    /// </summary>
    public Func<Task>? OnUserInteraction { get; set; }

    /// <summary>
    /// 关闭勾选框回调
    /// </summary>
    public Func<Task>? OnDismissCheckmark { get; set; }

    /// <summary>
    /// 重新检查权限回调
    /// </summary>
    public Func<Task<PermissionResult?>>? RecheckPermission { get; set; }
}
