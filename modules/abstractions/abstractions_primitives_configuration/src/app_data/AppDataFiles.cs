namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>应用数据文件名集合（配置/记录文件名）。</summary>
public sealed record AppDataFiles {
    public string AuthFileName { get; init; } = "";
    public string SettingsFileName { get; init; } = "";
    public string GlobalConfigFileName { get; init; } = "";
    public string ProjectRulesFileName { get; init; } = "";
    public string ScheduledTasksFileName { get; init; } = "";
    public string TrustedFoldersFileName { get; init; } = "";
    public string SessionMetaFileName { get; init; } = "";
    public string McpConnectionsFileName { get; init; } = "";
    public string McpAuthFileName { get; init; } = "";
}
