namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>
/// 应用数据路径 — 不可变记录类，替代 AppDataConstants 的可变静态属性
/// 通过工厂方法创建，支持环境变量覆盖和 DI 注入
/// 测试中注入不同实例替代修改全局状态，消除串行化需求
/// </summary>
/// <summary>应用数据目录名集合（用户级/项目级子目录名）。</summary>
public sealed record AppDataFolders {
    public string RulesFolderName { get; init; } = "";
    public string TeamsFolderName { get; init; } = "";
    public string TasksFolderName { get; init; } = "";
    public string WorktreesFolderName { get; init; } = "";
    public string AgentsFolderName { get; init; } = "";
    public string SessionsFolderName { get; init; } = "";
    public string CommandsFolderName { get; init; } = "";
    public string MailboxFolderName { get; init; } = "";
    public string FileHistoryFolderName { get; init; } = "";
    public string PlansFolderName { get; init; } = "";
    public string ToolResultsFolderName { get; init; } = "";
    public string McpFolderName { get; init; } = "";
}
