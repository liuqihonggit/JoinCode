namespace JoinCode.Gui.WebHost;

/// <summary>会话列表条目（引擎会话投影成 DSH 形状）</summary>
internal sealed class DshSessionListItem {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>更新时间（毫秒时间戳）</summary>
    public long UpdatedAt { get; set; }
    /// <summary>代理可用</summary>
    public bool AgentAvailable { get; set; }
    /// <summary>运行中</summary>
    public bool Running { get; set; }
    /// <summary>空白会话</summary>
    public bool Blank { get; set; }
    /// <summary>工作目录（缺失时为空串 — 该字段在协议里是可选字符串，不能为 null）</summary>
    public string Cwd { get; set; } = "";
    /// <summary>会话投影（前端据此取标题/模型选择；必须整体存在，缺失会让前端停在加载态）</summary>
    public DshSessionProjections Projections { get; set; } = new();
}
