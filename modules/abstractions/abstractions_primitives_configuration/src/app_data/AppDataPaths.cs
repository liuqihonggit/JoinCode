namespace JoinCode.Abstractions.Configuration.AppData;

public sealed record AppDataPaths(
    string AppDataFolder,
    AppDataFolders Folders,
    AppDataFiles Files) {
    /// <summary>
    /// 默认实例 — 从环境变量解析，等价于原 AppDataConstants 的默认行为
    /// </summary>
    public static AppDataPaths Default { get; } = FromEnvironment();

    /// <summary>
    /// 从环境变量解析所有路径
    /// </summary>
    public static AppDataPaths FromEnvironment() {
        return new AppDataPaths(
            AppDataFolder: ResolveEnv(JccEnvVar.AppDataFolder, ".jcc"),
            Folders: new AppDataFolders {
                RulesFolderName = ResolveEnv(JccEnvVar.RulesFolderName, "rules"),
                TeamsFolderName = ResolveEnv(JccEnvVar.TeamsFolderName, "teams"),
                TasksFolderName = ResolveEnv(JccEnvVar.TasksFolderName, "tasks"),
                WorktreesFolderName = ResolveEnv(JccEnvVar.WorktreesFolderName, "worktrees"),
                AgentsFolderName = ResolveEnv(JccEnvVar.AgentsFolderName, "agents"),
                SessionsFolderName = ResolveEnv(JccEnvVar.SessionsFolderName, "sessions"),
                CommandsFolderName = ResolveEnv(JccEnvVar.CommandsFolderName, "commands"),
                MailboxFolderName = ResolveEnv(JccEnvVar.MailboxFolderName, "mailbox"),
                FileHistoryFolderName = ResolveEnv(JccEnvVar.FileHistoryFolderName, "file-history"),
                PlansFolderName = ResolveEnv(JccEnvVar.PlansFolderName, "plans"),
                ToolResultsFolderName = ResolveEnv(JccEnvVar.ToolResultsFolderName, "tool-results"),
                McpFolderName = ResolveEnv(JccEnvVar.McpFolderName, "mcp"),
            },
            Files: new AppDataFiles {
                AuthFileName = ResolveEnv(JccEnvVar.AuthFileName, "auth.yml"),
                SettingsFileName = ResolveEnv(JccEnvVar.SettingsFileName, "settings.yml"),
                GlobalConfigFileName = ResolveEnv(JccEnvVar.GlobalConfigFileName, "global.yml"),
                ProjectRulesFileName = ResolveEnv(JccEnvVar.ProjectRulesFileName, "project_rules.md"),
                ScheduledTasksFileName = ResolveEnv(JccEnvVar.ScheduledTasksFileName, "scheduled_tasks.json"),
                TrustedFoldersFileName = ResolveEnv(JccEnvVar.TrustedFoldersFileName, "trusted_folders.json"),
                SessionMetaFileName = ResolveEnv(JccEnvVar.SessionMetaFileName, "session.meta.json"),
                McpConnectionsFileName = ResolveEnv(JccEnvVar.McpConnectionsFileName, "connections.yml"),
                McpAuthFileName = ResolveEnv(JccEnvVar.McpAuthFileName, "auth.yml"),
            }
        );
    }

    /// <summary>
    /// 创建测试用的自定义实例
    /// </summary>
    public static AppDataPaths CreateForTest(
        string? appDataFolder = null,
        string? settingsFileName = null,
        string? authFileName = null) {
        var defaults = Default;
        return defaults with {
            AppDataFolder = appDataFolder ?? defaults.AppDataFolder,
            Files = defaults.Files with {
                SettingsFileName = settingsFileName ?? defaults.Files.SettingsFileName,
                AuthFileName = authFileName ?? defaults.Files.AuthFileName,
            },
        };
    }

    /// <summary>
    /// 获取 .jcc 目录的完整路径 — 统一使用 UserProfile（~/.jcc/）
    /// </summary>
    public string JccDirectory {
        get {
            if (Path.IsPathRooted(AppDataFolder))
                return AppDataFolder;

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                AppDataFolder);
        }
    }

    /// <summary>
    /// 获取 auth.json 的完整路径
    /// </summary>
    public string AuthFilePath => Path.Combine(JccDirectory, Files.AuthFileName);

    /// <summary>
    /// 获取 settings.json 的完整路径
    /// </summary>
    public string SettingsFilePath => Path.Combine(JccDirectory, Files.SettingsFileName);

    /// <summary>获取全局配置文件的完整路径。</summary>
    public string GlobalConfigFilePath => Path.Combine(JccDirectory, Files.GlobalConfigFileName);

    /// <summary>获取信任目录记录文件的完整路径。</summary>
    public string TrustedFoldersFilePath => Path.Combine(JccDirectory, Files.TrustedFoldersFileName);

    /// <summary>
    /// 用户级配置迁移版本标记: <c>~/.jcc/config-migrations.yml</c>
    /// — 记录已应用到第几版，迁移只在版本落后时跑一次（见 <c>ConfigMigrationRunner</c>）。
    /// </summary>
    public string ConfigMigrationsFilePath => Path.Combine(JccDirectory, "config-migrations.yml");

    /// <summary>
    /// 获取 tokens 目录的完整路径
    /// </summary>
    public string TokensDirectory => Path.Combine(JccDirectory, "tokens");

    /// <summary>
    /// 项目级配置目录名（如 .jcc）
    /// <para>不能复用 <see cref="AppDataFolder"/>：它允许被 JCC_APP_DATA_FOLDER 设成绝对路径，
    /// 直接拼到 cwd 下会把项目 .jcc 指到用户数据目录（/memory、worktree 本地设置都会跟着错）。</para>
    /// </summary>
    public string ProjectConfigFolderName => ".jcc";

    /// <summary>
    /// 项目级本地设置文件名 — 由 Files.SettingsFileName 派生（settings.yml → settings.local.yml），
    /// JCC_SETTINGS_FILE_NAME 覆盖时三层路径（用户/项目/本地）文件名与扩展名保持一致派生
    /// </summary>
    public string LocalSettingsFileName
        => $"{Path.GetFileNameWithoutExtension(Files.SettingsFileName)}.local{Path.GetExtension(Files.SettingsFileName)}";

    /// <summary>
    /// 项目级本地设置文件相对路径
    /// </summary>
    public string LocalSettingsRelativePath => $"{ProjectConfigFolderName}/{LocalSettingsFileName}";

    /// <summary>
    /// 项目级配置目录名解析 —— 正常用 <see cref="ProjectConfigFolderName"/>（<c>.jcc</c>）；
    /// 仅当 <see cref="AppDataFolder"/> 是绝对路径（测试隔离）时保持与用户根一致的回退语义。
    /// </summary>
    private string ResolveProjectConfigFolderName()
        => Path.IsPathRooted(AppDataFolder) ? ProjectConfigFolderName : AppDataFolder;

    /// <summary>项目共享设置文件路径：<c>{projectRoot}/.jcc/settings.yml</c>（文件名跟随用户级同源）。</summary>
    /// <param name="projectRoot">项目根目录。</param>
    public string ProjectSettingsPath(string projectRoot)
        => Path.Combine(projectRoot, ResolveProjectConfigFolderName(), Files.SettingsFileName);

    /// <summary>项目本地设置文件路径：<c>{projectRoot}/.jcc/settings.local.yml</c>。</summary>
    /// <param name="projectRoot">项目根目录。</param>
    public string LocalSettingsPath(string projectRoot)
        => Path.Combine(projectRoot, ResolveProjectConfigFolderName(), LocalSettingsFileName);

    /// <summary>用户级自定义命令目录：<c>~/.jcc/commands/</c>。</summary>
    public string CommandsDirectory => Path.Combine(JccDirectory, Folders.CommandsFolderName);

    /// <summary>用户级技能目录：<c>~/.jcc/skills/</c>。</summary>
    public string SkillsDirectory => Path.Combine(JccDirectory, "skills");

    /// <summary>
    /// 项目级 worktree 目录名 — WorktreeFolderName 别名，对齐 WorkflowConstants.Paths.WorktreeFolderName
    /// </summary>
    public string WorktreeFolderName => Folders.WorktreesFolderName;

    // === 用户级路径 (~/.jcc/) — 跨项目共享、用户全局状态 ===

    /// <summary>用户级 cron 定时任务目录: ~/.jcc/cron-tasks/</summary>
    public string CronTasksDirectory => Path.Combine(JccDirectory, "cron-tasks");

    /// <summary>用户级记忆存储目录: ~/.jcc/memdir/</summary>
    public string MemdirDirectory => Path.Combine(JccDirectory, "memdir");

    /// <summary>用户级成本跟踪文件: ~/.jcc/cost-tracking.json</summary>
    public string CostTrackingFilePath => Path.Combine(JccDirectory, "cost-tracking.json");

    /// <summary>用户级成本跟踪目录: ~/.jcc/costs/</summary>
    public string CostsDirectory => Path.Combine(JccDirectory, "costs");

    /// <summary>用户级会话历史目录: ~/.jcc/sessions/</summary>
    public string SessionsDirectory => Path.Combine(JccDirectory, Folders.SessionsFolderName);

    /// <summary>用户级文件编辑历史目录: ~/.jcc/file-history/</summary>
    public string FileHistoryDirectory => Path.Combine(JccDirectory, Folders.FileHistoryFolderName);

    /// <summary>用户级大文本粘贴缓存目录: ~/.jcc/paste-cache/</summary>
    public string PasteCacheDirectory => Path.Combine(JccDirectory, "paste-cache");

    /// <summary>用户级 Shell 快照目录: ~/.jcc/shell-snapshots/</summary>
    public string ShellSnapshotsDirectory => Path.Combine(JccDirectory, "shell-snapshots");

    /// <summary>用户级计划文件目录: ~/.jcc/plans/</summary>
    public string PlansDirectory => Path.Combine(JccDirectory, Folders.PlansFolderName);

    /// <summary>用户级任务存储目录: ~/.jcc/tasks/</summary>
    public string TasksDirectory => Path.Combine(JccDirectory, Folders.TasksFolderName);

    /// <summary>用户级团队配置目录: ~/.jcc/teams/</summary>
    public string TeamsDirectory => Path.Combine(JccDirectory, Folders.TeamsFolderName);

    /// <summary>用户级 MCP 配置目录: ~/.jcc/mcp/</summary>
    public string McpDirectory => Path.Combine(JccDirectory, Folders.McpFolderName);

    /// <summary>用户级工具模板目录: ~/.jcc/tool-templates/</summary>
    public string ToolTemplatesDirectory => Path.Combine(JccDirectory, "tool-templates");

    /// <summary>用户级 Agent 状态目录: ~/.jcc/agents/</summary>
    public string AgentsDirectory => Path.Combine(JccDirectory, Folders.AgentsFolderName);

    /// <summary>用户级源代码克隆目录: ~/.jcc/source/</summary>
    public string SourceDirectory => Path.Combine(JccDirectory, "source");

    /// <summary>用户级关键词配置文件: ~/.jcc/keyword-sections.yml</summary>
    public string KeywordSectionsFilePath => Path.Combine(JccDirectory, "keyword-sections.yml");

    /// <summary>用户级 LSP 服务器配置文件: ~/.jcc/lsp-servers.yml</summary>
    public string LspServersFilePath => Path.Combine(JccDirectory, "lsp-servers.yml");

    /// <summary>用户级输出风格目录: ~/.jcc/output-styles/（B类 outputStyle 键 — 自定义风格 *.md，对齐 TS）</summary>
    public string OutputStylesDirectory => Path.Combine(JccDirectory, "output-styles");

    /// <summary>用户级 DSH 前端设置文件: ~/.jcc/dsh-settings.yml</summary>
    public string DshSettingsFilePath => Path.Combine(JccDirectory, "dsh-settings.yml");
    /// <summary>用户级 GUI 偏好文件: ~/.jcc/gui-preferences.yml</summary>
    public string GuiPreferencesFilePath => Path.Combine(JccDirectory, "gui-preferences.yml");

    /// <summary>用户级引导完成标记文件: ~/.jcc/onboarding_complete.json</summary>
    public string OnboardingCompleteFilePath => Path.Combine(JccDirectory, "onboarding_complete.json");

    /// <summary>用户级 DSH 前端工作区注册表: ~/.jcc/dsh-workspaces.json（ADR 0143）</summary>
    public string DshWorkspacesFilePath => Path.Combine(JccDirectory, "dsh-workspaces.json");

    /// <summary>用户级运行时目录: ~/.jcc/runtime/ — 持久性运行日志、崩溃快照、工具结果溢出等（ADR 0055）</summary>
    public string UserRuntimeDirectory => Path.Combine(JccDirectory, "runtime");

    /// <summary>用户级运行时错误日志: ~/.jcc/runtime/jcc_error.log（ADR 0055）</summary>
    public string UserRuntimeErrorLogPath => Path.Combine(UserRuntimeDirectory, "jcc_error.log");

    /// <summary>用户级运行时 --await 超时日志: ~/.jcc/runtime/jcc_await_timeout.log（ADR 0055）</summary>
    public string UserRuntimeAwaitTimeoutLogPath => Path.Combine(UserRuntimeDirectory, "jcc_await_timeout.log");

    /// <summary>用户级运行时崩溃快照目录: ~/.jcc/runtime/crash-dumps/（ADR 0055）</summary>
    public string UserRuntimeCrashDumpsDirectory => Path.Combine(UserRuntimeDirectory, "crash-dumps");

    /// <summary>用户级运行时工具结果溢出目录: ~/.jcc/runtime/tool-results/（ADR 0055）</summary>
    public string UserRuntimeToolResultsDirectory => Path.Combine(UserRuntimeDirectory, "tool-results");

    /// <summary>用户级运行时 TUI 诊断目录: ~/.jcc/runtime/jcctui_diag/（ADR 0055）</summary>
    public string UserRuntimeJccTuiDiagDirectory => Path.Combine(UserRuntimeDirectory, "jcctui_diag");

    /// <summary>用户级运行时剪贴板回退目录: ~/.jcc/runtime/clipboard/（ADR 0055）</summary>
    public string UserRuntimeClipboardDirectory => Path.Combine(UserRuntimeDirectory, "clipboard");

    /// <summary>用户级运行时宏文件目录: ~/.jcc/runtime/macros/（ADR 0055）</summary>
    public string UserRuntimeMacrosDirectory => Path.Combine(UserRuntimeDirectory, "macros");

    /// <summary>用户级运行时性能埋点日志: ~/.jcc/runtime/perf.log（ADR 0055）</summary>
    public string UserRuntimePerfLogPath => Path.Combine(UserRuntimeDirectory, "perf.log");

    /// <summary>用户级遥测分析目录: ~/.jcc/analytics/ — 遥测事件 JSONL 文件（ADR 0055）</summary>
    public string AnalyticsDirectory => Path.Combine(JccDirectory, "analytics");

    // === 项目级路径 ({cwd}/.jcc/) — 项目隔离、随项目走 ===

    /// <summary>项目级 .jcc 目录: {cwd}/.jcc/</summary>
    // 项目级目录固定 .jcc（ProjectConfigFolderName）：AppDataFolder 允许被 JCC_APP_DATA_FOLDER 设成绝对路径，
    // 拼到 cwd 下会把 workflow-states/plans/worktrees 等项目状态写进用户数据目录（DSG070 根收敛）
    public string ProjectJccDirectory => Path.Combine(Environment.CurrentDirectory, ProjectConfigFolderName);

    /// <summary>项目级工作流状态目录: {cwd}/.jcc/workflow-states/</summary>
    public string WorkflowStatesDirectory => Path.Combine(ProjectJccDirectory, "workflow-states");

    /// <summary>项目级运行时任务目录: {cwd}/.jcc/runtime-tasks/</summary>
    public string RuntimeTasksDirectory => Path.Combine(ProjectJccDirectory, "runtime-tasks");

    /// <summary>项目级目标状态目录: {cwd}/.jcc/goal-state/</summary>
    public string GoalStateDirectory => Path.Combine(ProjectJccDirectory, "goal-state");

    /// <summary>项目级蜂群状态目录: {cwd}/.jcc/swarm-state/</summary>
    public string SwarmStateDirectory => Path.Combine(ProjectJccDirectory, "swarm-state");

    /// <summary>项目级 .env 配置目录: {cwd}/.jcc/.env/</summary>
    public string DotEnvDirectory => Path.Combine(ProjectJccDirectory, ".env");

    /// <summary>项目级更新内容目录: {cwd}/.jcc/UpdateContent/</summary>
    public string UpdateContentDirectory => Path.Combine(ProjectJccDirectory, "UpdateContent");

    /// <summary>项目级转储目录: {cwd}/.jcc/dumps/</summary>
    public string DumpsDirectory => Path.Combine(ProjectJccDirectory, "dumps");

    /// <summary>
    /// GitHub API/日志缓存目录: ~/.jcc/gh_cache/ — 用户级共享，不随 cwd 变化。
    /// <para>缓存的内容全是 GitHub 远端数据（CI 日志、API 响应），与本地项目无关：
    /// 同一份 job 日志在 w1/w2 两个 worktree 里查，项目级目录会各存一份几十 MB 的副本，
    /// 而且换目录就是 100% 未命中（实测同一 job 从 94ms 退化到 18s 重下）。
    /// 键里已含 owner/repo，跨项目共享不会串。</para>
    /// </summary>
    public string GhCacheDirectory => Path.Combine(JccDirectory, "gh_cache");

    /// <summary>项目级反思记忆目录: {cwd}/.jcc/reflexion/</summary>
    public string ReflexionDirectory => Path.Combine(ProjectJccDirectory, "reflexion");

    /// <summary>项目级诊断目录: {cwd}/.jcc/diag/</summary>
    public string DiagDirectory => Path.Combine(ProjectJccDirectory, "diag");

    /// <summary>项目级团队记忆目录: {cwd}/.jcc/memory/</summary>
    public string MemoryDirectory => Path.Combine(ProjectJccDirectory, "memory");

    /// <summary>项目级 TODO 目录: {cwd}/.jcc/todo/</summary>
    public string TodoDirectory => Path.Combine(ProjectJccDirectory, "todo");

    /// <summary>项目级模式目录: {cwd}/.jcc/mode/</summary>
    public string ModeDirectory => Path.Combine(ProjectJccDirectory, "mode");

    /// <summary>项目级权限规则目录: {cwd}/.jcc/permission/</summary>
    public string PermissionDirectory => Path.Combine(ProjectJccDirectory, "permission");

    /// <summary>项目级结构化输出目录: {cwd}/.jcc/structured-output/</summary>
    public string StructuredOutputDirectory => Path.Combine(ProjectJccDirectory, "structured-output");

    /// <summary>项目级代码索引目录: {cwd}/.jcc/code-index/</summary>
    public string CodeIndexDirectory => Path.Combine(ProjectJccDirectory, "code-index");

    /// <summary>项目级 worktree 目录: {cwd}/.jcc/worktrees/</summary>
    public string WorktreesDirectory => Path.Combine(ProjectJccDirectory, Folders.WorktreesFolderName);

    // === exe级路径 (AppContext.BaseDirectory) — 跟 exe 走,exe 升级时同步 ===

    /// <summary>exe级 native DLL 目录: {AppContext.BaseDirectory}/runtime/</summary>
    public string RuntimeDirectory => Path.Combine(AppContext.BaseDirectory, "runtime");

    private static string ResolveEnv(JccEnvVar envVar, string defaultValue) {
        var envValue = Environment.GetEnvironmentVariable(envVar.ToValue());
        return envValue is not null ? envValue : defaultValue;
    }
}
