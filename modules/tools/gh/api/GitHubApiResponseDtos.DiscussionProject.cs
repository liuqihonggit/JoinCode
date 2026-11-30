namespace McpToolDispatch;

/// <summary>GraphQL data 包装</summary>
internal sealed class GraphQLDataResponse<T> {
    /// <summary>data 节点</summary>
    [JsonPropertyName("data")]
    public T? Data { get; init; }
}
/// <summary>GraphQL repository 包装</summary>
internal sealed class GraphQLRepositoryResponse<T> {
    /// <summary>repository 节点</summary>
    [JsonPropertyName("repository")]
    public T? Repository { get; init; }
}
/// <summary>GraphQL nodes 包装</summary>
internal sealed class GraphQLNodesResponse<T> {
    /// <summary>nodes 列表</summary>
    [JsonPropertyName("nodes")]
    public List<T> Nodes { get; init; } = new();
}
/// <summary>Discussion 作者引用(嵌套)</summary>
internal sealed class DiscussionAuthorRefResponse {
    /// <summary>登录名</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = "";
}
/// <summary>Discussion 分类引用(嵌套)</summary>
internal sealed class DiscussionCategoryRefResponse {
    /// <summary>分类名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
/// <summary>Discussion 列表项</summary>
internal sealed class DiscussionListItemResponse {
    /// <summary>编号</summary>
    [JsonPropertyName("number")]
    public DiscussionNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>作者</summary>
    [JsonPropertyName("author")]
    public DiscussionAuthorRefResponse? Author { get; init; }
    /// <summary>分类</summary>
    [JsonPropertyName("category")]
    public DiscussionCategoryRefResponse? Category { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("createdAt")]
    public string? CreatedAt { get; init; }
}
/// <summary>Discussion 详情</summary>
internal sealed class DiscussionDetailResponse {
    /// <summary>编号</summary>
    [JsonPropertyName("number")]
    public DiscussionNumber Number { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>正文</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }
    /// <summary>作者</summary>
    [JsonPropertyName("author")]
    public DiscussionAuthorRefResponse? Author { get; init; }
    /// <summary>分类</summary>
    [JsonPropertyName("category")]
    public DiscussionCategoryRefResponse? Category { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("createdAt")]
    public string? CreatedAt { get; init; }
    /// <summary>URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }
}
/// <summary>Discussion discussions 包装(含 nodes)</summary>
internal sealed class DiscussionListWrapperResponse {
    /// <summary>discussions 节点</summary>
    [JsonPropertyName("discussions")]
    public GraphQLNodesResponse<DiscussionListItemResponse> Discussions { get; init; } = new();
}
/// <summary>Discussion 分类项(含 id)</summary>
internal sealed class DiscussionCategoryItemResponse {
    /// <summary>node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    /// <summary>分类名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
/// <summary>Discussion 分类列表包装</summary>
internal sealed class DiscussionCategoryListWrapperResponse {
    /// <summary>discussionCategories 节点</summary>
    [JsonPropertyName("discussionCategories")]
    public GraphQLNodesResponse<DiscussionCategoryItemResponse> DiscussionCategories { get; init; } = new();
}
/// <summary>GraphQL node id 响应(通用,只有 id 字段)</summary>
internal sealed class GraphQLNodeIdResponse {
    /// <summary>node ID</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
}
/// <summary>Discussion 单个包装(含 discussion 节点,只有 id)</summary>
internal sealed class DiscussionSingleWrapperResponse {
    /// <summary>discussion 节点</summary>
    [JsonPropertyName("discussion")]
    public GraphQLNodeIdResponse? Discussion { get; init; }
}
/// <summary>Discussion 详情包装(含完整 discussion 节点)</summary>
internal sealed class DiscussionViewWrapperResponse {
    /// <summary>discussion 节点</summary>
    [JsonPropertyName("discussion")]
    public DiscussionDetailResponse? Discussion { get; init; }
}
/// <summary>GraphQL viewer 包装(通用)</summary>
internal sealed class GraphQLViewerResponse<T> {
    /// <summary>viewer 节点</summary>
    [JsonPropertyName("viewer")]
    public T? Viewer { get; init; }
}
/// <summary>GraphQL organization 包装(通用)</summary>
internal sealed class GraphQLOrganizationResponse<T> {
    /// <summary>organization 节点</summary>
    [JsonPropertyName("organization")]
    public T? Organization { get; init; }
}
/// <summary>GraphQL node 包装(用于 FindProjectItemId)</summary>
internal sealed class GraphQLNodeWrapperResponse<T> {
    /// <summary>node 节点</summary>
    [JsonPropertyName("node")]
    public T? Node { get; init; }
}
