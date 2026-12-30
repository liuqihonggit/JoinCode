namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>Map 节点结构化摘要（DSG084）— 五段固定字段，任一段可为空串但节点必须非空。</summary>
public sealed class ContextMapSummary {
    /// <summary>摘要。</summary>
    public string Brief { get; set; } = string.Empty;
    /// <summary>关键事实。</summary>
    public string KeyFacts { get; set; } = string.Empty;
    /// <summary>文件与命令。</summary>
    public string FilesAndCommands { get; set; } = string.Empty;
    /// <summary>错误与修复。</summary>
    public string ErrorsAndFixes { get; set; } = string.Empty;
    /// <summary>未决问题。</summary>
    public string OpenQuestions { get; set; } = string.Empty;
}

/// <summary>Map 节点的原始消息记录（保留角色与工具调用元数据，DSG084）。</summary>
public sealed class ContextMapMessageRecord {
    /// <summary>角色（user/assistant/tool/system）。</summary>
    public string Role { get; set; } = string.Empty;
    /// <summary>内容原文。</summary>
    public string Content { get; set; } = string.Empty;
    /// <summary>工具名（tool 消息或工具调用元数据，可空）。</summary>
    public string ToolName { get; set; } = string.Empty;
    /// <summary>工具参数/调用元数据（可空）。</summary>
    public string ToolArguments { get; set; } = string.Empty;
}

/// <summary>Map 节点（root 或 chunk，DSG084）。</summary>
public sealed class ContextMapNode {
    /// <summary>节点标识（map-...）。</summary>
    public ContextNodeId NodeId { get; set; } = ContextNodeId.Empty;
    /// <summary>所属会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>父节点标识（root 为空）。</summary>
    public ContextNodeId ParentId { get; set; } = ContextNodeId.Empty;
    /// <summary>节点类型（root/map）。</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>原始消息起始索引（含）。</summary>
    public int RangeStart { get; set; }
    /// <summary>原始消息结束索引（不含）。</summary>
    public int RangeEnd { get; set; }
    /// <summary>节点估算 token 数。</summary>
    public int TokenCount { get; set; }
    /// <summary>节点创建时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
    /// <summary>节点结构化摘要；root 节点为 8 字段交接文档原文。</summary>
    public ContextMapSummary Summary { get; set; } = new();
    /// <summary>子节点 id 列表（DSG084 下钻入口）。</summary>
    public List<ContextNodeId> ChildIds { get; set; } = [];
    /// <summary>原始消息列表（chunk 节点保留原文，root 为空）。</summary>
    public List<ContextMapMessageRecord> Messages { get; set; } = [];
}

/// <summary>会话 map 索引中的节点条目（DSG084）。</summary>
public sealed class ContextMapNodeEntry {
    /// <summary>节点标识。</summary>
    public ContextNodeId NodeId { get; set; } = ContextNodeId.Empty;
    /// <summary>父节点标识。</summary>
    public ContextNodeId ParentId { get; set; } = ContextNodeId.Empty;
    /// <summary>原始消息起始索引（含）。</summary>
    public int RangeStart { get; set; }
    /// <summary>原始消息结束索引（不含）。</summary>
    public int RangeEnd { get; set; }
    /// <summary>摘要预览。</summary>
    public string SummaryPreview { get; set; } = string.Empty;
    /// <summary>子节点 id 列表。</summary>
    public List<ContextNodeId> ChildIds { get; set; } = [];
    /// <summary>节点创建时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
}

/// <summary>会话 map 索引（{appdata}/notebook/{sessionId}/index.json，DSG084）。</summary>
public sealed class ContextMapSessionIndex {
    /// <summary>索引 schema 版本。</summary>
    public int SchemaVersion { get; set; } = 1;
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>创建时间（UTC ISO-8601）。</summary>
    public string CreatedAt { get; set; } = string.Empty;
    /// <summary>最近更新时间（UTC ISO-8601）。</summary>
    public string UpdatedAt { get; set; } = string.Empty;
    /// <summary>根节点标识。</summary>
    public RootMapId RootMapId { get; set; } = RootMapId.Empty;
    /// <summary>归档的原始消息数。</summary>
    public int ArchivedCount { get; set; }
    /// <summary>节点条目（root 在前，chunk 在后）。</summary>
    public List<ContextMapNodeEntry> Nodes { get; set; } = [];
}

/// <summary>全局会话索引条目（上次会话入口，DSG084）。</summary>
public sealed class ContextMapSessionEntry {
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>会话标题（缺省为会话标识）。</summary>
    public string Title { get; set; } = string.Empty;
    /// <summary>最近活跃时间（UTC ISO-8601）。</summary>
    public string LastActiveAt { get; set; } = string.Empty;
    /// <summary>根节点标识。</summary>
    public RootMapId RootMapId { get; set; } = RootMapId.Empty;
}

/// <summary>全局会话索引（{appdata}/notebook/index.json，DSG084）。</summary>
public sealed class ContextMapGlobalIndex {
    /// <summary>索引 schema 版本。</summary>
    public int SchemaVersion { get; set; } = 1;
    /// <summary>会话入口列表（按最近活跃倒序）。</summary>
    public List<ContextMapSessionEntry> Sessions { get; set; } = [];
}

/// <summary>
/// 上下文 map 索引存储（DSG084）— 以真实 SessionId 落盘，修复档案硬编码 default 桶；
/// 同时维护全局会话索引供「上次会话」入口。
/// </summary>
public interface IContextMapIndexStore {
    /// <summary>保存一次 map 折叠的会话索引与全部节点（先写节点再写索引）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="root">根节点。</param>
    /// <param name="nodes">chunk 节点列表。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>保存任务。</returns>
    Task SaveSessionIndexAsync(
        SessionId sessionId,
        ContextMapNode root,
        IReadOnlyList<ContextMapNode> nodes,
        CancellationToken cancellationToken = default);

    /// <summary>读取会话 map 索引；不存在返回 null。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>会话索引或 null。</returns>
    Task<ContextMapSessionIndex?> GetSessionIndexAsync(SessionId sessionId, CancellationToken cancellationToken = default);

    /// <summary>读取指定节点；不存在返回 null。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="nodeId">节点标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>节点或 null。</returns>
    Task<ContextMapNode?> GetNodeAsync(SessionId sessionId, ContextNodeId nodeId, CancellationToken cancellationToken = default);

    /// <summary>列出全局会话索引（最近活跃倒序）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>会话条目列表。</returns>
    Task<IReadOnlyList<ContextMapSessionEntry>> ListSessionsAsync(CancellationToken cancellationToken = default);

    /// <summary>按摘要/消息内容关键词检索会话内节点（最多 limit 条）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="query">关键词。</param>
    /// <param name="limit">最多返回条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>命中的节点条目列表。</returns>
    Task<IReadOnlyList<ContextMapNodeEntry>> SearchAsync(
        SessionId sessionId,
        string query,
        int limit,
        CancellationToken cancellationToken = default);
}
