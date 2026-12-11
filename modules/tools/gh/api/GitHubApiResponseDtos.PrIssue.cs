namespace McpToolDispatch;

/// <summary>Label 响应 — GET /labels</summary>
internal sealed class LabelResponse {
    /// <summary>标签 ID</summary>
    [JsonPropertyName("id")]
    public LabelId Id { get; init; }
    /// <summary>标签名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>颜色(6 字符 hex)</summary>
    [JsonPropertyName("color")]
    public string? Color { get; init; }
    /// <summary>描述</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }
}
/// <summary>Topics 响应 — GET /repos/{o}/{r}/topics</summary>
internal sealed class TopicsResponse {
    /// <summary>topic 名列表</summary>
    [JsonPropertyName("names")]
    public List<string> Names { get; init; } = new();
}
/// <summary>分支引用(嵌套对象,只需 ref)</summary>
internal sealed class BranchRefResponse {
    /// <summary>分支名</summary>
    [JsonPropertyName("ref")]
    public string Ref { get; init; } = "";
    /// <summary>commit SHA</summary>
    [JsonPropertyName("sha")]
    public string? Sha { get; init; }
}
/// <summary>标签引用(嵌套对象,只需 name)</summary>
internal sealed class LabelRefResponse {
    /// <summary>标签名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
/// <summary>分支列表项 — GET /repos/{o}/{r}/branches 数组元素</summary>
internal sealed class BranchListItemResponse {
    /// <summary>分支名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>最新 commit</summary>
    [JsonPropertyName("commit")]
    public BranchCommitRefResponse? Commit { get; init; }
    /// <summary>是否受分支保护</summary>
    [JsonPropertyName("protected")]
    public bool Protected { get; init; }
}
/// <summary>分支 commit 引用(嵌套)</summary>
internal sealed class BranchCommitRefResponse {
    /// <summary>commit SHA</summary>
    [JsonPropertyName("sha")]
    public string? Sha { get; init; }
}
/// <summary>PR 详情响应 — GET /pulls/{n}</summary>
internal sealed class PrDetailResponse {
    /// <summary>PR 编号</summary>
    [JsonPropertyName("number")]
    public PrNumber Number { get; init; }
    /// <summary>node ID(GraphQL)</summary>
    [JsonPropertyName("node_id")]
    public string? NodeId { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>是否已合并（REST 的 state 对 merged/closed 都返回 closed，必须看 merged 字段）</summary>
    [JsonPropertyName("merged")]
    public bool Merged { get; init; }
    /// <summary>合并时间（null=未合并）</summary>
    [JsonPropertyName("merged_at")]
    public string? MergedAt { get; init; }
    /// <summary>是否 draft</summary>
    [JsonPropertyName("draft")]
    public bool Draft { get; init; }
    /// <summary>是否可合并</summary>
    [JsonPropertyName("mergeable")]
    public bool? Mergeable { get; init; }
    /// <summary>可合并状态</summary>
    [JsonPropertyName("mergeable_state")]
    public string? MergeableState { get; init; }
    /// <summary>合并提交 SHA</summary>
    [JsonPropertyName("merge_commit_sha")]
    public string? MergeCommitSha { get; init; }
    /// <summary>diff URL</summary>
    [JsonPropertyName("diff_url")]
    public string? DiffUrl { get; init; }
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
    /// <summary>head 分支</summary>
    [JsonPropertyName("head")]
    public BranchRefResponse? Head { get; init; }
    /// <summary>base 分支</summary>
    [JsonPropertyName("base")]
    public BranchRefResponse? Base { get; init; }
    /// <summary>新增行数</summary>
    [JsonPropertyName("additions")]
    public int Additions { get; init; }
    /// <summary>删除行数</summary>
    [JsonPropertyName("deletions")]
    public int Deletions { get; init; }
    /// <summary>变更文件数</summary>
    [JsonPropertyName("changed_files")]
    public int ChangedFiles { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
}
/// <summary>PR 列表项 — pulls API 数组元素</summary>
internal sealed class PrListItemResponse {
    /// <summary>PR 编号</summary>
    [JsonPropertyName("number")]
    public PrNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>合并时间（null=未合并；REST 的 state 区分不出 merged/closed，PR 列表状态列靠它）</summary>
    [JsonPropertyName("merged_at")]
    public string? MergedAt { get; init; }
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
    /// <summary>源分支引用（head.ref — gh CLI BRANCH 列数据源；search API 精简响应可能缺省 null）</summary>
    [JsonPropertyName("head")]
    public PrHeadRefResponse? Head { get; init; }
    /// <summary>目标分支引用（base.ref — 与源分支合成 head→base 列）</summary>
    [JsonPropertyName("base")]
    public PrHeadRefResponse? Base { get; init; }
}
/// <summary>PR 分支引用（head/base 共用 — pulls API {ref: "..."} 形态）</summary>
internal sealed class PrHeadRefResponse {
    /// <summary>分支名</summary>
    [JsonPropertyName("ref")]
    public string Ref { get; init; } = "";
}
/// <summary>PR 列表 items 包装 — search API {items:[...]} 格式</summary>
internal sealed class PrListItemsResponse {
    /// <summary>PR 列表</summary>
    [JsonPropertyName("items")]
    public List<PrListItemResponse> Items { get; init; } = new();
}
/// <summary>Issue 详情响应 — GET /issues/{n}</summary>
internal sealed class IssueDetailResponse {
    /// <summary>Issue 编号</summary>
    [JsonPropertyName("number")]
    public IssueNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>标签列表</summary>
    [JsonPropertyName("labels")]
    public List<LabelRefResponse> Labels { get; init; } = new();
}
/// <summary>Issue 列表项 — issues API 数组元素</summary>
internal sealed class IssueListItemResponse {
    /// <summary>Issue 编号</summary>
    [JsonPropertyName("number")]
    public IssueNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
}
/// <summary>Issue 列表 items 包装 — search API {items:[...]} 格式</summary>
internal sealed class IssueListItemsResponse {
    /// <summary>Issue 列表</summary>
    [JsonPropertyName("items")]
    public List<IssueListItemResponse> Items { get; init; } = new();
}
/// <summary>Repo 详情响应 — GET /repos/{o}/{r}</summary>
internal sealed class RepoDetailResponse {
    /// <summary>仓库 node_id(数字 ID)</summary>
    [JsonPropertyName("id")]
    public RepoId Id { get; init; }
    /// <summary>仓库名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>全名(owner/repo)</summary>
    [JsonPropertyName("full_name")]
    public string FullName { get; init; } = "";
    /// <summary>是否私有</summary>
    [JsonPropertyName("private")]
    public bool Private { get; init; }
    /// <summary>默认分支</summary>
    [JsonPropertyName("default_branch")]
    public string? DefaultBranch { get; init; }
    /// <summary>star 数</summary>
    [JsonPropertyName("stargazers_count")]
    public int StargazersCount { get; init; }
    /// <summary>fork 数</summary>
    [JsonPropertyName("forks_count")]
    public int ForksCount { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
}
/// <summary>评论响应 — GET /issues/{n}/comments</summary>
internal sealed class CommentResponse {
    /// <summary>正文</summary>
    [JsonPropertyName("body")]
    public string Body { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
}
/// <summary>PR 状态项 — gh pr status 列表元素</summary>
internal sealed class PrStatusItemResponse {
    /// <summary>PR 编号</summary>
    [JsonPropertyName("number")]
    public PrNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
    /// <summary>head 分支</summary>
    [JsonPropertyName("head")]
    public BranchRefResponse? Head { get; init; }
    /// <summary>是否 draft</summary>
    [JsonPropertyName("draft")]
    public bool Draft { get; init; }
    /// <summary>是否可合并</summary>
    [JsonPropertyName("mergeable")]
    public bool? Mergeable { get; init; }
}
/// <summary>PR 引用(存在性检测用)</summary>
internal sealed class PullRequestRefResponse;
/// <summary>Issue 状态项 — gh issue status 列表元素</summary>
internal sealed class IssueStatusItemResponse {
    /// <summary>Issue 编号</summary>
    [JsonPropertyName("number")]
    public IssueNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("user")]
    public UserRefResponse? User { get; init; }
    /// <summary>PR 引用(存在则跳过,该条目是 PR 不是 Issue)</summary>
    [JsonPropertyName("pull_request")]
    public PullRequestRefResponse? PullRequest { get; init; }
}
/// <summary>Project 列表项</summary>
internal sealed class ProjectListItemResponse {
    /// <summary>编号</summary>
    [JsonPropertyName("number")]
    public ProjectNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }
    /// <summary>是否关闭</summary>
    [JsonPropertyName("closed")]
    public bool Closed { get; init; }
}
/// <summary>Project projectsV2 包装(含 nodes)</summary>
internal sealed class ProjectListWrapperResponse {
    /// <summary>projectsV2 节点</summary>
    [JsonPropertyName("projectsV2")]
    public GraphQLNodesResponse<ProjectListItemResponse> ProjectsV2 { get; init; } = new();
}
/// <summary>Project item content(嵌套)</summary>
internal sealed class ProjectItemContentResponse {
    /// <summary>编号</summary>
    [JsonPropertyName("number")]
    public ProjectItemNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
}
/// <summary>Project item</summary>
internal sealed class ProjectItemResponse {
    /// <summary>内容</summary>
    [JsonPropertyName("content")]
    public ProjectItemContentResponse? Content { get; init; }
}
/// <summary>Project items 包装(含 nodes)</summary>
internal sealed class ProjectItemsWrapperResponse {
    /// <summary>items 节点</summary>
    [JsonPropertyName("items")]
    public GraphQLNodesResponse<ProjectItemResponse> Items { get; init; } = new();
}
/// <summary>Project 详情</summary>
internal sealed class ProjectDetailResponse {
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }
    /// <summary>是否关闭</summary>
    [JsonPropertyName("closed")]
    public bool Closed { get; init; }
    /// <summary>items(含 nodes)</summary>
    [JsonPropertyName("items")]
    public GraphQLNodesResponse<ProjectItemResponse> Items { get; init; } = new();
}
/// <summary>Project projectV2 包装(含 id,用于 node_id 提取)</summary>
internal sealed class ProjectV2IdWrapperResponse {
    /// <summary>projectV2 节点</summary>
    [JsonPropertyName("projectV2")]
    public GraphQLNodeIdResponse? ProjectV2 { get; init; }
}
/// <summary>Project projectV2 详情包装(含完整 projectV2 节点)</summary>
internal sealed class ProjectV2DetailWrapperResponse {
    /// <summary>projectV2 节点</summary>
    [JsonPropertyName("projectV2")]
    public ProjectDetailResponse? ProjectV2 { get; init; }
}
/// <summary>完整 Branch protection 响应(仅提取 required_status_checks.contexts) — 用于 BuildSyncedContexts</summary>
internal sealed class BranchProtectionContextsResponse {
    /// <summary>required_status_checks 节点</summary>
    [JsonPropertyName("required_status_checks")]
    public RequiredStatusChecksResponse? RequiredStatusChecks { get; init; }
}
/// <summary>Project id+title 项(用于 FindProjectIdByTitle)</summary>
internal sealed class ProjectIdTitleItemResponse {
    /// <summary>node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
}
/// <summary>Project id+title 列表包装</summary>
internal sealed class ProjectIdTitleListWrapperResponse {
    /// <summary>projectsV2 节点</summary>
    [JsonPropertyName("projectsV2")]
    public GraphQLNodesResponse<ProjectIdTitleItemResponse> ProjectsV2 { get; init; } = new();
}
/// <summary>Project item content(用于 FindProjectItemId,只有 id)</summary>
internal sealed class ProjectItemIdContentResponse {
    /// <summary>node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
}
/// <summary>Project item(用于 FindProjectItemId)</summary>
internal sealed class ProjectItemIdItemResponse {
    /// <summary>item node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    /// <summary>content</summary>
    [JsonPropertyName("content")]
    public ProjectItemIdContentResponse? Content { get; init; }
}
/// <summary>Project node items 包装</summary>
internal sealed class ProjectNodeItemsWrapperResponse {
    /// <summary>items 节点</summary>
    [JsonPropertyName("items")]
    public GraphQLNodesResponse<ProjectItemIdItemResponse> Items { get; init; } = new();
}
/// <summary>Issue type 项</summary>
internal sealed class IssueTypeItemResponse {
    /// <summary>node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    /// <summary>类型名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
/// <summary>Issue type 列表包装</summary>
internal sealed class IssueTypeListWrapperResponse {
    /// <summary>issueTypes 节点</summary>
    [JsonPropertyName("issueTypes")]
    public GraphQLNodesResponse<IssueTypeItemResponse> IssueTypes { get; init; } = new();
}
/// <summary>Issue parent 引用(只有 id)</summary>
internal sealed class IssueParentRefResponse {
    /// <summary>parent node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
}
/// <summary>Issue parent 内容</summary>
internal sealed class IssueParentContentResponse {
    /// <summary>parent</summary>
    [JsonPropertyName("parent")]
    public IssueParentRefResponse? Parent { get; init; }
}
/// <summary>Issue parent 包装(含 issue 节点)</summary>
internal sealed class IssueParentWrapperResponse {
    /// <summary>issue 节点</summary>
    [JsonPropertyName("issue")]
    public IssueParentContentResponse? Issue { get; init; }
}
/// <summary>Milestone 项 — GET /repos/{owner}/{repo}/milestones 返回顶层数组</summary>
internal sealed class MilestoneItemResponse {
    /// <summary>Milestone 编号</summary>
    [JsonPropertyName("number")]
    public MilestoneNumber Number { get; init; }
    /// <summary>Milestone 标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>状态(open/closed)</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "";
    /// <summary>描述</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>截止时间</summary>
    [JsonPropertyName("due_on")]
    public string? DueOn { get; init; }
    /// <summary>open issue 数</summary>
    [JsonPropertyName("open_issues")]
    public int OpenIssues { get; init; }
    /// <summary>closed issue 数</summary>
    [JsonPropertyName("closed_issues")]
    public int ClosedIssues { get; init; }
}
