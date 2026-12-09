namespace JoinCode.Gui.WebHost;

/// <summary>会话投影键值（前端认得的键；未知键原样透传）</summary>
internal sealed class DshSessionProjectionValues {
    /// <summary>会话标题（null = 未命名，前端显示「未命名会话」）</summary>
    public string? Title { get; set; }
    /// <summary>代理预设</summary>
    public string? AgentPreset { get; set; }
    /// <summary>模型选择投影（缺失会让「模型选择」停在加载态）</summary>
    public DshSessionModelSelectionProjection? ModelSelection { get; set; }
    /// <summary>会话列表元数据</summary>
    public DshSessionListMetadata? SessionListMetadata { get; set; }
    /// <summary>子代理实例目录（undefined 会让前端子代理面板永久 loading，必须输出数组；TASK058 B8）</summary>
    public List<DshSubagentCatalogEntry> SubagentCatalog { get; set; } = [];
    /// <summary>计划模式投影（前端 composer 计划 chip 读此值；TASK066 C6）</summary>
    public DshSessionPlanProjection Plan { get; set; } = new();
    /// <summary>权限选择投影（前端 composer 权限选择器读此值；TASK066 C6）</summary>
    public DshSessionPermissionProjection Permissions { get; set; } = new();
    /// <summary>目标投影（前端 GoalDock 读 <c>projection.goal</c>；无目标时面值必须是 JSON null；TASK066 C7）</summary>
    public DshSessionGoalProjection? Goal { get; set; }
}
