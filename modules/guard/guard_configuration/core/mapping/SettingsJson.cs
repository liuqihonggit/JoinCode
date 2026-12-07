
namespace Core.Configuration;

/// <summary>
/// settings.json 强类型 — 顶层只有 vendor 和 current 两个分支
/// vendor: 供应商预设字典（键为供应商名，值为 provider/model/endpoint 组合）
/// current: 当前正在使用的运行时配置（包含 profile 指针 + 所有偏好设置）
/// </summary>
public sealed class SettingsJson {
    /// <summary>初始化空的 SettingsJson 实例</summary>
    public SettingsJson() { }

    /// <summary>
    /// 供应商预设 — 命名的供应商/模型/端点组合，用户通过 current.profile 或 --vendor 切换
    /// 键: 供应商名（如 "test-provider"），值: 预设配置
    /// </summary>
    [JsonPropertyName("vendor")]
    public Dictionary<string, ProfileSettings> Vendor { get; init; } = [];

    /// <summary>
    /// 当前正在使用的运行时配置 — 包含 profile 指针和所有偏好设置
    /// </summary>
    [JsonPropertyName("current")]
    public CurrentSettings? Current { get; init; }

    /// <summary>
    /// 是否在启动时自动从远程拉取各供应商模型列表 — 默认 true。false 时跳过拉取（离线环境）。
    /// </summary>
    [JsonPropertyName("autoFetchModels")]
    public bool AutoFetchModels { get; init; } = true;

    /// <summary>
    /// 更新源配置 — 控制自动更新行为（ADR 0064）
    /// </summary>
    [JsonPropertyName("update")]
    public UpdateSourceConfig? Update { get; init; }

    /// <summary>
    /// 搜索供应商预设 — 命名的搜索供应商配置（TASK054）。
    /// <para>键: 供应商名（如 "tavily"、"serper"），值: API KEY 环境变量名 + 优先级 + 启用状态</para>
    /// <para>与 vendor 分离 — search ≠ LLM，语义独立，apiKeyEnvVar 模式复用</para>
    /// </summary>
    [JsonPropertyName("searchProviders")]
    public Dictionary<string, SearchProviderProfileSettings> SearchProviders { get; init; } = [];

    /// <summary>
    /// 合并两个 SettingsJson（低优先级 + 高优先级）
    /// vendor 字典合并（高优先级覆盖同键），current 递归合并
    /// searchProviders 字典合并（高优先级覆盖同键）
    /// </summary>
    public static SettingsJson Merge(SettingsJson? baseSettings, SettingsJson? overrideSettings) {
        if (baseSettings is null) return overrideSettings ?? new SettingsJson();
        if (overrideSettings is null) return baseSettings;

        return new SettingsJson {
            Vendor = MergeVendorDictionaries(baseSettings.Vendor, overrideSettings.Vendor) ?? [],
            Current = CurrentSettings.Merge(baseSettings.Current, overrideSettings.Current),
            AutoFetchModels = overrideSettings.AutoFetchModels,
            Update = overrideSettings.Update ?? baseSettings.Update,
            SearchProviders = MergeSearchProviderDictionaries(baseSettings.SearchProviders, overrideSettings.SearchProviders) ?? [],
        };
    }

    /// <summary>
    /// 尝试获取当前激活的供应商预设 — 从 current.profile 指向 vendor 字典的键
    /// </summary>
    /// <param name="profile">命中的供应商预设</param>
    /// <returns>找到返回 true</returns>
    public bool TryGetActiveProfile([NotNullWhen(true)] out ProfileSettings? profile) {
        profile = null;
        if (Current is null || string.IsNullOrEmpty(Current.Profile)) return false;
        if (Vendor is null || !Vendor.TryGetValue(Current.Profile, out var found)) return false;
        profile = found;
        return true;
    }

    private static Dictionary<string, ProfileSettings>? MergeVendorDictionaries(
        Dictionary<string, ProfileSettings>? baseDict,
        Dictionary<string, ProfileSettings>? overrideDict) {
        if (baseDict is null && overrideDict is null) return null;
        if (baseDict is null) return overrideDict;
        if (overrideDict is null) return baseDict;

        var result = new Dictionary<string, ProfileSettings>(baseDict, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrideDict) {
            if (result.TryGetValue(key, out var baseProfile)) {
                result[key] = MergeProfileSettings(baseProfile, value);
            } else {
                result[key] = value;
            }
        }

        return result;
    }

    /// <summary>
    /// 字段级合并 ProfileSettings — override 中非 null 字段覆盖 base，null 字段保留 base 值。
    /// 防止子文件(config.json)整体替换 settings.json 中的 vendor 配置。
    /// </summary>
    private static ProfileSettings MergeProfileSettings(ProfileSettings baseProfile, ProfileSettings overrideProfile) {
        return new ProfileSettings {
            Provider = overrideProfile.Provider ?? baseProfile.Provider,
            Protocol = overrideProfile.Protocol ?? baseProfile.Protocol,
            Model = overrideProfile.Model ?? baseProfile.Model,
            Endpoint = overrideProfile.Endpoint ?? baseProfile.Endpoint,
            ApiKeyEnvVar = overrideProfile.ApiKeyEnvVar ?? baseProfile.ApiKeyEnvVar,
            Models = overrideProfile.Models.Count > 0 ? overrideProfile.Models : baseProfile.Models,
            ModelsEndpoint = overrideProfile.ModelsEndpoint ?? baseProfile.ModelsEndpoint,
        };
    }

    private static Dictionary<string, SearchProviderProfileSettings>? MergeSearchProviderDictionaries(
        Dictionary<string, SearchProviderProfileSettings>? baseDict,
        Dictionary<string, SearchProviderProfileSettings>? overrideDict) {
        if (baseDict is null && overrideDict is null) return null;
        if (baseDict is null) return overrideDict;
        if (overrideDict is null) return baseDict;

        var result = new Dictionary<string, SearchProviderProfileSettings>(baseDict, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrideDict)
            result[key] = value;

        return result;
    }
}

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

/// <summary>
/// 权限配置 — 对齐 TS 版 PermissionsSchema
/// </summary>
public sealed class PermissionsSettings {
    /// <summary>允许的工具匹配规则列表</summary>
    [JsonPropertyName("allow")]
    public List<string> Allow { get; init; } = [];

    /// <summary>拒绝的工具匹配规则列表</summary>
    [JsonPropertyName("deny")]
    public List<string> Deny { get; init; } = [];

    /// <summary>需要询问确认的工具匹配规则列表</summary>
    [JsonPropertyName("ask")]
    public List<string> Ask { get; init; } = [];

    /// <summary>
    /// 默认权限模式: default, plan, autoAccept
    /// </summary>
    [JsonPropertyName("defaultMode")]
    public string? DefaultMode { get; init; }

    /// <summary>
    /// 额外允许的目录
    /// </summary>
    [JsonPropertyName("additionalDirectories")]
    public List<string> AdditionalDirectories { get; init; } = [];

    /// <summary>
    /// 是否禁用绕过权限模式 — 对齐 TS 版 disableBypassPermissionsMode
    /// </summary>
    [JsonPropertyName("disableBypassPermissionsMode")]
    public string? DisableBypassPermissionsMode { get; init; }

    /// <summary>
    /// 工具白名单/黑名单覆盖 — 增量合并到硬编码默认值
    /// 格式: { "auto": { "allow": ["bash"], "deny": [] }, "plan": { "deny": ["web_fetch"] } }
    /// </summary>
    [JsonPropertyName("toolOverrides")]
    public Dictionary<string, ToolOverrideEntry> ToolOverrides { get; init; } = [];
}

/// <summary>
/// 单个模式的工具覆盖 — 增量合并到硬编码默认值
/// </summary>
public sealed class ToolOverrideEntry {
    /// <summary>该模式下额外允许的工具列表</summary>
    [JsonPropertyName("allow")]
    public List<string> Allow { get; init; } = [];

    /// <summary>该模式下额外拒绝的工具列表</summary>
    [JsonPropertyName("deny")]
    public List<string> Deny { get; init; } = [];
}

/// <summary>
/// MCP 服务器配置 — 对齐 TS 版 McpServerConfig
/// </summary>
public sealed class McpServerSettings {
    /// <summary>服务器类型（stdio/sse/http）</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>启动命令（stdio 类型时使用）</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>启动命令参数列表</summary>
    [JsonPropertyName("args")]
    public List<string> Args { get; init; } = [];

    /// <summary>HTTP/SSE 端点 URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>环境变量注入</summary>
    [JsonPropertyName("env")]
    public Dictionary<string, string> Env { get; init; } = [];

    /// <summary>HTTP 请求头注入</summary>
    [JsonPropertyName("headers")]
    public Dictionary<string, string> Headers { get; init; } = [];
}

/// <summary>
/// 沙箱配置 — 对齐 TS 版 SandboxSettingsSchema（entrypoints/sandboxTypes.ts:91-144）
/// </summary>
public sealed class SandboxSettings {
    /// <summary>是否启用沙箱（缺省 false）</summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    /// <summary>启用但不可运行时是否拒绝启动（缺省 false）</summary>
    [JsonPropertyName("failIfUnavailable")]
    public bool? FailIfUnavailable { get; init; }

    /// <summary>沙箱内 Bash 是否免确认（缺省 true）</summary>
    [JsonPropertyName("autoAllowBashIfSandboxed")]
    public bool? AutoAllowBashIfSandboxed { get; init; }

    /// <summary>是否允许 dangerouslyDisableSandbox 跳出（缺省 true）</summary>
    [JsonPropertyName("allowUnsandboxedCommands")]
    public bool? AllowUnsandboxedCommands { get; init; }

    /// <summary>不进入沙箱的命令模式清单</summary>
    [JsonPropertyName("excludedCommands")]
    public List<string> ExcludedCommands { get; init; } = [];

    /// <summary>允许沙箱生效的平台（未公开的企业设置）</summary>
    [JsonPropertyName("enabledPlatforms")]
    public List<string> EnabledPlatforms { get; init; } = [];

    /// <summary>网络访问面</summary>
    [JsonPropertyName("network")]
    public SandboxNetworkSettings? Network { get; init; }

    /// <summary>文件系统访问面</summary>
    [JsonPropertyName("filesystem")]
    public SandboxFilesystemSettings? Filesystem { get; init; }

    /// <summary>违规忽略表</summary>
    [JsonPropertyName("ignoreViolations")]
    public Dictionary<string, List<string>> IgnoreViolations { get; init; } = [];

    /// <summary>允许更弱的嵌套沙箱</summary>
    [JsonPropertyName("enableWeakerNestedSandbox")]
    public bool? EnableWeakerNestedSandbox { get; init; }

    /// <summary>允许更弱的网络隔离（仅 macOS 语义）</summary>
    [JsonPropertyName("enableWeakerNetworkIsolation")]
    public bool? EnableWeakerNetworkIsolation { get; init; }

    /// <summary>自定义 ripgrep 配置</summary>
    [JsonPropertyName("ripgrep")]
    public SandboxRipgrepSettings? Ripgrep { get; init; }
}

/// <summary>沙箱 ripgrep 配置 — command 必填，args 可选。</summary>
public sealed class SandboxRipgrepSettings {
    /// <summary>ripgrep 可执行文件路径/命令</summary>
    [JsonPropertyName("command")]
    public string Command { get; init; } = "";

    /// <summary>附加参数</summary>
    [JsonPropertyName("args")]
    public List<string> Args { get; init; } = [];
}

/// <summary>
/// 沙箱网络配置 — 对齐 TS 版 SandboxNetworkConfigSchema（sandboxTypes.ts:14-42）
/// </summary>
public sealed class SandboxNetworkSettings {
    /// <summary>允许访问的域名列表</summary>
    [JsonPropertyName("allowedDomains")]
    public List<string> AllowedDomains { get; init; } = [];

    /// <summary>仅尊重受管设置里的域名</summary>
    [JsonPropertyName("allowManagedDomainsOnly")]
    public bool? AllowManagedDomainsOnly { get; init; }

    /// <summary>允许的 Unix socket 路径（仅 macOS）</summary>
    [JsonPropertyName("allowUnixSockets")]
    public List<string> AllowUnixSockets { get; init; } = [];

    /// <summary>允许全部 Unix socket</summary>
    [JsonPropertyName("allowAllUnixSockets")]
    public bool? AllowAllUnixSockets { get; init; }

    /// <summary>允许本地端口绑定</summary>
    [JsonPropertyName("allowLocalBinding")]
    public bool? AllowLocalBinding { get; init; }

    /// <summary>HTTP 代理端口</summary>
    [JsonPropertyName("httpProxyPort")]
    public int? HttpProxyPort { get; init; }

    /// <summary>SOCKS 代理端口</summary>
    [JsonPropertyName("socksProxyPort")]
    public int? SocksProxyPort { get; init; }
}

/// <summary>
/// 沙箱文件系统配置 — 对齐 TS 版 SandboxFilesystemConfigSchema（sandboxTypes.ts:47-86）
/// </summary>
public sealed class SandboxFilesystemSettings {
    /// <summary>额外允许写入的路径</summary>
    [JsonPropertyName("allowWrite")]
    public List<string> AllowWrite { get; init; } = [];

    /// <summary>额外禁止写入的路径</summary>
    [JsonPropertyName("denyWrite")]
    public List<string> DenyWrite { get; init; } = [];

    /// <summary>额外禁止读取的路径</summary>
    [JsonPropertyName("denyRead")]
    public List<string> DenyRead { get; init; } = [];

    /// <summary>在 denyRead 区域内重新允许读取的路径</summary>
    [JsonPropertyName("allowRead")]
    public List<string> AllowRead { get; init; } = [];

    /// <summary>仅使用受管设置里的允许读取路径</summary>
    [JsonPropertyName("allowManagedReadPathsOnly")]
    public bool? AllowManagedReadPathsOnly { get; init; }
}

/// <summary>
/// 插件配置项 — 对齐 TS 版 PluginSettings
/// </summary>
public sealed class PluginSettings {
    /// <summary>是否启用该插件</summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    /// <summary>插件自定义配置键值对</summary>
    [JsonPropertyName("config")]
    public Dictionary<string, string> Config { get; init; } = [];
}

/// <summary>
/// Worktree 配置 — 对齐 TS 版 worktree
/// </summary>
public sealed class WorktreeSettings {
    /// <summary>需要符号链接到新 worktree 的目录列表</summary>
    [JsonPropertyName("symlinkDirectories")]
    public List<string> SymlinkDirectories { get; init; } = [];

    /// <summary>稀疏检出的路径列表</summary>
    [JsonPropertyName("sparsePaths")]
    public List<string> SparsePaths { get; init; } = [];
}

/// <summary>
/// 状态栏配置 — 对齐 TS 版 statusLine
/// </summary>
public sealed class StatusLineSettings {
    /// <summary>状态栏类型（如 command）</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>状态栏执行命令</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>状态栏内边距</summary>
    [JsonPropertyName("padding")]
    public int? Padding { get; init; }
}

/// <summary>
/// 工具评分配置 — 对齐 CS 版 ToolScoreSettings
/// </summary>
public sealed class ToolScoreSettingsJson {
    /// <summary>工具成功时的评分增量</summary>
    [JsonPropertyName("successDelta")]
    public int? SuccessDelta { get; init; }

    /// <summary>工具失败时的评分扣减量</summary>
    [JsonPropertyName("failDelta")]
    public int? FailDelta { get; init; }

    /// <summary>工具告警阈值分数</summary>
    [JsonPropertyName("warningThreshold")]
    public int? WarningThreshold { get; init; }

    /// <summary>评分下限</summary>
    [JsonPropertyName("scoreMin")]
    public int? ScoreMin { get; init; }

    /// <summary>评分上限</summary>
    [JsonPropertyName("scoreMax")]
    public int? ScoreMax { get; init; }

    /// <summary>每小时评分衰减率</summary>
    [JsonPropertyName("decayRatePerHour")]
    public double? DecayRatePerHour { get; init; }

    /// <summary>衰减后恢复到的基准分数</summary>
    [JsonPropertyName("decayRecoveryScore")]
    public int? DecayRecoveryScore { get; init; }
}

/// <summary>
/// 供应商预设 — vendor 字典的值，命名的供应商/模型/端点组合
/// </summary>
public sealed class ProfileSettings {
    /// <summary>供应商名称（如 test-provider）</summary>
    [JsonPropertyName("provider")]
    public string? Provider { get; init; }

    /// <summary>协议类型（openai-compatible / anthropic / azure）— 决定 API 格式和认证方式</summary>
    [JsonPropertyName("protocol")]
    public string? Protocol { get; init; }

    /// <summary>首选模型 ID — 该供应商的默认模型。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>API 端点（如 https://api.example.com/v1）</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }

    /// <summary>API Key 环境变量名（如 PROVIDER_API_KEY）</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>该供应商可用的模型列表 — 配置大于内置，GUI 下拉由此驱动</summary>
    [JsonPropertyName("models")]
    public List<ModelItemConfig> Models { get; init; } = [];

    /// <summary>模型列表拉取端点相对路径（如 "models"、"v1/models"）— 拼接 endpoint 得到完整 URL。null 表示不拉取。</summary>
    [JsonPropertyName("modelsEndpoint")]
    public string? ModelsEndpoint { get; init; }
}

/// <summary>
/// 搜索供应商预设 — searchProviders 字典的值，配置 API KEY 环境变量名 + 优先级 + 启用状态（TASK054）。
/// <para>与 LLM vendor 的 ProfileSettings 分离 — search ≠ LLM，语义独立。</para>
/// <para>apiKeyEnvVar 模式：存环境变量名不存明文 key（安全，复用 vendor 模式）。</para>
/// </summary>
public sealed class SearchProviderProfileSettings {
    /// <summary>API Key 环境变量名（如 TAVILY_API_KEY、SERPER_API_KEY）— 不存明文 key</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>端点环境变量名（SearXNG 用，如 SEARXNG_URL）— 其他供应商通常不需要</summary>
    [JsonPropertyName("endpointEnvVar")]
    public string? EndpointEnvVar { get; init; }

    /// <summary>优先级（数字越小越优先，如 DeepSeek=90、Tavily=100、Serper=200、Brave=300、SearXNG=400、Anthropic=500、SubAgent=999）</summary>
    [JsonPropertyName("priority")]
    public int Priority { get; init; }

    /// <summary>是否启用 — false 时跳过该供应商，默认 true</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 供应商模型列表文件 — providers_llm/{name}/models.yml 的 DTO（TASK054 P6 物理拆分；ADR 0176 用户格式 YAML）。
/// <para>YAML 结构：models: [{ id: "...", displayName: "...", ... }]</para>
/// </summary>
public sealed class VendorModelsFile {
    /// <summary>模型列表</summary>
    [JsonPropertyName("models")]
    public List<ModelItemConfig> Models { get; init; } = [];
}

/// <summary>
/// 极简 settings.yml DTO — P8 树状骨架的主入口，只含 current.profile 指针 + 全局开关。
/// <para>vendor 和 searchProviders 节点不内联 — 按约定从 providers_llm/ 和 providers_search/ 子文件夹加载。</para>
/// </summary>
public sealed class MinimalSettingsJson {
    /// <summary>初始化空的 MinimalSettingsJson 实例</summary>
    public MinimalSettingsJson() { }

    /// <summary>当前激活的供应商预设名指针 — 对应 providers_llm/{name}/ 子文件夹</summary>
    [JsonPropertyName("current")]
    public MinimalCurrentSettings? Current { get; init; }

    /// <summary>是否在启动时自动从远程拉取各供应商模型列表 — 默认 true</summary>
    [JsonPropertyName("autoFetchModels")]
    public bool AutoFetchModels { get; init; } = true;

    /// <summary>更新源配置 — 控制自动更新行为（ADR 0064）</summary>
    [JsonPropertyName("update")]
    public UpdateSourceConfig? Update { get; init; }
}

/// <summary>
/// 极简 current 节点 — 只含 profile 指针，其他偏好字段从 current/ 子文件夹加载。
/// </summary>
public sealed class MinimalCurrentSettings {
    /// <summary>当前激活的供应商预设名 — 对应 providers_llm/{name}/ 子文件夹</summary>
    [JsonPropertyName("profile")]
    public string? Profile { get; init; }
}

/// <summary>
/// 供应商配置文件 — providers_llm/{name}/config.yml 的 DTO（TASK054 P8 物理拆分；ADR 0176 用户格式 YAML）。
/// <para>不含 models 字段 — 模型列表拆到 providers_llm/{name}/models.yml（VendorModelsFile）。</para>
/// </summary>
public sealed class VendorConfigFile {
    /// <summary>供应商名称（如 test-provider）</summary>
    [JsonPropertyName("provider")]
    public string? Provider { get; init; }

    /// <summary>协议类型（openai-compatible / anthropic / azure）</summary>
    [JsonPropertyName("protocol")]
    public string? Protocol { get; init; }

    /// <summary>首选模型 ID</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>API 端点</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }

    /// <summary>API Key 环境变量名</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>模型列表拉取端点相对路径</summary>
    [JsonPropertyName("modelsEndpoint")]
    public string? ModelsEndpoint { get; init; }
}
/// <summary>
/// settings.json 的 <c>current.subAgent</c> 节点 — L0-L3 子代理输出防护。
/// <para>每个字段都可空：JSON 只写一部分时，映射层逐字段回落到 <see cref="SubAgentConfig"/> 默认值。</para>
/// </summary>
public sealed class SubAgentSettings {
    /// <summary>L2 自摘要</summary>
    [JsonPropertyName("summary")]
    public SubAgentSummarySettings? Summary { get; init; }

    /// <summary>L3 落盘归档</summary>
    [JsonPropertyName("archive")]
    public SubAgentArchiveSettings? Archive { get; init; }

    /// <summary>算剩余预算 R 时的 reserve token</summary>
    [JsonPropertyName("reserveTokens")]
    public int? ReserveTokens { get; init; }

    /// <summary>固定输出 token 预算（上下文管理器不可用时的回退值）</summary>
    [JsonPropertyName("fallbackOutputTokenBudget")]
    public int? FallbackOutputTokenBudget { get; init; }
}

/// <summary>settings.json 的 <c>current.subAgent.summary</c> 节点</summary>
public sealed class SubAgentSummarySettings {
    /// <summary>是否启用 L2 自摘要（默认 true；关掉则中等超限直接落盘）</summary>
    [JsonPropertyName("auto")]
    public bool? Auto { get; init; }

    /// <summary>LLM 调用失败重试次数</summary>
    [JsonPropertyName("maxRetries")]
    public int? MaxRetries { get; init; }
}

/// <summary>settings.json 的 <c>current.subAgent.archive</c> 节点</summary>
public sealed class SubAgentArchiveSettings {
    /// <summary>落盘文件保留天数（0 = 不清理）</summary>
    [JsonPropertyName("retentionDays")]
    public int? RetentionDays { get; init; }
}
