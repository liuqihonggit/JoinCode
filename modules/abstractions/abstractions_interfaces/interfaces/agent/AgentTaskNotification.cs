namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理任务通知（注入LLM对话的结构化XML通知）
/// </summary>
public sealed class AgentTaskNotification {
    /// <summary>获取任务标识。</summary>
    public required TaskId TaskId { get; init; }
    /// <summary>获取任务状态。</summary>
    public required string Status { get; init; }
    /// <summary>获取任务描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取工具使用标识。</summary>
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>获取任务输出。</summary>
    public string? Output { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? Error { get; init; }
    /// <summary>获取执行耗时（毫秒）。</summary>
    public long? ExecutionTimeMs { get; init; }
    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; }
    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>获取工具使用次数。</summary>
    public int? ToolUseCount { get; init; }
    /// <summary>获取 Token 总数。</summary>
    public int? TokenCount { get; init; }
    /// <summary>获取工作树路径。</summary>
    public string? WorktreePath { get; init; }
    /// <summary>获取工作树分支。</summary>
    public string? WorktreeBranch { get; init; }

    /// <summary>生成任务通知的 XML 表示。</summary>
    public string ToXml() {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<task-notification>");
        sb.Append("<task-id>").Append(TaskId).AppendLine("</task-id>");
        if (ToolUseId is { IsEmpty: false } toolUseId)
            sb.Append("<tool-use-id>").Append(toolUseId.Value).AppendLine("</tool-use-id>");
        sb.Append("<status>").Append(Status).AppendLine("</status>");
        sb.Append("<summary>Agent \"").Append(Description).Append("\" ").Append(Status).AppendLine("</summary>");
        if (!string.IsNullOrEmpty(Output)) {
            sb.AppendLine("<result>");
            sb.AppendLine(Output);
            sb.AppendLine("</result>");
        }
        if (!string.IsNullOrEmpty(Error))
            sb.Append("<error>").Append(Error).AppendLine("</error>");
        sb.AppendLine("<usage>");
        if (TokenCount.HasValue)
            sb.Append("<total_tokens>").Append(TokenCount.Value).AppendLine("</total_tokens>");
        if (ToolUseCount.HasValue)
            sb.Append("<tool_uses>").Append(ToolUseCount.Value).AppendLine("</tool_uses>");
        if (ExecutionTimeMs.HasValue)
            sb.Append("<duration_ms>").Append(ExecutionTimeMs.Value).AppendLine("</duration_ms>");
        sb.AppendLine("</usage>");
        if (Variant.HasValue)
            sb.Append("<agent-type>").Append(Role.ToValue()).Append(":").Append(Variant.Value.ToValue()).AppendLine("</agent-type>");
        else
            sb.Append("<agent-type>").Append(Role.ToValue()).AppendLine("</agent-type>");
        if (!string.IsNullOrEmpty(WorktreePath)) {
            sb.AppendLine("<worktree>");
            sb.Append("<worktreePath>").Append(WorktreePath).AppendLine("</worktreePath>");
            if (!string.IsNullOrEmpty(WorktreeBranch))
                sb.Append("<worktreeBranch>").Append(WorktreeBranch).AppendLine("</worktreeBranch>");
            sb.AppendLine("</worktree>");
        }
        sb.AppendLine("</task-notification>");
        return sb.ToString();
    }
}
