namespace Core.Configuration;

/// <summary>
/// 当前运行时配置 — settings.json 的 current 分支
/// 包含 profile 指针（指向 vendor 字典中的键）和所有偏好设置
/// [SettingsMerge] 源码生成器自动生成: 拷贝构造函数、Merge、GetSettingByKey、UpdateSettingByKey
/// </summary>
[SettingsMerge]
public sealed partial class CurrentSettings {
    /// <summary>初始化空的 CurrentSettings 实例</summary>
    public CurrentSettings() { }

    /// <summary>
    /// 当前激活的供应商预设名 — 对应 vendor 字典中的键
    /// 设置后，vendor[profile] 中的 provider/model/endpoint 作为当前连接配置
    /// </summary>
    [JsonPropertyName("profile")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? Profile { get; init; }

    /// <summary>
    /// 推理努力级别: low, medium, high
    /// </summary>
    [JsonPropertyName("effortLevel")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? EffortLevel { get; init; }

    /// <summary>
    /// UI 主题 (dark/light/auto/daltonized/ansi) — 对齐 CLI /theme、ConfigKeys.Theme
    /// </summary>
    [JsonPropertyName("theme")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? Theme { get; init; }

    /// <summary>
    /// 按键绑定模式 (default/vim) — 对齐 ConfigKeys.EditorMode
    /// </summary>
    [JsonPropertyName("editorMode")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? EditorMode { get; init; }

    /// <summary>
    /// 调试日志输出 — 对齐 ConfigKeys.DebugLog
    /// </summary>
    [JsonPropertyName("debuglog")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? DebugLog { get; init; }

    /// <summary>
    /// 自动压缩上下文 — 对齐 ConfigKeys.AutoCompactEnabled
    /// </summary>
    [JsonPropertyName("autoCompactEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? AutoCompactEnabled { get; init; }

    /// <summary>
    /// 用户压缩策略 — claude-code（默认）/ map-reduce / handoff；由 /compaction mode 写入。
    /// </summary>
    [JsonPropertyName("compactionMode")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? CompactionMode { get; init; }

    /// <summary>
    /// 允许模型主动触发压缩 — 由 /compaction model on|off 写入（与策略正交）。
    /// </summary>
    [JsonPropertyName("compactionModelProactive")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? CompactionModelProactive { get; init; }

    /// <summary>
    /// 文件检查点 — 对齐 ConfigKeys.FileCheckpointingEnabled
    /// </summary>
    [JsonPropertyName("fileCheckpointingEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? FileCheckpointingEnabled { get; init; }

    /// <summary>
    /// 显示轮次耗时 — 对齐 ConfigKeys.ShowTurnDuration
    /// </summary>
    [JsonPropertyName("showTurnDuration")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? ShowTurnDuration { get; init; }

    /// <summary>
    /// 权限解释开关 — 对齐 TS permissionExplainerEnabled（缺省视为 true，显式 false 才关）
    /// </summary>
    [JsonPropertyName("permissionExplainerEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? PermissionExplainerEnabled { get; init; }

    /// <summary>
    /// 查询期自动记忆召回 — TASK127（缺省视为 true，显式 false 才关）
    /// </summary>
    [JsonPropertyName("memoryAutoRecallEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? MemoryAutoRecallEnabled { get; init; }

    /// <summary>
    /// 扩展思考 — 对齐 ConfigKeys.AlwaysThinkingEnabled
    /// </summary>
    [JsonPropertyName("alwaysThinkingEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? AlwaysThinkingEnabled { get; init; }

    /// <summary>
    /// 默认 Shell: bash, powershell
    /// </summary>
    [JsonPropertyName("defaultShell")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? DefaultShell { get; init; }

    /// <summary>
    /// 顾问模型 ID — /advisor 设置，空表示关闭顾问审查
    /// </summary>
    [JsonPropertyName("advisorModel")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? AdvisorModel { get; init; }

    /// <summary>
    /// 快速模式（使用更小/更快的模型）
    /// </summary>
    [JsonPropertyName("fastMode")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? FastMode { get; init; }

    /// <summary>
    /// 语言设置（如 "zh-CN"、"en-US"）
    /// </summary>
    [JsonPropertyName("language")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? Language { get; init; }

    /// <summary>
    /// 自动记忆功能
    /// </summary>
    [JsonPropertyName("autoMemoryEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? AutoMemoryEnabled { get; init; }

    /// <summary>
    /// 自动 Dream 功能
    /// </summary>
    [JsonPropertyName("autoDreamEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? AutoDreamEnabled { get; init; }

    /// <summary>
    /// 环境变量注入（替代 .env 文件）— 对齐 TS 版 env 字段
    /// 键: 环境变量名, 值: 环境变量值
    /// </summary>
    [JsonPropertyName("env")]
    [SettingsProperty(SettingsMergeStrategy.DictionaryMerge, DictionaryValueType = "string", SkipKeyAccess = true)]
    public Dictionary<string, string> Env { get; init; } = [];

    /// <summary>
    /// 防丢字符二次确认 — 防止 MTP 加速推理时丢字符/乱入字符导致命令变形 — ADR 0012
    /// </summary>
    [JsonPropertyName("isAntiCharLossConfirm")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? IsAntiCharLossConfirm { get; init; }

    /// <summary>
    /// 窗口震动通知开关 — 子代理调用 shake_window 时是否实际震动窗口 — ADR 0109
    /// </summary>
    [JsonPropertyName("windowShakeEnabled")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public bool? WindowShakeEnabled { get; init; }

    /// <summary>
    /// 权限配置 — 对齐 TS 版 PermissionsSchema
    /// </summary>
    [JsonPropertyName("permissions")]
    [SettingsProperty(SettingsMergeStrategy.RecursiveMerge, CustomMergeMethod = "MergePermissions", SkipKeyAccess = true)]
    public PermissionsSettings? Permissions { get; init; }

    /// <summary>
    /// MCP 服务器配置 — 对齐 TS 版 mcpServers
    /// 键: 服务器名, 值: 服务器配置
    /// </summary>
    [JsonPropertyName("mcpServers")]
    [SettingsProperty(SettingsMergeStrategy.DictionaryMerge, DictionaryValueType = "McpServerSettings", SkipKeyAccess = true)]
    public Dictionary<string, McpServerSettings> McpServers { get; init; } = [];

    /// <summary>
    /// 沙箱配置 — 对齐 TS 版 SandboxSettingsSchema
    /// </summary>
    [JsonPropertyName("sandbox")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public SandboxSettings? Sandbox { get; init; }

    /// <summary>
    /// 插件配置 — 对齐 TS 版 enabledPlugins
    /// 键: 插件名, 值: 插件配置
    /// </summary>
    [JsonPropertyName("enabledPlugins")]
    [SettingsProperty(SettingsMergeStrategy.DictionaryMerge, DictionaryValueType = "PluginSettings", SkipKeyAccess = true)]
    public Dictionary<string, PluginSettings> EnabledPlugins { get; init; } = [];

    /// <summary>
    /// API Key 辅助命令 — 对齐 TS 版 apiKeyHelper
    /// </summary>
    [JsonPropertyName("apiKeyHelper")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? ApiKeyHelper { get; init; }

    /// <summary>
    /// 企业托管请求头辅助命令 — 对齐 Claude Code 2.1.341 managed settings customHeadersHelper；
    /// 仅由 managed-settings 策略快照消费，脚本 stdout 返回 JSON 键值对作为动态 HTTP 请求头。
    /// </summary>
    [JsonPropertyName("customHeadersHelper")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? CustomHeadersHelper { get; init; }

    /// <summary>
    /// 企业托管锁定推理力度 — 对齐 Claude Code 2.1.340 managed settings lockedEffortLevel；
    /// 仅由 managed-settings 策略快照消费，锁定时拒绝 /effort 修改并覆盖持久化/环境覆盖。
    /// </summary>
    [JsonPropertyName("lockedEffortLevel")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? LockedEffortLevel { get; init; }

    /// <summary>
    /// 清理周期（天）— 对齐 TS 版 cleanupPeriodDays
    /// </summary>
    [JsonPropertyName("cleanupPeriodDays")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public int? CleanupPeriodDays { get; init; }

    /// <summary>
    /// 可用模型列表 — 对齐 TS 版 availableModels
    /// </summary>
    [JsonPropertyName("availableModels")]
    [SettingsProperty(SettingsMergeStrategy.ListConcatDistinct, SkipKeyAccess = true)]
    public List<string> AvailableModels { get; init; } = [];

    /// <summary>
    /// Worktree 配置 — 对齐 TS 版 worktree
    /// </summary>
    [JsonPropertyName("worktree")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public WorktreeSettings? Worktree { get; init; }

    /// <summary>
    /// 状态栏配置 — 对齐 TS 版 statusLine
    /// </summary>
    [JsonPropertyName("statusLine")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public StatusLineSettings? StatusLine { get; init; }

    /// <summary>
    /// 输出风格 — 对齐 TS 版 outputStyle
    /// </summary>
    [JsonPropertyName("outputStyle")]
    [SettingsProperty(SettingsMergeStrategy.Override)]
    public string? OutputStyle { get; init; }

    /// <summary>
    /// 工具评分配置 — 对齐 CS 版 ToolScoreSettings
    /// </summary>
    [JsonPropertyName("toolScore")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public ToolScoreSettingsJson? ToolScore { get; init; }

    /// <summary>
    /// 工具黑名单 — 用户主动禁用的工具列表
    /// </summary>
    [JsonPropertyName("blacklistedTools")]
    [SettingsProperty(SettingsMergeStrategy.ListConcatDistinct)]
    public List<string> BlacklistedTools { get; init; } = [];

    /// <summary>
    /// 工具降权配置 — 键为工具名，值为额外扣分
    /// </summary>
    [JsonPropertyName("toolPenalties")]
    [SettingsProperty(SettingsMergeStrategy.DictionaryMerge, DictionaryValueType = "int", SkipKeyAccess = true)]
    public Dictionary<string, int> ToolPenalties { get; init; } = [];

    /// <summary>
    /// 自定义超边配置 — 用户自定义工具链超图超边
    /// </summary>
    [JsonPropertyName("customHyperedges")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public List<HyperedgeSettings> CustomHyperedges { get; init; } = [];

    /// <summary>
    /// 搜索范围安全配置 — 控制搜索命令的危险标志和过大路径检测
    /// </summary>
    [JsonPropertyName("searchScope")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public SearchScopeSettings? SearchScope { get; init; }

    /// <summary>
    /// 模型选择历史 — LRU 逗号串（最新在前），C# 自有功能（TS 基准无对应键）。
    /// 消费方：TUI ModelPicker 清单最近使用置顶排序（ModelPickerAssembly.SortByHistory）；
    /// 写入方：/model 命令（ModelCommand.RecordModelHistoryAsync）+ 模型选择器（同款 LRU 头插去重 20 条上限）。
    /// 格式: "test-model-1,test-model-2,..."
    /// </summary>
    [JsonPropertyName("modelHistory")]
    [SettingsProperty(SettingsMergeStrategy.ListConcatDistinct)]
    public List<string> ModelHistory { get; init; } = [];

    /// <summary>
    /// 子代理并发控制配置 — spawn/execute/fork 三阶段上限（ADR 0048）
    /// 热重载：settings.json 变更时通过 SubAgentConcurrencyMiddleware 实时更新各组件 SemaphoreSlim
    /// </summary>
    [JsonPropertyName("subAgentConcurrency")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public SubAgentConcurrencyOptions? SubAgentConcurrency { get; init; }

    /// <summary>
    /// 子代理卡死防护配置 — 纵深防御四层参数（ADR 0106）
    /// L1 预防(工具超时) + L2 检测(无输出+巡查+链路) + L3 干预(激活+抢塞) + L4 恢复(渐进式压缩)
    /// </summary>
    [JsonPropertyName("subAgentLiveness")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public SubAgentLivenessOptions? SubAgentLiveness { get; init; }

    /// <summary>
    /// 子代理输出防护配置（L0-L3，AGT007）— 输出预算 / 自摘要 / 落盘归档。
    /// 消费方：<c>BuiltInAgentToolHandlers</c>（预算）与 <c>SubAgentOutputTruncator</c>（归档保留期）。
    /// <para>所有字段可空：只写一个字段时其余保留 <see cref="SubAgentConfig"/> 的默认值，
    /// 不会因为 JSON 反序列化把 <c>archive</c>/<c>summary</c> 整块填成 null。</para>
    /// </summary>
    [JsonPropertyName("subAgent")]
    [SettingsProperty(SettingsMergeStrategy.Override, SkipKeyAccess = true)]
    public SubAgentSettings? SubAgent { get; init; }

    #region 自定义合并方法

    private static PermissionsSettings? MergePermissions(PermissionsSettings? basePerms, PermissionsSettings? overridePerms) {
        if (basePerms is null && overridePerms is null) return null;
        if (basePerms is null) return overridePerms;
        if (overridePerms is null) return basePerms;

        return new PermissionsSettings {
            Allow = MergeLists(basePerms.Allow, overridePerms.Allow) ?? [],
            Deny = MergeLists(basePerms.Deny, overridePerms.Deny) ?? [],
            Ask = MergeLists(basePerms.Ask, overridePerms.Ask) ?? [],
            DefaultMode = overridePerms.DefaultMode ?? basePerms.DefaultMode,
            AdditionalDirectories = MergeLists(basePerms.AdditionalDirectories, overridePerms.AdditionalDirectories) ?? [],
            DisableBypassPermissionsMode = overridePerms.DisableBypassPermissionsMode ?? basePerms.DisableBypassPermissionsMode,
            ToolOverrides = MergeToolOverrides(basePerms.ToolOverrides, overridePerms.ToolOverrides) ?? [],
        };
    }

    private static Dictionary<string, ToolOverrideEntry>? MergeToolOverrides(
        Dictionary<string, ToolOverrideEntry>? baseOverrides,
        Dictionary<string, ToolOverrideEntry>? overrideOverrides) {
        if (baseOverrides is null && overrideOverrides is null) return null;
        if (baseOverrides is null) return overrideOverrides;
        if (overrideOverrides is null) return baseOverrides;

        var result = new Dictionary<string, ToolOverrideEntry>(baseOverrides, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrideOverrides) {
            if (result.TryGetValue(key, out var existing)) {
                result[key] = new ToolOverrideEntry {
                    Allow = MergeLists(existing.Allow, value.Allow) ?? [],
                    Deny = MergeLists(existing.Deny, value.Deny) ?? [],
                };
            } else {
                result[key] = value;
            }
        }

        return result;
    }

    #endregion
}
