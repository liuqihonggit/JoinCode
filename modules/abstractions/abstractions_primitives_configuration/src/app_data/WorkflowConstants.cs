namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>
/// 工作流配置常量 - 集中管理所有默认配置值
/// </summary>
public static class WorkflowConstants {
    /// <summary>
    /// 超时相关常量（秒）
    /// </summary>
    public static class Timeouts {
        public static readonly int DefaultTimeoutSeconds = FeatureFlagCatalog.GetInt("WorkflowConstants.Timeouts.DefaultTimeoutSeconds"); // yaml默认 30
        public static readonly int AgentTimeoutSeconds = FeatureFlagCatalog.GetInt("WorkflowConstants.Timeouts.AgentTimeoutSeconds"); // yaml默认 300
        public static readonly int CodeExecutionTimeoutSeconds = FeatureFlagCatalog.GetInt("WorkflowConstants.Timeouts.CodeExecutionTimeoutSeconds"); // yaml默认 10
        public static readonly int ToolDefaultTimeoutSeconds = FeatureFlagCatalog.GetInt("WorkflowConstants.Timeouts.ToolDefaultTimeoutSeconds"); // yaml默认 30
    }

    /// <summary>
    /// 重试相关常量
    /// </summary>
    public static class Retry {
        public static readonly int DefaultRetryDelayMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Retry.DefaultRetryDelayMs"); // yaml默认 1000
        public static readonly int MaxDelayMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Retry.MaxDelayMs"); // yaml默认 30000
        public static readonly int MaxReconnectAttempts = FeatureFlagCatalog.GetInt("WorkflowConstants.Retry.MaxReconnectAttempts"); // yaml默认 10
    }

    /// <summary>
    /// 代码执行限制常量
    /// </summary>
    public static class CodeExecution {
        public static readonly int MaxMemoryMB = FeatureFlagCatalog.GetInt("WorkflowConstants.CodeExecution.MaxMemoryMB"); // yaml默认 100
        public static readonly int MaxProcesses = FeatureFlagCatalog.GetInt("WorkflowConstants.CodeExecution.MaxProcesses"); // yaml默认 100
        public static readonly int MaxOpenFiles = FeatureFlagCatalog.GetInt("WorkflowConstants.CodeExecution.MaxOpenFiles"); // yaml默认 100
    }

    /// <summary>
    /// Bridge 客户端常量
    /// </summary>
    public static class Bridge {
        public static readonly int DefaultPollingIntervalMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.DefaultPollingIntervalMs"); // yaml默认 100
        public static readonly int DefaultErrorRetryDelayMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.DefaultErrorRetryDelayMs"); // yaml默认 1000
        public static readonly int DefaultHeartbeatIntervalMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.DefaultHeartbeatIntervalMs"); // yaml默认 30000
        public static readonly int DefaultMessageDeduplicationCapacity = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.DefaultMessageDeduplicationCapacity"); // yaml默认 1000
        public static readonly int ReconnectDelayMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.ReconnectDelayMs"); // yaml默认 1000
        public static readonly int MaxReconnectDelayMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.MaxReconnectDelayMs"); // yaml默认 30000
        public static readonly int DefaultQRTokenTtlMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Bridge.DefaultQRTokenTtlMs"); // yaml默认 300000
    }

    /// <summary>
    /// 缓存相关常量
    /// </summary>
    public static class Cache {
        public static readonly int MaxCacheItems = FeatureFlagCatalog.GetInt("WorkflowConstants.Cache.MaxCacheItems"); // yaml默认 1000
        public static readonly int ContextCacheExpirationMinutes = FeatureFlagCatalog.GetInt("WorkflowConstants.Cache.ContextCacheExpirationMinutes"); // yaml默认 30
        public static readonly int ToolInfoCacheExpirationMinutes = FeatureFlagCatalog.GetInt("WorkflowConstants.Cache.ToolInfoCacheExpirationMinutes"); // yaml默认 30
    }

    /// <summary>
    /// Worktree 相关常量
    /// </summary>
    public static class Worktree {
        public static readonly int StaleTimeoutDays = FeatureFlagCatalog.GetInt("WorkflowConstants.Worktree.StaleTimeoutDays"); // yaml默认 30
        /// <summary>获取默认 worktree 目录路径。</summary>
        public static string DefaultWorktreesDirectory => AppDataConstants.AppDataFolder + "/" + AppDataConstants.WorktreesFolderName;
    }

    /// <summary>
    /// 工具执行相关常量
    /// </summary>
    public static class ToolExecution {
        public static readonly int DefaultTimeoutMs = FeatureFlagCatalog.GetInt("WorkflowConstants.ToolExecution.DefaultTimeoutMs"); // yaml默认 30000
        public static readonly int MaxOutputLength = FeatureFlagCatalog.GetInt("WorkflowConstants.ToolExecution.MaxOutputLength"); // yaml默认 10000
        public static readonly int PowerShellDefaultTimeoutMs = FeatureFlagCatalog.GetInt("WorkflowConstants.ToolExecution.PowerShellDefaultTimeoutMs"); // yaml默认 300000
    }

    /// <summary>
    /// 调度相关常量
    /// </summary>
    public static class Scheduling {
        public static readonly int CronCheckIntervalMs = FeatureFlagCatalog.GetInt("WorkflowConstants.Scheduling.CronCheckIntervalMs"); // yaml默认 1000
        public static readonly int OneShotMinuteMod = FeatureFlagCatalog.GetInt("WorkflowConstants.Scheduling.OneShotMinuteMod"); // yaml默认 30
    }

    /// <summary>
    /// 上下文压缩常量
    /// </summary>
    public static class ContextCompression {
        public static readonly int DefaultTokenThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.ContextCompression.DefaultTokenThreshold"); // yaml默认 10000
        public static readonly int MaxReferenceEntries = FeatureFlagCatalog.GetInt("WorkflowConstants.ContextCompression.MaxReferenceEntries"); // yaml默认 100
        public static readonly int MinCompressionThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.ContextCompression.MinCompressionThreshold"); // yaml默认 100
        public static readonly int MaxHistorySize = FeatureFlagCatalog.GetInt("WorkflowConstants.ContextCompression.MaxHistorySize"); // yaml默认 100
        public static readonly int LineCountThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.ContextCompression.LineCountThreshold"); // yaml默认 30
    }

    /// <summary>
    /// 分析服务常量
    /// </summary>
    public static class Analytics {
        public static readonly int DefaultEventHistoryLimit = FeatureFlagCatalog.GetInt("WorkflowConstants.Analytics.DefaultEventHistoryLimit"); // yaml默认 100
        public static readonly int MaxEvents = FeatureFlagCatalog.GetInt("WorkflowConstants.Analytics.MaxEvents"); // yaml默认 10000
    }

    /// <summary>
    /// 预算相关常量
    /// </summary>
    public static class Budget {
        public static readonly decimal DefaultMonthlyLimit = FeatureFlagCatalog.GetDecimal("WorkflowConstants.Budget.DefaultMonthlyLimit"); // yaml默认 100.0m
        public static readonly decimal DefaultTotalLimit = FeatureFlagCatalog.GetDecimal("WorkflowConstants.Budget.DefaultTotalLimit"); // yaml默认 1000.0m
    }

    /// <summary>
    /// Dream 任务常量
    /// </summary>
    public static class Dream {
        public static readonly int MaxTurns = FeatureFlagCatalog.GetInt("WorkflowConstants.Dream.MaxTurns"); // yaml默认 30
    }

    /// <summary>
    /// 路径和文件名常量
    /// </summary>
    public static class Paths {
        public const string DefaultStateFilePath = "workflow_state.json";
        public const string DefaultWebSocketEndpoint = "ws://localhost:3456/bridge";
        public const string DefaultSseEndpoint = "http://localhost:3456/sse";
        public const string LocalHost = "localhost";

        /// <summary>
        /// 获取 .jcc 目录的完整路径 — 委托到 AppDataConstants.Paths,消除重复定义
        /// </summary>
        public static string JccDirectory => AppDataConstants.Paths.JccDirectory;

        /// <summary>
        /// 获取 auth.json 的完整路径
        /// </summary>
        public static string AuthFilePath => AppDataConstants.Paths.AuthFilePath;

        /// <summary>
        /// 获取 tokens 目录的完整路径
        /// </summary>
        public static string TokensDirectory => AppDataConstants.Paths.TokensDirectory;

        /// <summary>
        /// 获取 sessions 目录的完整路径 — 存储 /resume 和 --resume/--continue 恢复的会话文件
        /// </summary>
        public static string SessionsDirectory => AppDataConstants.Paths.SessionsDirectory;

        /// <summary>
        /// 项目级配置目录名（如 .jcc）
        /// </summary>
        public static string ProjectConfigFolderName => AppDataConstants.Paths.ProjectConfigFolderName;

        /// <summary>
        /// 项目级 worktree 目录名
        /// </summary>
        public const string WorktreeFolderName = "worktrees";

        /// <summary>
        /// 项目级本地设置文件相对路径
        /// </summary>
        public static string LocalSettingsRelativePath => AppDataConstants.Paths.LocalSettingsRelativePath;

        /// <summary>
        /// 获取项目级 worktree 目录的完整路径
        /// </summary>
        public static string GetProjectWorktreesDir(string gitRoot) => Path.Combine(gitRoot, ProjectConfigFolderName, WorktreeFolderName);

        /// <summary>
        /// 获取项目级 worktree 的完整路径
        /// </summary>
        public static string GetProjectWorktreePath(string gitRoot, AgentId agentId) {
            var safeId = agentId.Value.Replace("/", "+").Replace("\\", "+");
            return Path.Combine(GetProjectWorktreesDir(gitRoot), safeId);
        }
    }

    /// <summary>
    /// 限制和阈值常量
    /// </summary>
    public static class Limits {
        public static readonly int CodeLengthMax = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.CodeLengthMax"); // yaml默认 10000
        public static readonly int OutputTruncateLength = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.OutputTruncateLength"); // yaml默认 500
        public static readonly int JsonTruncateLength = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.JsonTruncateLength"); // yaml默认 2000
        public static readonly int PreviewTextShortLength = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.PreviewTextShortLength"); // yaml默认 100
        public static readonly int PreviewTextMediumLength = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.PreviewTextMediumLength"); // yaml默认 150
        public static readonly int CodeBlockCollapseThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.CodeBlockCollapseThreshold"); // yaml默认 500
        public static readonly int LineLengthMax = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.LineLengthMax"); // yaml默认 120
        public static readonly int ExecutionHistoryMax = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.ExecutionHistoryMax"); // yaml默认 100
        public static readonly int BufferSizeBytes = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.BufferSizeBytes"); // yaml默认 8192
        public static readonly int DefaultSearchResultLimit = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.DefaultSearchResultLimit"); // yaml默认 100
        public static readonly int DefaultGrepResultLimit = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.DefaultGrepResultLimit"); // yaml默认 250

        /// <summary>
        /// 搜索操作超时时间（秒），对齐 TS ripgrep 20s 超时
        /// </summary>
        public static readonly int SearchTimeoutSeconds = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.SearchTimeoutSeconds"); // yaml默认 20

        /// <summary>
        /// Grep 搜索结果最大字符数，对齐 TS GrepTool maxResultSizeChars = 20000
        /// </summary>
        public static readonly int GrepMaxResultSizeChars = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.GrepMaxResultSizeChars"); // yaml默认 20000

        /// <summary>
        /// Glob 搜索结果最大字符数，对齐 TS GlobTool maxResultSizeChars = 100000
        /// </summary>
        public static readonly int GlobMaxResultSizeChars = FeatureFlagCatalog.GetInt("WorkflowConstants.Limits.GlobMaxResultSizeChars"); // yaml默认 100000
    }

    /// <summary>
    /// 文件扩展名常量
    /// </summary>
    public static class FileExtensions {
        public const string AppSettings = "appsettings.json";
        public const string WebConfig = "web.config";
        public const string Env = ".env";
        public const string CSharp = ".cs";
        public const string Markdown = ".md";
        public const string Json = ".json";
    }

    /// <summary>
    /// 折叠分类器常量
    /// </summary>
    public static class Collapse {
        public static readonly int ShortTextThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.Collapse.ShortTextThreshold"); // yaml默认 200
        public static readonly int LongTextThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.Collapse.LongTextThreshold"); // yaml默认 2000
        public static readonly int ListItemThreshold = FeatureFlagCatalog.GetInt("WorkflowConstants.Collapse.ListItemThreshold"); // yaml默认 10
    }
}