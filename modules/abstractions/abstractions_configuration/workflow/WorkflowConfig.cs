namespace JoinCode.Abstractions.Configuration;

public sealed record WorkflowConfig {
    /// <summary>
    /// Provider 配置（推荐）
    /// </summary>
    public ProviderConfig Provider { get; init; } = new ProviderConfig();

    /// <summary>
    /// 获取当前模型ID（从Provider配置）
    /// </summary>
    public string CurrentModelId => Provider.ModelId;

    /// <summary>获取或设置状态文件路径。</summary>
    public string StateFilePath { get; init; } = WorkflowConstants.Paths.DefaultStateFilePath;

    /// <summary>获取或设置记忆目录路径。</summary>
    public string? MemdirPath { get; init; }

    /// <summary>获取或设置技能目录。</summary>
    public string SkillsDirectory { get; init; } = string.Empty;

    /// <summary>获取或设置代码执行配置。</summary>
    public CodeExecutionConfig CodeExecution { get; init; } = new CodeExecutionConfig();

    /// <summary>获取或设置桥接配置。</summary>
    public BridgeConfig Bridge { get; init; } = new BridgeConfig();

    /// <summary>
    /// 是否启用跨进程文件锁
    /// </summary>
    public bool EnableCrossProcessLock { get; init; } = true;

    /// <summary>
    /// 是否启用 Worktree 智能体隔离
    /// </summary>
    public bool EnableWorktreeIsolation { get; init; } = true;

    /// <summary>
    /// Worktree 配置
    /// </summary>
    public WorktreeConfig Worktree { get; init; } = new WorktreeConfig();

    /// <summary>
    /// 文件操作配置
    /// </summary>
    public FileOperationConfig FileOperation { get; init; } = new FileOperationConfig();

    /// <summary>
    /// Shell 执行配置
    /// </summary>
    public ShellExecutionConfig ShellExecution { get; init; } = new ShellExecutionConfig();

    /// <summary>
    /// 项目规则内容（从 .jcc/rules/project_rules.md 加载）
    /// </summary>
    public string? ProjectRules { get; init; }

    /// <summary>
    /// 外部规则文件列表（从 .trae/rules/ + .claude/rules/ + .codex/rules/ 加载，含匹配策略）
    /// </summary>
    public List<RuleFile> ExternalRules { get; init; } = [];

    /// <summary>
    /// 管道端点配置（用于命名管道通信模式）
    /// </summary>
    public PipeTransportConfig? PipeEndpoint { get; init; }

    /// <summary>
    /// 插件配置
    /// </summary>
    public PluginConfig Plugins { get; init; } = new PluginConfig();

    /// <summary>
    /// 空闲工具检测配置
    /// </summary>
    public IdleDetectionConfig IdleDetection { get; init; } = new IdleDetectionConfig();

    /// <summary>
    /// 快速模式（使用更小/更快的模型）
    /// </summary>
    /// <summary>
    /// 快速模式开关 — 请求侧每轮读它（<c>ChatOptionsFactory</c> → <c>ExecutionSettingsProvider.FastMode</c>），
    /// 因此可运行时改：`/fast` 与 `/model` 的自动关闭必须**原地写**这个属性，
    /// 用 `config with { FastMode = ... }` 只会改命令上下文里的拷贝，请求层永远看不到（TASK150）。
    /// </summary>
    public bool FastMode { get; set; } = false;

    /// <summary>
    /// 语言偏好 — 对齐 TS settings.json language 键（如 "chinese"/"japanese"），
    /// 流向 SystemPromptProviderOptions.LanguagePreference（LanguageSection 生成语言偏好提示词）
    /// </summary>
    public string? Language { get; init; }

    /// <summary>
    /// 输出风格名 — 对齐 TS settings.json outputStyle 键：内建 explanatory/learning + 自定义
    /// （~/.jcc/output-styles/ + {cwd}/.jcc/output-styles/ 双层目录，项目覆盖用户）；
    /// 流向 SystemPromptProviderOptions.OutputStyle（OutputStyleSection 注入风格 prompt）
    /// </summary>
    public string? OutputStyle { get; init; }

    /// <summary>
    /// 自动记忆开关 — 对齐 TS settings.json autoMemoryEnabled 键（默认 true）；
    /// 流向 Dream AutoDreamConfig.AutoMemoryEnabled（插件桥）
    /// </summary>
    public bool AutoMemoryEnabled { get; init; } = true;

    /// <summary>
    /// 自动做梦（后台记忆整理）开关 — 对齐 TS settings.json autoDreamEnabled 键（默认 true）；
    /// 流向 Dream AutoDreamConfig.Enabled（插件桥）
    /// </summary>
    public bool AutoDreamEnabled { get; init; } = true;

    /// <summary>
    /// 会话清理周期（天）— 对齐 TS cleanupPeriodDays（默认 30；0 = 禁用会话清理）；
    /// 流向 HousekeepingService.CleanupOldSessionFiles
    /// </summary>
    public int CleanupPeriodDays { get; init; } = 30;

    /// <summary>
    /// 可用模型白名单 — 对齐 TS settings.availableModels（null/空 = 不过滤；
    /// 非空 = 只返回白名单内模型 ID）；流向 ModelCatalog.GetModelsForProvider 过滤
    /// </summary>
    public List<string>? AvailableModels { get; init; }

    /// <summary>
    /// 显示回合耗时 — 对齐 TS showTurnDuration（默认 true）；
    /// SessionController 门控 timing 摘要显示（debuglog 开启时强制显示）
    /// </summary>
    public bool ShowTurnDuration { get; init; } = true;

    /// <summary>
    /// 权限解释开关 — 对齐 TS permissionExplainerEnabled（默认 true，显式 false 才关）；
    /// 关掉时权限对话框不提供 ctrl+e 模型解释入口（对齐基准 isPermissionExplainerEnabled 同时门控
    /// 键位 isActive 与实际请求），避免用户按了没反应。
    /// </summary>
    public bool PermissionExplainerEnabled { get; init; } = true;

    /// <summary>
    /// 查询期自动记忆召回 — TASK127（#42）。默认 true：走确定性打分（<c>ScanMemoriesAsync</c>），
    /// 零 LLM 调用，只把已有能力接到缺失的自动召回流水线上；关掉后 <c>MemoryRecallMiddleware</c> 直接放行。
    /// </summary>
    public bool MemoryAutoRecallEnabled { get; init; } = true;

    /// <summary>
    /// 自动压缩开关 — 对齐 TS autoCompactEnabled（默认 true）；
    /// AutoCompactService.ShouldAutoCompact 门控（false 时即使超硬阈值也不触发）
    /// </summary>
    public bool AutoCompactEnabled { get; init; } = true;

    /// <summary>
    /// 用户压缩策略（/compaction mode 可原地修改）— claude-code（默认，多轮微压缩 + 摘要）/ map-reduce / handoff。
    /// 请求与压缩路由每轮读 <c>JccCompactionRuntime</c> 的同一份快照，不通过 <c>with</c> 拷贝。
    /// </summary>
    public string CompactionMode { get; set; } = "claude-code";

    /// <summary>允许模型通过 slash_call 主动触发压缩（/compaction model on|off；与策略正交）。</summary>
    public bool CompactionModelProactive { get; set; }

    /// <summary>
    /// 文件检查点开关 — 对齐 TS fileCheckpointingEnabled（默认 true）；
    /// FileHistoryService.BackupBeforeWriteAsync 门控（false 时跳过写前备份）
    /// </summary>
    public bool FileCheckpointingEnabled { get; init; } = true;

    /// <summary>
    /// LLM 执行参数配置（Temperature, MaxTokens, TopP 等）
    /// </summary>
    public LlmExecutionSettings LlmExecution { get; init; } = new();

    /// <summary>
    /// 缓存配置
    /// </summary>
    public CacheSettings Cache { get; init; } = new();

    /// <summary>
    /// 工具执行配置
    /// </summary>
    public ToolExecutionSettings ToolExecution { get; init; } = new();

    /// <summary>
    /// 子智能体输出防护配置 — L0-L3 炸窗防护
    /// </summary>
    public SubAgentConfig SubAgent { get; init; } = new();

    /// <summary>
    /// 子代理并发控制配置 — spawn/execute/fork 三阶段上限（ADR 0048）
    /// </summary>
    public SubAgentConcurrencyOptions SubAgentConcurrency { get; init; } = new();

    /// <summary>
    /// 子代理卡死防护配置 — 纵深防御四层参数（ADR 0106）
    /// 从 settings.json 的 current.subAgentLiveness 节点加载,缺失时用默认值
    /// </summary>
    public SubAgentLivenessOptions SubAgentLiveness { get; init; } = new();

    /// <summary>
    /// 沙箱配置 — 对齐基准 SandboxSettingsSchema（settings.json 的 current.sandbox 节点）
    /// 驱动 Bash/PowerShell 的每命令沙箱门控与权限免确认（见 SandboxConfig 注释）
    /// </summary>
    public SandboxConfig Sandbox { get; init; } = new();

    /// <summary>
    /// 沙箱策略投影 — 仅由 managed-settings（policySettings）派生：
    /// 记录策略锁与 managed 源限定（allowManagedDomainsOnly / allowManagedReadPathsOnly）。
    /// </summary>
    public SandboxPolicyConfig SandboxPolicy { get; init; } = new();

    /// <summary>
    /// 企业托管策略锁定的推理力度 — 仅由 managed-settings 的 lockedEffortLevel 派生；
    /// 非空时会话只读（/effort 拒绝修改，持久化与环境覆盖均被锁定值压过）。
    /// </summary>
    public string? LockedEffortLevel { get; init; }

    /// <summary>
    /// 当前激活的配置档案名 — 对应 settings.json 中 profiles 字典的键
    /// </summary>
    public string? CurrentProfile { get; init; }
}