namespace JoinCode.Abstractions.State;

/// <summary>
/// AppState 与 Document 之间的转换器
/// </summary>
public static class AppStateConverter {
    /// <summary>
    /// 将 AppState 转换为可持久化的 AppStateDocument
    /// </summary>
    /// <param name="state">应用状态</param>
    /// <param name="savedAt">保存时间戳（可选，默认为当前 UTC 时间）</param>
    /// <returns>转换后的文档模型</returns>
    public static AppStateDocument ToDocument(AppState state, DateTime? savedAt = null) {
        ArgumentNullException.ThrowIfNull(state);
        return new AppStateDocument {
            Id = "current",
            Session = ToSessionDocument(state.Session),
            Agents = state.Agents.ToDictionary(
                kvp => kvp.Key,
                kvp => new AgentStateDocument {
                    AgentId = kvp.Value.AgentId,
                    Name = kvp.Value.Name,
                    Role = kvp.Value.Role,
                    Variant = kvp.Value.Variant,
                    Status = kvp.Value.Status,
                    WorkingDirectory = kvp.Value.WorkingDirectory,
                    CurrentTaskId = kvp.Value.CurrentTaskId,
                    Metadata = kvp.Value.Metadata.ToDictionary(m => m.Key, m => m.Value),
                    LastActivityAt = kvp.Value.LastActivityAt
                }),
            Tasks = state.Tasks.ToDictionary(
                kvp => kvp.Key,
                kvp => new TaskStateDocument {
                    TaskId = kvp.Value.TaskId,
                    Name = kvp.Value.Name,
                    Description = kvp.Value.Description,
                    Status = kvp.Value.Status,
                    AgentId = kvp.Value.AgentId,
                    ParentTaskId = kvp.Value.ParentTaskId,
                    SubTaskIds = kvp.Value.SubTaskIds.ToList(),
                    Progress = kvp.Value.Progress,
                    Result = kvp.Value.Result,
                    Error = kvp.Value.Error,
                    CreatedAt = kvp.Value.CreatedAt,
                    StartedAt = kvp.Value.StartedAt,
                    CompletedAt = kvp.Value.CompletedAt,
                    Metadata = kvp.Value.Metadata.ToDictionary(m => m.Key, m => m.Value)
                }),
            Config = ToConfigDocument(state.Config),
            SavedAt = savedAt ?? DateTime.UtcNow,
            Version = 1
        };
    }

    private static SessionStateDocument ToSessionDocument(SessionState session) => new() {
        SessionId = session.SessionId,
        SystemPrompt = session.SystemPrompt,
        MessageList = session.MessageList.Select(m => new ApiMessageDocument {
            Role = m.Role,
            Content = m.Content,
            Timestamp = m.Timestamp,
            Metadata = m.Metadata.ToDictionary(kvp => kvp.Key, kvp => kvp.Value)
        }).ToList(),
        StartedAt = session.StartedAt,
        LastActivityAt = session.LastActivityAt,
        CurrentModel = session.CurrentModel,
        IsPlanMode = session.IsPlanMode,
        CurrentPlan = session.CurrentPlan
    };

    private static ConfigStateDocument ToConfigDocument(ConfigState config) => new() {
        DebugLog = config.DebugLog,
        IsBriefMode = config.IsBriefMode,
        Theme = config.Theme,
        AutoConfirm = config.AutoConfirm,
        MaxTokenBudget = config.MaxTokenBudget,
        UsedTokens = config.UsedTokens,
        Settings = config.Settings.ToDictionary(kvp => kvp.Key, kvp => kvp.Value)
    };

    /// <summary>
    /// 将 AppStateDocument 还原为 AppState
    /// </summary>
    /// <param name="doc">文档模型</param>
    /// <returns>还原后的应用状态</returns>
    public static AppState FromDocument(AppStateDocument doc) {
        ArgumentNullException.ThrowIfNull(doc);
        return new AppState {
            Session = ToSessionState(doc.Session),
            Agents = doc.Agents?.ToImmutableHamT(
                kvp => kvp.Key,
                kvp => new AgentState {
                    AgentId = kvp.Value.AgentId,
                    Name = kvp.Value.Name,
                    Role = kvp.Value.Role,
                    Variant = kvp.Value.Variant,
                    Status = kvp.Value.Status,
                    WorkingDirectory = kvp.Value.WorkingDirectory,
                    CurrentTaskId = kvp.Value.CurrentTaskId,
                    Metadata = kvp.Value.Metadata?.ToImmutableHamT() ?? ImmutableHamT<string, string>.Empty,
                    LastActivityAt = kvp.Value.LastActivityAt
                }) ?? ImmutableHamT<string, AgentState>.Empty,
            Tasks = doc.Tasks?.ToImmutableHamT(
                kvp => kvp.Key,
                kvp => new TaskState {
                    TaskId = kvp.Value.TaskId,
                    Name = kvp.Value.Name,
                    Description = kvp.Value.Description,
                    Status = kvp.Value.Status,
                    AgentId = kvp.Value.AgentId,
                    ParentTaskId = kvp.Value.ParentTaskId,
                    SubTaskIds = kvp.Value.SubTaskIds?.ToImmutableList() ?? ImmutableList<string>.Empty,
                    Progress = kvp.Value.Progress,
                    Result = kvp.Value.Result,
                    Error = kvp.Value.Error,
                    CreatedAt = kvp.Value.CreatedAt,
                    StartedAt = kvp.Value.StartedAt,
                    CompletedAt = kvp.Value.CompletedAt,
                    Metadata = kvp.Value.Metadata?.ToImmutableHamT() ?? ImmutableHamT<string, string>.Empty
                }) ?? ImmutableHamT<string, TaskState>.Empty,
            Config = ToConfigState(doc.Config),
            Ui = new UiState(),
            Mcp = new McpState(),
            Bridge = new BridgeState(),
            Permission = new PermissionState()
        };
    }

    private static SessionState ToSessionState(SessionStateDocument session) => new() {
        SessionId = session.SessionId,
        SystemPrompt = session.SystemPrompt,
        MessageList = session.MessageList
            .Select(m => new ApiMessageState {
                Role = m.Role,
                Content = m.Content,
                Timestamp = m.Timestamp,
                Metadata = m.Metadata?.ToImmutableHamT() ?? ImmutableHamT<string, string>.Empty
            })
            .ToImmutableList(),
        StartedAt = session.StartedAt,
        LastActivityAt = session.LastActivityAt,
        CurrentModel = session.CurrentModel,
        IsPlanMode = session.IsPlanMode,
        CurrentPlan = session.CurrentPlan
    };

    private static ConfigState ToConfigState(ConfigStateDocument config) => new() {
        DebugLog = config.DebugLog,
        IsBriefMode = config.IsBriefMode,
        Theme = config.Theme,
        AutoConfirm = config.AutoConfirm,
        MaxTokenBudget = config.MaxTokenBudget,
        UsedTokens = config.UsedTokens,
        Settings = config.Settings?.ToImmutableHamT() ?? ImmutableHamT<string, string>.Empty
    };
}