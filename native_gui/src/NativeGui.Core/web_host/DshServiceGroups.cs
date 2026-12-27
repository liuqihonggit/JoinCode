namespace JoinCode.Gui.WebHost;

/// <summary>工作区服务组 — 工作区/设置/日志/会话/变更/文件/附件/引用。</summary>
internal sealed class DshWorkspaceServiceGroup {
    /// <summary>Workspaces 服务实例。</summary>
    public required DshWorkspaceStore Workspaces { get; init; }
    /// <summary>Settings 服务实例。</summary>
    public required DshSettingsStore Settings { get; init; }
    /// <summary>Journal 服务实例。</summary>
    public required DshSessionJournal Journal { get; init; }
    /// <summary>Sessions 服务实例。</summary>
    public required DshSessionStore Sessions { get; init; }
    /// <summary>Changes 服务实例。</summary>
    public required DshWorkspaceChangesStore Changes { get; init; }
    /// <summary>WorkspaceFiles 服务实例。</summary>
    public required DshWorkspaceFilesService WorkspaceFiles { get; init; }
    /// <summary>Attachments 服务实例。</summary>
    public required DshAttachmentStore Attachments { get; init; }
    /// <summary>FileReferences 服务实例。</summary>
    public required DshFileReferenceService FileReferences { get; init; }
}

/// <summary>模型服务组 — 模型目录/供应商设置/凭据/发现。</summary>
internal sealed class DshModelServiceGroup {
    /// <summary>Models 服务实例。</summary>
    public required DshModelCatalogSource Models { get; init; }
    /// <summary>Providers 服务实例。</summary>
    public required DshProviderSettingsStore Providers { get; init; }
    /// <summary>Credentials 服务实例。</summary>
    public required DshCredentialStore Credentials { get; init; }
    /// <summary>Discovery 服务实例。</summary>
    public required DshModelDiscoveryService Discovery { get; init; }
    /// <summary>登录引导目录服务实例。</summary>
    public required DshLoginGuideCatalog LoginGuide { get; init; }
}

/// <summary>交互服务组 — 审批/提问/待确认/反馈/目标。</summary>
internal sealed class DshInteractionServiceGroup {
    /// <summary>Approvals 服务实例。</summary>
    public required DshApprovalBroker Approvals { get; init; }
    /// <summary>Questions 服务实例。</summary>
    public required DshUserQuestionBroker Questions { get; init; }
    /// <summary>PendingConfirmations 服务实例。</summary>
    public required DshPendingConfirmationBroker PendingConfirmations { get; init; }
    /// <summary>Feedback 服务实例。</summary>
    public required DshMessageFeedbackStore Feedback { get; init; }
    /// <summary>Goals 服务实例。</summary>
    public required DshGoalStore Goals { get; init; }
}

/// <summary>执行服务组 — 后台任务/终端/目录浏览/控制流。</summary>
internal sealed class DshExecutionServiceGroup {
    /// <summary>Jobs 服务实例。</summary>
    public required DshJobService Jobs { get; init; }
    /// <summary>Terminals 服务实例。</summary>
    public required DshTerminalService Terminals { get; init; }
    /// <summary>DirectoryBrowser 服务实例。</summary>
    public required DshDirectoryBrowser DirectoryBrowser { get; init; }
    /// <summary>Control 服务实例。</summary>
    public required DshSessionControlHub Control { get; init; }
}

/// <summary>流服务组 — 会话实时推送。</summary>
internal sealed class DshStreamServiceGroup {
    /// <summary>Streams 服务实例。</summary>
    public required DshSessionStreamHub Streams { get; init; }
}
