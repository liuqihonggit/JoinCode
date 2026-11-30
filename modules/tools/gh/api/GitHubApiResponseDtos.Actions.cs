namespace McpToolDispatch;

/// <summary>Workflow 列表响应 — GET /actions/workflows</summary>
internal sealed class WorkflowListResponse {
    /// <summary>总数</summary>
    [JsonPropertyName("total_count")]
    public int TotalCount { get; init; }
    /// <summary>workflow 列表</summary>
    [JsonPropertyName("workflows")]
    public List<WorkflowResponse> Workflows { get; init; } = new();
}
/// <summary>Workflow 响应 — GET /actions/workflows/{id}</summary>
internal sealed class WorkflowResponse {
    /// <summary>Workflow ID</summary>
    [JsonPropertyName("id")]
    public WorkflowId Id { get; init; }
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>路径</summary>
    [JsonPropertyName("path")]
    public string Path { get; init; } = "";
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>YAML 定义内容</summary>
    [JsonPropertyName("definition")]
    public string? Definition { get; init; }
}
/// <summary>Check-run 列表响应 — GET /commits/{sha}/check-runs</summary>
internal sealed class CheckRunListResponse {
    /// <summary>check_runs 列表</summary>
    [JsonPropertyName("check_runs")]
    public List<CheckRunItemResponse> CheckRuns { get; init; } = new();
}
/// <summary>Check-run 项</summary>
internal sealed class CheckRunItemResponse {
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>状态(queued/in_progress/completed)</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }
    /// <summary>结论(success/failure/cancelled/skipped/neutral/timed_out)</summary>
    [JsonPropertyName("conclusion")]
    public string? Conclusion { get; init; }
    /// <summary>开始时间(ISO 8601)</summary>
    [JsonPropertyName("started_at")]
    public string? StartedAt { get; init; }
    /// <summary>完成时间(ISO 8601)</summary>
    [JsonPropertyName("completed_at")]
    public string? CompletedAt { get; init; }
    /// <summary>详情 URL</summary>
    [JsonPropertyName("details_url")]
    public string? DetailsUrl { get; init; }
}
/// <summary>Workflow run 列表响应 — GET /actions/runs</summary>
internal sealed class WorkflowRunListResponse {
    /// <summary>workflow_runs 列表</summary>
    [JsonPropertyName("workflow_runs")]
    public List<WorkflowRunItemResponse> WorkflowRuns { get; init; } = new();
}
/// <summary>Workflow run 项</summary>
internal sealed class WorkflowRunItemResponse {
    /// <summary>run ID(GitHub API 返回数字)</summary>
    [JsonPropertyName("id")]
    public RunId Id { get; init; }
    /// <summary>结论</summary>
    [JsonPropertyName("conclusion")]
    public string? Conclusion { get; init; }
}
/// <summary>Run 详情响应 — GET /actions/runs/{id}（含 status/conclusion/html_url/display_title 等关键字段）</summary>
internal sealed class RunDetailResponse {
    /// <summary>Run ID</summary>
    [JsonPropertyName("id")]
    public RunId Id { get; init; }
    /// <summary>Run 名称</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
    /// <summary>head commit SHA</summary>
    [JsonPropertyName("head_sha")]
    public string? HeadSha { get; init; }
    /// <summary>head 分支名</summary>
    [JsonPropertyName("head_branch")]
    public string? HeadBranch { get; init; }
    /// <summary>状态(queued/in_progress/completed)</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }
    /// <summary>结论(success/failure/cancelled/timed_out/neutral)</summary>
    [JsonPropertyName("conclusion")]
    public string? Conclusion { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>显示标题</summary>
    [JsonPropertyName("display_title")]
    public string? DisplayTitle { get; init; }
    /// <summary>run 编号</summary>
    [JsonPropertyName("run_number")]
    public RunNumber RunNumber { get; init; }
    /// <summary>触发事件</summary>
    [JsonPropertyName("event")]
    public string? Event { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>更新时间</summary>
    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; init; }
    /// <summary>重试次数(1=首次,2=第一次重试,...) — 大于 1 表示此 run 被重试过,首次尝试可能失败/超时</summary>
    [JsonPropertyName("run_attempt")]
    public int RunAttempt { get; init; }
}
/// <summary>Run 列表(run_number 查找用) — GET /actions/runs</summary>
internal sealed class RunNumberLookupListResponse {
    /// <summary>workflow_runs 列表</summary>
    [JsonPropertyName("workflow_runs")]
    public List<RunNumberLookupItemResponse> WorkflowRuns { get; init; } = new();
}
/// <summary>Run 列表项(run_number 查找用)</summary>
internal sealed class RunNumberLookupItemResponse {
    /// <summary>Run ID</summary>
    [JsonPropertyName("id")]
    public RunId Id { get; init; }
    /// <summary>run 编号</summary>
    [JsonPropertyName("run_number")]
    public RunNumber RunNumber { get; init; }
}
/// <summary>Run job 列表响应 — GET /actions/runs/{id}/jobs</summary>
internal sealed class RunJobListResponse {
    /// <summary>job 列表</summary>
    [JsonPropertyName("jobs")]
    public List<RunJobItemResponse> Jobs { get; init; } = new();
}
/// <summary>Run job 项</summary>
internal sealed class RunJobItemResponse {
    /// <summary>Job ID</summary>
    [JsonPropertyName("id")]
    public RunJobId Id { get; init; }
    /// <summary>Job 名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = "";
    /// <summary>结论</summary>
    [JsonPropertyName("conclusion")]
    public string? Conclusion { get; init; }
    /// <summary>check-run API URL — 尾段为 check_run_id,用于拉 annotations 探测超时取消(exceeded the maximum execution time)</summary>
    [JsonPropertyName("check_run_url")]
    public string? CheckRunUrl { get; init; }
}
/// <summary>Check-run annotation 项 — GET /check-runs/{id}/annotations 直接返回数组</summary>
internal sealed class CheckRunAnnotationResponse {
    /// <summary>注解级别(failure/warning/notice)</summary>
    [JsonPropertyName("annotation_level")]
    public string AnnotationLevel { get; init; } = "";
    /// <summary>注解消息 — 超时取消判据: "The job has exceeded the maximum execution time of 35m0s"</summary>
    [JsonPropertyName("message")]
    public string Message { get; init; } = "";
}
/// <summary>CI 告警通知 — 后台监控发现新失败 job 时写入 LSM(gh:ci_alert: 前缀)供 AI 调阅</summary>
internal sealed class CiAlertDto {
    /// <summary>Run ID</summary>
    [JsonPropertyName("run_id")]
    public string RunId { get; set; } = "";
    /// <summary>Job ID</summary>
    [JsonPropertyName("job_id")]
    public long JobId { get; set; }
    /// <summary>Job 名称</summary>
    [JsonPropertyName("job_name")]
    public string JobName { get; set; } = "";
    /// <summary>Job 结论(failure/cancelled/timed_out)</summary>
    [JsonPropertyName("conclusion")]
    public string Conclusion { get; set; } = "";
    /// <summary>告警时间(ISO 8601)</summary>
    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = "";
}
/// <summary>Run artifact 列表响应 — GET /actions/runs/{id}/artifacts</summary>
internal sealed class RunArtifactListResponse {
    /// <summary>artifact 列表</summary>
    [JsonPropertyName("artifacts")]
    public List<RunArtifactItemResponse> Artifacts { get; init; } = new();
}
/// <summary>Run artifact 项</summary>
internal sealed class RunArtifactItemResponse {
    /// <summary>Artifact ID</summary>
    [JsonPropertyName("id")]
    public RunArtifactId Id { get; init; }
    /// <summary>Artifact 名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
/// <summary>Workflow run 列表响应(Brief 格式化) — GET /actions/runs</summary>
internal sealed class WorkflowRunListBriefResponse {
    /// <summary>总数</summary>
    [JsonPropertyName("total_count")]
    public int TotalCount { get; init; }
    /// <summary>workflow_runs 列表</summary>
    [JsonPropertyName("workflow_runs")]
    public List<WorkflowRunBriefItemResponse> WorkflowRuns { get; init; } = new();
}
/// <summary>Workflow run 列表项(Brief 格式化)</summary>
internal sealed class WorkflowRunBriefItemResponse {
    /// <summary>Run ID</summary>
    [JsonPropertyName("id")]
    public RunId Id { get; init; }
    /// <summary>Run 名称</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
    /// <summary>head 分支名</summary>
    [JsonPropertyName("head_branch")]
    public string? HeadBranch { get; init; }
    /// <summary>状态(queued/in_progress/completed)</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }
    /// <summary>结论</summary>
    [JsonPropertyName("conclusion")]
    public string? Conclusion { get; init; }
    /// <summary>run 编号</summary>
    [JsonPropertyName("run_number")]
    public RunNumber RunNumber { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>更新时间</summary>
    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>显示标题</summary>
    [JsonPropertyName("display_title")]
    public string? DisplayTitle { get; init; }
    /// <summary>触发事件</summary>
    [JsonPropertyName("event")]
    public string? Event { get; init; }
}
