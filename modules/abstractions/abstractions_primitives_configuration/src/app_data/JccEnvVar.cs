namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>
/// JCC 专属环境变量名枚举 — 替代原 AppDataConstants.JccEnvVars 静态常量类
/// </summary>
public enum JccEnvVar {
    [EnumValue("JCC_VENDOR")]
    [SubCommandInfo("LLM 供应商名称", "供应商配置")]
    Vendor,
    [EnumValue("JCC_PROTOCOL")] Protocol,
    [EnumValue("JCC_MODEL_ID")]
    [SubCommandInfo("模型 ID", "供应商配置")]
    ModelId,
    [EnumValue("JCC_ENDPOINT")]
    [SubCommandInfo("API 端点", "供应商配置")]
    Endpoint,
    [EnumValue("JCC_PROFILE")] Profile,
    [EnumValue("JCC_NODE_PROFILE")]
    [SubCommandInfo("节点管道 Profile (base/headless/sdk/ci)", "运行时配置")]
    NodeProfile,
    [EnumValue("JCC_PROFILE_DIR")]
    [SubCommandInfo("外部 profile 目录 — 同名覆盖内嵌 profile，改配置不必重编译 (TASK100 S5)", "运行时配置")]
    NodeProfileDir,
    [EnumValue("JCC_PROMPT_DIR")]
    [SubCommandInfo("外部提示词目录 — 同名覆盖内嵌提示词 yml，改提示词不必重编译 (DSG055)", "运行时配置")]
    PromptExternalDir,
    [EnumValue("JCC_SERVICES_DIR")]
    [SubCommandInfo("外部服务零件清单目录 — 同名 YAML 覆盖内嵌版本，新名字新增 (TASK167)", "运行时配置")]
    ServicesDir,
    [EnumValue("JCC_DTOT")]
    [SubCommandInfo("D-ToT 前置检查开关 (未设置=启用, 1/true/yes=启用, 0/false/no=禁用)", "运行时配置")]
    DToTEnabled,
    [EnumValue("JCC_REPO_CASE_AUDIT")]
    [SubCommandInfo("仓库大小写体检开关 (未设置=启用, 0/false/no=禁用；只读检测，不自动改 Git 配置)", "运行时配置")]
    RepoCaseAuditEnabled,
    [EnumValue("JCC_DELETION_CONFIRM")]
    [SubCommandInfo("删除二阶段确认开关 (未设置=启用, 0/false/no=禁用；有嫌疑的删除须回显容量并原样重发+hash)", "运行时配置")]
    DeletionConfirmEnabled,
    [EnumValue("JCC_DELETION_CAUTION_BYTES")]
    [SubCommandInfo("删除容量软阈值字节数 (默认 1048576=1MiB，超过即触发二阶段确认)", "运行时配置")]
    DeletionCautionBytes,
    [EnumValue("JCC_DELETION_SCAN_MAX_FILES")]
    [SubCommandInfo("删除容量扫描文件数上限 (默认 200000，触顶按容量下界处理)", "运行时配置")]
    DeletionScanMaxFiles,
    [EnumValue("JCC_DELETION_SCAN_BUDGET_MS")]
    [SubCommandInfo("删除容量扫描时限毫秒 (默认 1500，触顶按容量下界处理)", "运行时配置")]
    DeletionScanBudgetMs,
    [EnumValue("JCC_BG_WAIT_TARGET")]
    [SubCommandInfo("后台等待目标身份与摘要分组开关 (未设置=启用, 0/false/no=禁用)", "运行时配置")]
    BackgroundWaitTarget,
    [EnumValue("JCC_NOTIFY_COMPACT")]
    [SubCommandInfo("后台通知断言/事实压实开关 (未设置=启用, 0/false/no=禁用)", "运行时配置")]
    NotifyCompaction,
    [EnumValue("JCC_BUILD_SINGLE_ENTRY")]
    [SubCommandInfo("编译单一入口开关 (未设置=启用, 0/false/no=禁用；关闭回到后台绕过+包装放行)", "运行时配置")]
    BuildSingleEntry,
    [EnumValue("JCC_DTOT_STATE_DIR")]
    [SubCommandInfo("D-ToT 状态快照目录覆盖 (默认会话目录下 dtot/)", "运行时配置")]
    DToTStateDir,
    [EnumValue("JCC_DTOT_DIR")]
    [SubCommandInfo("D-ToT 外部状态机/策略目录 — 同名覆盖内嵌 yml", "运行时配置")]
    DToTMutableStateDir,
    [EnumValue("JCC_API_VERSION")] ApiVersion,
    [EnumValue("JCC_ORGANIZATION_ID")] OrganizationId,
    [EnumValue("JCC_ENABLE_OAUTH")]
    [SubCommandInfo("启用 OAuth 认证", "认证")]
    EnableOAuth,
    [EnumValue("JCC_CODE_EXECUTION_TIMEOUT")] CodeExecutionTimeout,
    [EnumValue("JCC_CODE_EXECUTION_MAX_MEMORY")] CodeExecutionMaxMemory,
    [EnumValue("JCC_FORCE_TERMINAL")] ForceTerminal,
    [EnumValue("JCC_EFFORT_LEVEL")]
    [SubCommandInfo("努力级别 (low/medium/high)", "运行时配置")]
    EffortLevel,
    [EnumValue("JCC_VERBOSITY")]
    [SubCommandInfo("回复详略程度 (low/medium/high)", "运行时配置")]
    Verbosity,
    [EnumValue("JCC_REASONING_SUMMARY")]
    [SubCommandInfo("推理摘要详略 (auto/concise/detailed/none)", "运行时配置")]
    ReasoningSummary,
    [EnumValue("JCC_ASSISTANT_MODE")]
    [SubCommandInfo("助手模式", "运行时配置")]
    AssistantMode,
    [EnumValue("JCC_APP_DATA_FOLDER")] AppDataFolder,
    [EnumValue("JCC_AUTH_FILE_NAME")] AuthFileName,
    [EnumValue("JCC_SETTINGS_FILE_NAME")] SettingsFileName,
    [EnumValue("JCC_GLOBAL_CONFIG_FILE_NAME")] GlobalConfigFileName,
    [EnumValue("JCC_RULES_FOLDER_NAME")] RulesFolderName,
    [EnumValue("JCC_PROJECT_RULES_FILE_NAME")] ProjectRulesFileName,
    [EnumValue("JCC_SCHEDULED_TASKS_FILE_NAME")] ScheduledTasksFileName,
    [EnumValue("JCC_CUSTOM_MODEL_OPTION")] CustomModelOption,
    [EnumValue("JCC_CUSTOM_MODEL_OPTION_NAME")] CustomModelOptionName,
    [EnumValue("JCC_CUSTOM_MODEL_OPTION_DESCRIPTION")] CustomModelOptionDescription,
    [EnumValue("JCC_SKILL_CHAR_BUDGET")] SkillCharBudget,
    [EnumValue("JCC_SKIP_WEB_FETCH_PREFLIGHT")] SkipWebFetchPreflight,
    [EnumValue("JCC_SKIP_MODEL_FETCH")]
    [SubCommandInfo("跳过启动时 model list 拉取 (1/true/yes)", "调试/诊断")]
    SkipModelFetch,
    [EnumValue("JCC_TUI_PERMISSION_PROBE")]
    [SubCommandInfo("权限确认对话框真机诊断探针 (1=启用，仅交互 TUI；不调 LLM)", "调试/诊断")]
    TuiPermissionProbe,

    // 新增: 运行时配置
    [EnumValue("JCC_SANDBOX_MODE")]
    [SubCommandInfo("沙箱模式", "运行时配置")]
    SandboxMode,
    [EnumValue("JCC_LANGUAGE")]
    [SubCommandInfo("界面语言 (zh/en)", "运行时配置")]
    Language,
    [EnumValue("JCC_REPL_MODE")] ReplMode,
    [EnumValue("JCC_REMOTE_MEMORY_DIR")] RemoteMemoryDir,
    [EnumValue("JCCSHARPTUI_AZURE_CLIENT_ID")] AzureClientId,

    // 新增: AppData 路径覆盖
    [EnumValue("JCC_TEAMS_FOLDER_NAME")] TeamsFolderName,
    [EnumValue("JCC_TASKS_FOLDER_NAME")] TasksFolderName,
    [EnumValue("JCC_WORKTREES_FOLDER_NAME")] WorktreesFolderName,
    [EnumValue("JCC_AGENTS_FOLDER_NAME")] AgentsFolderName,
    [EnumValue("JCC_TRUSTED_FOLDERS_FILE_NAME")] TrustedFoldersFileName,
    [EnumValue("JCC_SESSIONS_FOLDER_NAME")] SessionsFolderName,
    [EnumValue("JCC_SESSION_META_FILE_NAME")] SessionMetaFileName,
    [EnumValue("JCC_COMMANDS_FOLDER_NAME")] CommandsFolderName,
    [EnumValue("JCC_MAILBOX_FOLDER_NAME")] MailboxFolderName,
    [EnumValue("JCC_FILE_HISTORY_FOLDER_NAME")] FileHistoryFolderName,
    [EnumValue("JCC_PLANS_FOLDER_NAME")] PlansFolderName,
    [EnumValue("JCC_TOOL_RESULTS_FOLDER_NAME")] ToolResultsFolderName,
    [EnumValue("JCC_MCP_FOLDER_NAME")] McpFolderName,
    [EnumValue("JCC_MCP_CONNECTIONS_FILE_NAME")] McpConnectionsFileName,
    [EnumValue("JCC_MCP_AUTH_FILE_NAME")] McpAuthFileName,

    // 新增: Team/Teammate 环境变量
    [EnumValue("JCC_AUTO_MODE_GATE_ENABLED")] AutoModeGateEnabled,
    [EnumValue("JCC_TEAM_ID")] TeamId,
    [EnumValue("JCC_TEAM_NAME")] TeamName,
    [EnumValue("JCC_TEAMMATE_ID")] TeammateId,
    [EnumValue("JCC_TEAMMATE_ROLE")] TeammateRole,
    [EnumValue("JCC_COORDINATOR_ID")] CoordinatorId,
    [EnumValue("JCC_LEAD_AGENT_ID")] LeadAgentId,
    [EnumValue("JCC_TEAM_ALLOWED_PATHS")] TeamAllowedPaths,
    [EnumValue("JCC_TEAM_ROUND_ROBIN")]
    [SubCommandInfo("轮盘辩论发言模式总开关 (未设置=关闭, 1/true/yes=启用；关闭时仅禁用切换为轮盘)", "运行时配置")]
    TeamRoundRobin,
    [EnumValue("JCC_TEAM_WATERLINE")]
    [SubCommandInfo("轮盘水位线阈值 (默认 3，新消息累积达标提示需发言)", "运行时配置")]
    TeamWaterline,
    [EnumValue("JCC_MEETING_CONFIG")]
    [SubCommandInfo("会议配置文件 meeting.json 路径 (未设置时 meeting_apply 需显式传路径)", "运行时配置")]
    MeetingConfig,
    // 新增: Brief 模式环境变量绕过（对齐 TS CLAUDE_CODE_BRIEF）
    [EnumValue("JCC_BRIEF")] Brief,

    [EnumValue("JCC_STATE_FILE_PATH")] StateFilePath,

    // 新增: Bridge 环境变量（对齐 TS 端 CLAUDE_CODE_*）
    [EnumValue("JCC_SESSION_ACCESS_TOKEN")] SessionAccessToken,
    [EnumValue("JCC_BRIDGE_USE_CCR_V2")] BridgeUseCcrV2,
    [EnumValue("JCC_OAUTH_TOKEN")] OAuthToken,
    [EnumValue("JCC_BRIDGE_SESSION_INGRESS_URL")] BridgeSessionIngressUrl,
    [EnumValue("JCC_TRUSTED_DEVICE_TOKEN")] TrustedDeviceToken,
    [EnumValue("JCC_POST_FOR_SESSION_INGRESS_V2")] PostForSessionIngressV2,
    [EnumValue("JCC_WORKER_EPOCH")] WorkerEpoch,
    [EnumValue("JCC_FORCE_SANDBOX")] ForceSandbox,

    // 启动时权限模式覆盖 — 支持 E2E 测试自动升级权限（如 bypass）
    [EnumValue("JCC_PERMISSION_MODE")]
    [SubCommandInfo("权限模式 (plan/auto/ask/bypass)", "运行时配置")]
    PermissionMode,

    /// <summary>
    /// 文件系统后端模式 — Physical（默认，真实磁盘）/ InMemory（纯内存，0磁盘IO，调试/E2E测试用）
    /// </summary>
    [EnumValue("JCC_FILE_SYSTEM_MODE")]
    [SubCommandInfo("文件系统模式 (Physical/InMemory)", "运行时配置")]
    FileSystemMode,

    /// <summary>
    /// HTTP 客户端模式 — Real（默认，真实网络）/ Mock（拦截请求返回预设响应，调试/E2E测试用）
    /// </summary>
    [EnumValue("JCC_HTTP_MODE")]
    [SubCommandInfo("HTTP 模式 (Real/Mock)", "运行时配置")]
    HttpMode,

    /// <summary>
    /// 遥测总开关 — 设为 false 同时关闭 tracing 和 metrics（无需分别设两个变量）
    /// </summary>
    [EnumValue("JCC_TELEMETRY_ENABLED")] TelemetryEnabled,

    /// <summary>
    /// 通知模式 — Windows（默认，气泡通知）/ Console（纯日志输出，调试用）
    /// </summary>
    [EnumValue("JCC_NOTIFICATION_MODE")] NotificationMode,

    /// <summary>
    /// 浏览器自动化模式 — None（默认，NoOp）/ Puppeteer（启用浏览器自动化）
    /// </summary>
    [EnumValue("JCC_BROWSER_AUTOMATION")] BrowserAutomation,

    /// <summary>
    /// 任务服务模式 — File（默认，文件持久化）/ Memory（纯内存，调试/E2E测试用）
    /// </summary>
    [EnumValue("JCC_TASK_SERVICE_MODE")] TaskServiceMode,

    /// <summary>
    /// 进程服务模式 — Physical（默认，真实进程）/ NoOp（跳过所有进程操作，调试/E2E测试用）
    /// </summary>
    [EnumValue("JCC_PROCESS_MODE")] ProcessMode,

    /// <summary>
    /// 时钟模式 — Physical（默认，真实系统时间）/ Fake（可控时间，调试/E2E测试用）
    /// </summary>
    [EnumValue("JCC_CLOCK_MODE")]
    [SubCommandInfo("时钟模式 (Physical/Fake, 调试用)", "运行时配置")]
    ClockMode,

    /// <summary>
    /// 控制台输出模式 — Physical（默认，真实控制台）/ NoOp（静默所有输出，E2E测试/CI用）
    /// </summary>
    [EnumValue("JCC_CONSOLE_MODE")] ConsoleMode,

    // API 配置
    [EnumValue("JCC_API_BASE_URL")] ApiBaseUrl,
    [EnumValue("JCC_API_MAX_INPUT_TOKENS")] ApiMaxInputTokens,
    [EnumValue("JCC_API_TARGET_INPUT_TOKENS")] ApiTargetInputTokens,
    [EnumValue("JCC_MAX_CONTEXT_TOKENS")] MaxContextTokens,

    // Bridge 配置
    [EnumValue("JCC_BRIDGE_MODE")] BridgeMode,
    [EnumValue("JCC_BRIDGE_CONNECT_TIMEOUT_MS")] BridgeConnectTimeoutMs,
    [EnumValue("JCC_BRIDGE_HEARTBEAT_INTERVAL")] BridgeHeartbeatInterval,
    [EnumValue("JCC_BRIDGE_HEARTBEAT_MS")] BridgeHeartbeatMs,
    [EnumValue("JCC_BRIDGE_HTTP_TIMEOUT_MS")] BridgeHttpTimeoutMs,
    [EnumValue("JCC_BRIDGE_INIT_RETRY_BASE_MS")] BridgeInitRetryBaseMs,
    [EnumValue("JCC_BRIDGE_INIT_RETRY_MAX")] BridgeInitRetryMax,
    [EnumValue("JCC_BRIDGE_INIT_RETRY_MAX_MS")] BridgeInitRetryMaxMs,
    [EnumValue("JCC_BRIDGE_MIN_VERSION")] BridgeMinVersion,
    [EnumValue("JCC_BRIDGE_MS_POLL_AT_CAPACITY")] BridgeMsPollAtCapacity,
    [EnumValue("JCC_BRIDGE_MS_POLL_NOT_AT_CAPACITY")] BridgeMsPollNotAtCapacity,
    [EnumValue("JCC_BRIDGE_MS_POLL_PARTIAL_CAPACITY")] BridgeMsPollPartialCapacity,
    [EnumValue("JCC_BRIDGE_POLL_INTERVAL_AT_CAPACITY")] BridgePollIntervalAtCapacity,
    [EnumValue("JCC_BRIDGE_POLL_INTERVAL_NOT_AT_CAPACITY")] BridgePollIntervalNotAtCapacity,
    [EnumValue("JCC_BRIDGE_RECLAIM_OLDER_THAN_MS")] BridgeReclaimOlderThanMs,
    [EnumValue("JCC_BRIDGE_TEARDOWN_MS")] BridgeTeardownMs,
    [EnumValue("JCC_BRIDGE_TOKEN_REFRESH_MS")] BridgeTokenRefreshMs,

    // 韧性
    [EnumValue("JCC_RESILIENCE_ENABLED")] ResilienceEnabled,

    // 调试/诊断
    [EnumValue("JCC_DEBUGLOG")]
    [SubCommandInfo("启用调试日志输出 (1/true/yes)", "调试/诊断")]
    DebugLog,
    [EnumValue("JCC_DI_TRACE")] DiTrace,
    [EnumValue("JCC_DUMP_MESSAGES")] DumpMessages,
    [EnumValue("JCC_LOG_LEVEL")]
    [SubCommandInfo("日志级别 (Trace/Debug/Information/Warning/Error)", "调试/诊断")]
    LogLevel,

    // 遥测细分
    [EnumValue("JCC_TELEMETRY_EXPORT")] TelemetryExport,
    [EnumValue("JCC_TELEMETRY_METRICS")] TelemetryMetrics,
    [EnumValue("JCC_TELEMETRY_TRACING")] TelemetryTracing,
    [EnumValue("JCC_TELEMETRY_OTLP_ENDPOINT")]
    [SubCommandInfo("OTLP 遥测端点 (如 http://localhost:4317，JCC_TELEMETRY_EXPORT=Otlp 时生效)", "运行时配置")]
    TelemetryOtlpEndpoint,
    [EnumValue("JCC_TELEMETRY_OTLP_PROTOCOL")]
    [SubCommandInfo("OTLP 传输协议 (grpc/http，默认 grpc)", "运行时配置")]
    TelemetryOtlpProtocol,

    // 运行时/会话
    [EnumValue("JCC_ENVIRONMENT_KIND")] EnvironmentKind,
    [EnumValue("JCC_SESSION_KIND")] SessionKind,
    [EnumValue("JCC_AGENT_ROLE")] AgentRole,
    [EnumValue("JCC_ENTRYPOINT")] Entrypoint,
    [EnumValue("JCC_EXEC_PATH")] ExecPath,
    [EnumValue("JCC_USE_API_CLEAR_TOOL_RESULTS")] UseApiClearToolResults,
    [EnumValue("JCC_USE_API_CLEAR_TOOL_USES")] UseApiClearToolUses,

    // 基础设施地址覆盖（ADR 0063）— 覆盖 JccEndpoints 默认值
    [EnumValue("JCC_GITHUB_API_BASE")] GithubApiBase,
    [EnumValue("JCC_GITLAB_API_BASE")] GitlabApiBase,
    [EnumValue("JCC_GITEA_API_BASE")] GiteaApiBase,
    [EnumValue("JCC_REPO_OWNER")] RepoOwner,
    [EnumValue("JCC_REPO_NAME")] RepoName,
    [EnumValue("JCC_MCP_REGISTRY_URL")] McpRegistryUrl,
    [EnumValue("JCC_UPDATE_MANIFEST_URL")] UpdateManifestUrl,
    [EnumValue("JCC_UPDATE_SOURCE_TYPE")] UpdateSourceType,
    [EnumValue("JCC_UPDATE_CHANNEL")] UpdateChannel,

    // TASK031 阶段B4 新增 — 常量委托统一(原硬编码字符串改为枚举委托)
    [EnumValue("JCC_DISABLE_RETRY")] DisableRetry,
    [EnumValue("JCC_GITHUB_TOKEN")] GithubToken,
    [EnumValue("JCC_GITHUB_API_URL")] GithubApiUrl,
    [EnumValue("JCC_ABSOLUTE_TIMEOUT_SECONDS")] AbsoluteTimeoutSeconds,
    [EnumValue("JCC_RESUME_TIMEOUT_SECONDS")] ResumeTimeoutSeconds,

    // TASK102 轮次闸门 — 强制 AI 收尾前必须通过 round_gate 选择下一步
    [EnumValue("JCC_ROUND_GATE")]
    [SubCommandInfo("轮次闸门模式 (on/off/auto；auto=仅主代理交互式会话启用)", "运行时配置")]
    RoundGate,
    [EnumValue("JCC_ROUND_GATE_MAX_REJECT")]
    [SubCommandInfo("闸门拦截收尾上限 (默认 6；0=不限制)", "运行时配置")]
    RoundGateMaxReject,
    [EnumValue("JCC_ROUND_GATE_STRICT")]
    [SubCommandInfo("闸门严格模式 (1=true；完成/降级前必须已移交用户验收)", "运行时配置")]
    RoundGateStrict,

    // TASK102 后续 — 循环上限配置化（原硬编码 128/5）
    [EnumValue("JCC_MAX_TOOL_CALL_ITERATIONS")]
    [SubCommandInfo("单回合最大工具调用轮次 (默认 128)", "运行时配置")]
    MaxToolCallIterations,
    [EnumValue("JCC_MAX_STOP_HOOK_REPLY_ROUNDS")]
    [SubCommandInfo("Stop hook 回灌最大轮次 (默认 5)", "运行时配置")]
    MaxStopHookReplyRounds,

    // 配置面补充（分批迁移：先纳入单一枚举，读取点逐步替换为 JccEnvVar.X）
    [EnumValue("JCC_TRANSPORT_FALLBACK")] TransportFallback,
    [EnumValue("JCC_TRANSPORT_CIRCUIT_BREAKER")] TransportCircuitBreaker,
    [EnumValue("JCC_TRANSPORT_CONNECT_TIMEOUT_MS")] TransportConnectTimeoutMs,
    [EnumValue("JCC_TRANSPORT_CHAIN_TIMEOUT_MS")] TransportChainTimeoutMs,
    [EnumValue("JCC_TRANSPORT_HEALTH_CHECK")] TransportHealthCheck,
    [EnumValue("JCC_TRANSPORT_CB_THRESHOLD")] TransportCbThreshold,
    [EnumValue("JCC_TRANSPORT_CB_COOLDOWN_MS")] TransportCbCooldownMs,
    [EnumValue("JCC_DISABLE_STREAMING_FALLBACK")] DisableStreamingFallback,
    [EnumValue("JCC_STREAM_IDLE_TIMEOUT_MS")] StreamIdleTimeoutMs,
    [EnumValue("JCC_ENABLE_STREAM_WATCHDOG")] EnableStreamWatchdog,
    [EnumValue("JCC_NON_STREAMING_TIMEOUT_MS")] NonStreamingTimeoutMs,
    [EnumValue("JCC_API_TIMEOUT_MS")] ApiTimeoutMs,
    [EnumValue("JCC_DIAG_TARGET")] DiagTarget,
    [EnumValue("JCC_DEBUG_TIMING")] DebugTiming,

    [EnumValue("JCC_ALLOW_DIRECT_FALLBACK")] AllowDirectFallback,
    [EnumValue("JCC_ALLOW_UNSANDBOXED")] AllowUnsandboxed,
    [EnumValue("JCC_ANN_TYPE")] AnnType,
    [EnumValue("JCC_CLUSTER_MAX_CONCURRENCY")] ClusterMaxConcurrency,
    [EnumValue("JCC_CLUSTER_TIMEOUT_SECONDS")] ClusterTimeoutSeconds,
    [EnumValue("JCC_COORDINATOR_MODE")] CoordinatorMode,
    [EnumValue("JCC_EAGER_TOOL_REGISTRATION")] EagerToolRegistration,
    [EnumValue("JCC_EMBEDDING_BACKEND")] EmbeddingBackend,
    [EnumValue("JCC_FAULT_AT")] FaultAt,
    [EnumValue("JCC_FORCE_TTY")] ForceTty,
    [EnumValue("JCC_GH_DEBUG")] GhDebug,
    [EnumValue("JCC_GH_NO_RANGE")] GhNoRange,
    [EnumValue("JCC_GH_PROGRESS")] GhProgress,
    [EnumValue("JCC_GITHUB_API_FALLBACK_URLS")] GithubApiFallbackUrls,
    [EnumValue("JCC_GITHUB_HOST")] GithubHost,
    [EnumValue("JCC_GITHUB_UPLOADS_URL")] GithubUploadsUrl,
    [EnumValue("JCC_IMPROVEMENT_FILE")] ImprovementFile,
    [EnumValue("JCC_LSP_REQUEST_TIMEOUT_SECONDS")] LspRequestTimeoutSeconds,
    [EnumValue("JCC_NO_MOUSE_TRACKING")] NoMouseTracking,
    [EnumValue("JCC_ONNX_MAX_SEQ_LEN")] OnnxMaxSeqLen,
    [EnumValue("JCC_OUTPUT_FORMAT")] OutputFormat,
    [EnumValue("JCC_PAGE_SIZE")] PageSize,
    [EnumValue("JCC_PERMISSION_AUDIT_PATH")] PermissionAuditPath,
    [EnumValue("JCC_PROBE")] Probe,
    [EnumValue("JCC_REMOTE_POLICY_ENDPOINT")] RemotePolicyEndpoint,
    [EnumValue("JCC_REMOTE_POLICY_KEY")] RemotePolicyKey,
    [EnumValue("JCC_REMOTE_TRIGGER_TOKEN")] RemoteTriggerToken,
    [EnumValue("JCC_RESILIENCE_WS_READ_TIMEOUT_MS")] ResilienceWsReadTimeoutMs,
    [EnumValue("JCC_RG_EXE")] RgExe,
    [EnumValue("JCC_SANDBOX_ENABLED")] SandboxEnabled,
    [EnumValue("JCC_SKIP_CODE_INDEX")] SkipCodeIndex,
    [EnumValue("JCC_SUBAGENT_MODEL")] SubagentModel,
    [EnumValue("JCC_TOOL_SELFTEST")] ToolSelftest,
    [EnumValue("JCC_TUI_TAB_STATUS")] TuiTabStatus,
    [EnumValue("JCC_USER_TYPE")] UserType,
    [EnumValue("JCC_USE_POWERSHELL_TOOL")] UsePowershellTool,
    [EnumValue("JCC_WEB_SEARCH_ALLOW_PUBLIC_FALLBACK")] WebSearchAllowPublicFallback,

}

/// <summary>
/// Provider 专属环境变量名枚举
/// </summary>
public enum ProviderEnvVar {
    [EnumValue("OPENAI_API_KEY")] OpenAiApiKey,
    [EnumValue("AZURE_OPENAI_API_KEY")] AzureOpenAiApiKey,
    [EnumValue("AZURE_OPENAI_ENDPOINT")] AzureOpenAiEndpoint,
    [EnumValue("ANTHROPIC_API_KEY")] AnthropicApiKey,
    [EnumValue("AGNES_API_KEY")] AgnesApiKey,
    [EnumValue("DEEPSEEK_API_KEY")] DeepSeekApiKey,
    [EnumValue("SENSENOVA_API_KEY")] SenseNovaApiKey,
    [EnumValue("ZHIPUAI_API_KEY")] ZhipuApiKey,
    [EnumValue("JEV_API_KEY")] JevApiKey,
}