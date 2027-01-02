namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 跨层功能开关标识 — 每项的默认值与正/反环境变量集中由 JccFeatureFlags 维护。
/// <para>
/// 枚举下沉到 Shared 层（DSG076 / ADR 0240）：低层代码可通过
/// <see cref="FeatureFlagCatalog.GetBool(JccFeatureFlag)"/> 使用唯一强类型标记，
/// 不再写开关名字符串；Configuration 层的 JccFeatureFlags 仍提供 *Enabled 便利属性。
/// </para>
/// <para>
/// 只登记「跨层」开关；TUI 显示层局部开关（鼠标追踪 / hover / 点击展开）属渲染宿主配置，
/// 由 NativeTui.Core 的 <c>TuiDisplayFlags</c> 自持，不进本枚举。
/// </para>
/// </summary>
public enum JccFeatureFlag {
    /// <summary>ReAct 循环感知状态（<c>JCC_PERCEPTION</c>，未设置=启用）。</summary>
    Perception,

    /// <summary>显式流程感知面：意图/OS/项目/Git/会话环境切换状态机（<c>JCC_SITUATION_PERCEPTION</c>，未设置=启用；ADR 0237）。</summary>
    SituationPerception,

    /// <summary>后台任务统一感知（<c>JCC_BACKGROUND_PERCEPTION</c>，未设置=启用；DSG078 §9 万物皆后台）。</summary>
    BackgroundPerception,

    /// <summary>独立进程实时感知（<c>JCC_PERCEPTION_DAEMON</c>，未设置=启用；ADR 0244）。</summary>
    PerceptionDaemon,

    /// <summary>客户端心跳看门狗（<c>JCC_PERCEPTION_WATCHDOG</c>，未设置=启用；主进程写心跳文件并投递 heartbeat_stale watch，jccperception 旁观卡死上报，ADR 0269 二期；挂在 Perception 下）。</summary>
    PerceptionWatchdog,

    /// <summary>结构化感知推荐与决策协议（<c>JCC_PERCEPTION_RECOMMENDATIONS</c>，未设置=关闭；DSG078 试点期开关）。</summary>
    PerceptionRecommendations,

    /// <summary>感知台账：评估/投递/决策/执行 JSONL 记录（<c>JCC_PERCEPTION_LEDGER</c>，未设置=启用；DSG078）。</summary>
    PerceptionLedger,

    /// <summary>感知 A/B 实验分流与曝光（<c>JCC_PERCEPTION_EXPERIMENTS</c>，未设置=关闭；DSG078）。</summary>
    PerceptionExperiments,

    /// <summary>D-ToT 确定性前置检查（<c>JCC_DTOT</c>，未设置=启用）。</summary>
    DToT,

    /// <summary>调试日志（<c>JCC_DEBUGLOG</c>，未设置=关闭）。</summary>
    DebugLog,

    /// <summary>后台等待目标身份与摘要分组（<c>JCC_BG_WAIT_TARGET</c>，未设置=启用）。</summary>
    BackgroundWaitTarget,

    /// <summary>后台通知断言/事实压实（<c>JCC_NOTIFY_COMPACT</c>，未设置=启用）。</summary>
    NotifyCompaction,

    /// <summary>编译单一入口：识别下沉 + 后台编译入队 + 同目标合并（<c>JCC_BUILD_SINGLE_ENTRY</c>，未设置=启用）。</summary>
    BuildSingleEntry,

    /// <summary>轮盘辩论发言模式总开关（<c>JCC_TEAM_ROUND_ROBIN</c>，未设置=关闭）。</summary>
    TeamRoundRobin,

    /// <summary>仓库大小写体检（<c>JCC_REPO_CASE_AUDIT</c>，未设置=启用；只读检测，显式 false 才关闭）。</summary>
    RepoCaseAudit,

    /// <summary>删除二阶段确认（<c>JCC_DELETION_CONFIRM</c>，未设置=启用；显式 false 才关闭，fail-safe）。</summary>
    DeletionConfirm,

    /// <summary>删除路径黑名单（<c>JCC_DELETION_PROTECT_SYSTEM_PATHS</c>，未设置=启用；系统盘/Windows/Program Files/用户敏感目录/.git/数据库文件）。</summary>
    DeletionProtectSystemPaths,

    /// <summary>删除优先移入隔离区（<c>JCC_DELETION_SOFT_DELETE</c>，未设置=启用；保留期后再物理清除）。</summary>
    DeletionSoftDelete,

    /// <summary>时长参数单位防错门卫（<c>JCC_DURATION_CONFIRM</c>，未设置=启用；秒/毫秒混淆超阈值时二阶段确认，ADR 0216）。</summary>
    DurationConfirm,

    /// <summary>工具调用生命周期状态机（<c>JCC_TOOL_LIFECYCLE_FSM</c>，未设置=启用；关闭回退旧版分支）。</summary>
    ToolLifecycle,

    /// <summary>所有业务工具后台启动（<c>JCC_ALL_BACKGROUND</c>，未设置=启用；控制面工具仍保持前台）。</summary>
    AllBackground,

    /// <summary>长任务每小时目标复核与停手闸泵送（<c>JCC_LONG_TASK_PUMP</c>，未设置=启用）。</summary>
    LongTaskPump,

    /// <summary>长任务泵仅主代理（<c>JCC_LONG_TASK_PUMP_MAIN_ONLY</c>，未设置=启用；挂在 LongTaskPump 下，关闭时子代理也接收小时泵，ADR 0223）。</summary>
    LongTaskPumpMainOnly,

    /// <summary>后台任务健康看门狗（<c>JCC_TOOL_WATCHDOG</c>，未设置=启用）。</summary>
    ToolWatchdog,

    /// <summary>看门狗只读任务受限自动恢复（<c>JCC_WATCHDOG_AUTO_RECOVERY</c>，未设置=启用；ADR 0225）。</summary>
    ToolWatchdogAutoRecovery,

    /// <summary>启动时后台检查更新（<c>JCC_UPDATE_CHECK</c>，未设置=启用；间隔/自动替换见 settings 的 update 节点）。</summary>
    UpdateCheck,

    /// <summary>GitHub API 动态路由（<c>JCC_GITHUB_API_DYNAMIC_ROUTING</c>，未设置=启用；关闭回退单路由，ADR 0229）。</summary>
    GitHubApiDynamicRouting,

    /// <summary>GitHub API 延迟路由（<c>JCC_GITHUB_API_LATENCY_ROUTING</c>，未设置=启用；按实测延迟排序路由池，ADR 0230）。</summary>
    GitHubApiLatencyRouting,

    /// <summary>工具瞬态失败托管重试（<c>JCC_TOOL_TRANSIENT_RETRY</c>，未设置=启用；DSG066，关闭退回瞬态即终态）。</summary>
    ToolTransientRetry,

    /// <summary>CI 失败日志自动并行落盘（<c>JCC_GH_CI_FAILURE_LOGS</c>，未设置=启用；DSG066 P8）。</summary>
    GhCiFailureLogs,

    /// <summary>工具暴露 override 与首轮 CLI 列表生效（<c>JCC_TOOL_EXPOSURE_OVERRIDE</c>，未设置=启用；DSG068 D7 回退开关）。</summary>
    ToolExposureOverride,

    /// <summary>工具暴露逐工具门控总开关（<c>JCC_TOOL_EXPOSURE_GATE</c>，未设置=启用；关闭回退 DSG068 静态暴露与 DSG084 遗留动态入口，ADR 0266）。</summary>
    ToolExposureGate,

    /// <summary>工具暴露门控-报错条件子开关（<c>JCC_TOOL_EXPOSURE_GATE_ON_ERROR</c>，未设置=启用；挂在 <c>ToolExposureGate</c> 下，ADR 0266）。</summary>
    ToolExposureGateOnError,

    /// <summary>工具暴露门控-时间窗口条件子开关（<c>JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW</c>，未设置=启用；挂在 <c>ToolExposureGate</c> 下，ADR 0266）。</summary>
    ToolExposureGateTimeWindow,

    /// <summary>开机预检总开关（<c>JCC_CLI_PREFLIGHT</c>，未设置=启用；启动时探测一次 CLI 组可用性并缓存为会话级清单）。</summary>
    CliPreflight,

    /// <summary>开机预检-提示词目录子开关（<c>JCC_CLI_PREFLIGHT_PROMPT_CATALOG</c>，未设置=启用；挂在 <c>CliPreflight</c> 下）。</summary>
    CliPreflightPromptCatalog,

    /// <summary>开机预检-命令路径解析子开关（<c>JCC_CLI_PREFLIGHT_EXE_RESOLUTION</c>，未设置=启用；挂在 <c>CliPreflight</c> 下）。</summary>
    CliPreflightExeResolution,

    /// <summary>工具执行结构化 trace（<c>JCC_TOOL_TRACE</c>，未设置=启用；DSG071）。</summary>
    ToolTrace,

    /// <summary>环境事件惰性收件箱（<c>JCC_ENVIRONMENT_INBOX</c>，未设置=启用；DSG071）。</summary>
    EnvironmentInbox,

    /// <summary>Bot 首次提示词追加 personality 偏好段（<c>JCC_BOT_PERSONALITY</c>，未设置=启用；DSG071）。</summary>
    BotPersonality,

    /// <summary>Computer Use 扩展动作总开关（scroll/hold_key/clipboard/select_text/mouse_input，<c>JCC_COMPUTER_USE_EXTENDED</c>，未设置=启用；关闭回退为不暴露这些新工具，TASK343）。</summary>
    ComputerUseExtended,

    /// <summary>光标落点回读校验（<c>JCC_COORDINATE_VERIFY</c>，未设置=启用；关闭跳过 SetCursorPos→GetCursorPos 校验，TASK343）。</summary>
    CoordinateVerify,

    /// <summary>鼠标输入增强（点击/拖拽修饰键、x/y 省略=当前光标、按下/松开在当前光标，<c>JCC_MOUSE_INPUT_EXTENDED</c>，未设置=启用；关闭拒绝修饰键且坐标必填，TASK345）。</summary>
    MouseInputExtended,

/// <summary>子代理 worktree 自动回收总开关（<c>JCC_WORKTREE_AUTO_RECLAIM</c>，未设置=启用；关闭恢复仅显式 worktree_remove 语义，TASK346）。</summary>
    WorktreeAutoReclaim,

    /// <summary>子代理任务自然结束自动回收 worktree（<c>JCC_WORKTREE_RECLAIM_ON_COMPLETE</c>，未设置=启用；关闭不回收，TASK346）。</summary>
    WorktreeReclaimOnComplete,

    /// <summary>会话启动清扫残留临时 worktree（<c>JCC_WORKTREE_RECLAIM_ON_STARTUP</c>，未设置=启用；关闭不扫描，TASK346）。</summary>
    WorktreeReclaimOnStartup,

    /// <summary>Goal 执行总开关（<c>JCC_GOAL_LOOP</c>，未设置=启用；关闭拒绝 /goal 启动）。</summary>
    GoalLoop,

    /// <summary>2K 元记忆固定预算闭环总开关（<c>JCC_META_MEMORY</c>，未设置=启用；关闭保持既有 memory 段与文件工具语义，TASK361）。</summary>
    MetaMemory,

    /// <summary>每回合注入固定预算元记忆（<c>JCC_META_MEMORY_INJECT</c>，未设置=启用；关闭回退 MemorySection 既有双路径无上限读取，TASK361）。</summary>
    MetaMemoryInject,

    /// <summary>LLM 专用写元记忆工具 memory_meta_write（<c>JCC_META_MEMORY_WRITE_TOOL</c>，未设置=启用；关闭时工具拒绝写入，TASK361）。</summary>
    MetaMemoryWriteTool,

    /// <summary>写入防御链拦截通用文件工具写元记忆路径（<c>JCC_META_MEMORY_WRITE_GUARD</c>，未设置=启用；关闭不拦截，TASK361）。</summary>
    MetaMemoryWriteGuard,

    /// <summary>项目记忆索引+主题分层（<c>JCC_META_MEMORY_TOPIC_LAYERS</c>，未设置=启用；关闭回退扁平 .jcc/MEMORY.md 全文模式，ADR 0249）。</summary>
    MetaMemoryTopicLayers,

    /// <summary>记忆时效提示总开关（<c>JCC_MEMORY_FRESHNESS</c>，未设置=启用；关闭回退改造前无提示语义，ADR 0251）。</summary>
    MemoryFreshness,

    /// <summary>统一中文记忆时效提示（<c>JCC_MEMORY_FRESHNESS_PROMPT_NOTICE</c>，未设置=启用；关闭回退既有英文提示，ADR 0251）。</summary>
    MemoryFreshnessPromptNotice,

    /// <summary>UTC 日历口径总开关（<c>JCC_UTC_DATE_LEDGER</c>，未设置=启用；关闭回退改造前的本地日期与双读时钟口径，ADR 0268）。</summary>
    UtcDateLedger,

    /// <summary>环境节日期行 UTC 与本地日期双标注（<c>JCC_UTC_DATE_LINE_DUAL</c>，未设置=启用；挂在 UtcDateLedger 下，关闭回退只输出本地日期，ADR 0268）。</summary>
    UtcDateLineDual,

    /// <summary>每日日志时间锚定 UTC（<c>JCC_UTC_DAILY_LOG_ANCHOR</c>，未设置=启用；挂在 UtcDateLedger 下，关闭回退双读时钟与无 UTC 标记标题，ADR 0268）。</summary>
    UtcDailyLogAnchor,

    /// <summary>记忆时效天数按 UTC 日历日差（<c>JCC_UTC_FRESHNESS_CALENDAR_DAYS</c>，未设置=启用；挂在 UtcDateLedger 下，关闭回退按经过 24 小时向下取整，ADR 0268）。</summary>
    UtcFreshnessCalendarDays,

    /// <summary>记忆模块接线修复总开关（<c>JCC_MEMORY_WIRING</c>，未设置=启用；关闭回退修复前各接入点语义，TASK360）。</summary>
    MemoryWiring,

    /// <summary>remember 技能改用 memory_meta_write 并携带结构化参数（<c>JCC_MEMORY_WIRING_REMEMBER_SKILL</c>，未设置=启用；关闭回退旧技能定义，TASK360）。</summary>
    MemoryWiringRememberSkill,

    /// <summary>Post-sampling 回调从 DI 自动注册到管理器（<c>JCC_MEMORY_WIRING_POST_SAMPLING</c>，未设置=启用；关闭不自动注册，TASK360）。</summary>
    MemoryWiringPostSampling,

    /// <summary>ExtractMemories 子代理改为合并写入规范元记忆（<c>JCC_MEMORY_WIRING_EXTRACT_META</c>，未设置=启用；关闭回退 .jcc/memory 主题文件模式，TASK360）。</summary>
    MemoryWiringExtractMeta,

    /// <summary>/memory 命令与 MemoryPaths 统一到 memdir 实际目录并展示元记忆（<c>JCC_MEMORY_WIRING_MEMORY_COMMAND</c>，未设置=启用；关闭回退旧目录展示，TASK360）。</summary>
    MemoryWiringMemoryCommand,

    /// <summary>Dream 整合结果落盘到规范元记忆（<c>JCC_MEMORY_WIRING_DREAM_PERSIST</c>，未设置=启用；关闭只记录 DreamTurn 不落盘，TASK360）。</summary>
    MemoryWiringDreamPersist,

    /// <summary>沙箱执行超时兜底防护总开关（<c>JCC_SANDBOX_TIMEOUT_GUARD</c>，未设置=启用；关闭回退改造前「超时只告知不兜底」，TASK366）。</summary>
    SandboxTimeoutGuard,

    /// <summary>沙箱超时后无人决策自动终止（<c>JCC_SANDBOX_TIMEOUT_AUTO_STOP</c>，未设置=启用；挂在 SandboxTimeoutGuard 下，关闭则超时后一直等 AI 决策，TASK366）。</summary>
    SandboxTimeoutAutoStop,

    /// <summary>后台任务运行时长预算总开关（<c>JCC_TOOL_TASK_BUDGET</c>，未设置=启用；关闭后摘要不再带预算提示，TASK366）。</summary>
    ToolTaskBudget,

    /// <summary>后台任务接近预算软提示（<c>JCC_TOOL_TASK_BUDGET_NOTICE</c>，未设置=启用；挂在 ToolTaskBudget 下，关闭只记预算不注入提示，TASK366）。</summary>
    ToolTaskBudgetNotice,
    /// <summary>蜂群编队总开关（<c>JCC_SWARM_FORMATION</c>，默认关闭；关闭时 7 个 swarm_* 工具 fail-closed，DSG080）。</summary>
    SwarmFormation,

    /// <summary>蜂群影子模式（<c>JCC_SWARM_FORMATION_SHADOW</c>，默认启用；只校验并落 Shadow 记录，不跑蜂不发终态事件，DSG080）。</summary>
    SwarmFormationShadow,

    /// <summary>蜂群工具与角色隔离守卫（<c>JCC_SWARM_FORMATION_ROLE_ISOLATION</c>，默认启用；关闭回退旧行为，DSG080）。</summary>
    SwarmFormationRoleIsolation,

    /// <summary>蜜蜂禁编译守卫（<c>JCC_SWARM_FORMATION_BEE_BUILD_DENY</c>，默认启用；关闭回退旧行为，DSG080）。</summary>
    SwarmFormationBeeBuildDeny,

    /// <summary>蜂群模型透传（<c>JCC_SWARM_FORMATION_MODEL</c>，默认关闭；开启后 spec/节点 model 生效，DSG080）。</summary>
    SwarmFormationModel,

    /// <summary>蜂群快照推送到 TUI 蜂群卡片（<c>JCC_SWARM_FORMATION_TUI_SNAPSHOT</c>，默认启用；关闭后回合结束边界不推送蜂群树）。</summary>
    SwarmFormationTuiSnapshot,

    /// <summary>统一澄清模块总开关（<c>JCC_UNIFIED_CLARIFICATION</c>，未设置=启用；开启后 /ask 与 /goal 共用同一份澄清契约，关闭回退两侧旧提示词，TASK368）。</summary>
    UnifiedClarification,

    /// <summary>澄清总结附实现路径图（<c>JCC_CLARIFICATION_PATH_DIAGRAM</c>，未设置=启用；挂在 UnifiedClarification 下，关闭只保留统一澄清问答不出图，TASK368）。</summary>
    ClarificationPathDiagram,

    /// <summary>澄清先查现状、给架构建议、从用法倒推验收并要求回答自明（<c>JCC_CLARIFICATION_ARCHITECTURE_ADVICE</c>，未设置=启用；挂在 UnifiedClarification 下，关闭保持 TASK368 的统一澄清契约不变，TASK369）。</summary>
    ClarificationArchitectureAdvice,

    /// <summary>全前台执行方案总开关（<c>JCC_ALL_FOREGROUND</c>，默认关闭；与 AllBackground 互为实验臂，开启后模型可见的工具与子代理同步执行并直接返回结果，ADR 0253）。</summary>
    AllForeground,

    /// <summary>全前台-工具域子开关（<c>JCC_ALL_FOREGROUND_TOOLS</c>，默认启用；挂在 AllForeground 下，关闭回退 AllBackground 分流，ADR 0253）。</summary>
    AllForegroundTools,

    /// <summary>全前台-子代理域子开关（<c>JCC_ALL_FOREGROUND_SUBAGENTS</c>，默认启用；挂在 AllForeground 下，关闭回退子代理默认后台，ADR 0253）。</summary>
    AllForegroundSubagents,

    /// <summary>人性化登录引导总开关（<c>JCC_LOGIN_GUIDE</c>，默认启用；关闭回退原 /login 与 GUI 无引导面板）。</summary>
    LoginGuide,

    /// <summary>登录引导打开供应商注册页（<c>JCC_LOGIN_GUIDE_OPEN_BROWSER</c>，默认启用；挂在 LoginGuide 下，关闭后只展示网址）。</summary>
    LoginGuideOpenBrowser,

    /// <summary>自定义供应商总开关（<c>JCC_CUSTOM_VENDOR</c>，默认启用；关闭后隐藏 TUI/GUI 自定义供应商入口）。</summary>
    CustomVendor,

    /// <summary>自定义供应商连接测试（<c>JCC_CUSTOM_VENDOR_TEST</c>，默认启用；挂在 CustomVendor 下，关闭后不发起探测）。</summary>
    CustomVendorTestConnection,

    /// <summary>上下文交接总开关（<c>JCC_CONTEXT_HANDOFF</c>，默认关闭；关闭时逐位走现有渐进式压缩，DSG082）。</summary>
    ContextHandoff,

    /// <summary>上下文交接影子模式（<c>JCC_CONTEXT_HANDOFF_SHADOW</c>，默认启用；挂在 ContextHandoff 下，只写交接文档与台账、不切窗口，DSG082）。</summary>
    ContextHandoffShadow,

    /// <summary>上下文交接档案检索（<c>JCC_CONTEXT_HANDOFF_HISTORY_SEARCH</c>，默认启用；挂在 ContextHandoff 下，关闭时不暴露 recall_history 工具做消融，DSG082）。</summary>
    ContextHandoffHistorySearch,

/// <summary>提示词工作流倒置总开关（<c>JCC_PROMPT_WORKFLOW_INVERTED</c>，默认关闭；关闭时按 sections.yaml 默认顺序与原文案输出，ADR 0257）。</summary>
    PromptWorkflowInverted,

    /// <summary>提示词工作流倒置-顺序子开关（<c>JCC_PROMPT_WORKFLOW_INVERTED_ORDER</c>，默认启用；挂在 PromptWorkflowInverted 下，开启后按 acceptance_first 装配清单重排静态段，ADR 0257）。</summary>
    PromptWorkflowInvertedOrder,

    /// <summary>提示词工作流倒置-文案子开关（<c>JCC_PROMPT_WORKFLOW_INVERTED_CONTENT</c>，默认启用；挂在 PromptWorkflowInverted 下，开启后输出 acceptance_first 新段，关闭只保留纯顺序对比，ADR 0257）。</summary>
    PromptWorkflowInvertedContent,

    /// <summary>用户工程防污染总开关（<c>JCC_PROJECT_FOOTPRINT_GUARD</c>，默认启用；关闭后四项防污染子开关全部回退旧行为，ADR 0258）。</summary>
    ProjectFootprintGuard,

    /// <summary>项目足迹本地排除（<c>JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE</c>，默认启用；挂在 ProjectFootprintGuard 下，开启后把 .jcc/ 写入 git 本地 info/exclude，ADR 0258）。</summary>
    ProjectFootprintGitExclude,

    /// <summary>commit/PR AI 署名守卫（<c>JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD</c>，默认启用；挂在 ProjectFootprintGuard 下，开启后拒绝/剥离 AI 署名行，ADR 0258）。</summary>
    ProjectFootprintAttributionGuard,

    /// <summary>worktree hooksPath 收敛（<c>JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS</c>，默认启用；挂在 ProjectFootprintGuard 下，开启后不再向用户仓库共享 git 配置写入 core.hooksPath，ADR 0258）。</summary>
    ProjectFootprintWorktreeHooks,

    /// <summary>git_commit 约束回显拦截（<c>JCC_PROJECT_FOOTPRINT_COMMIT_CONSTRAINT_HIDING</c>，默认启用；挂在 ProjectFootprintGuard 下，开启后拒绝把元指令/规则约束写进 commit 消息，FIX021）。</summary>
    ProjectFootprintCommitConstraintHiding,

    /// <summary>审核闭环收敛总开关（<c>JCC_REVIEW_CONVERGENCE</c>，默认启用；关闭回退旧单发审查与旧闸门行为，ADR 0261，TASK382）。</summary>
    ReviewConvergence,

    /// <summary>审核闭环收敛-单入口工作流子开关（<c>JCC_REVIEW_CONVERGENCE_WORKFLOW</c>，默认启用；挂在 ReviewConvergence 下，关闭只做护栏、/review 旧单发，ADR 0261，TASK382）。</summary>
    ReviewConvergenceWorkflow,

    /// <summary>通用用户配置中心总开关（<c>JCC_UNIFIED_CONFIG_CENTER</c>，默认启用；关闭后 TUI/GUI 隐藏共享配置引导入口，ADR 0262）。</summary>
    UnifiedConfigCenter,

    /// <summary>通用用户配置中心打开配置文件子开关（<c>JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT</c>，默认启用；挂在 UnifiedConfigCenter 下，关闭后只展示 settings.yml 路径不调系统默认程序，ADR 0262）。</summary>
    UnifiedConfigCenterOpenDocument,

    /// <summary>技能目录统一化总开关（<c>JCC_SKILL_CATALOG</c>，默认启用；关闭回退旧 /skills 行为、不加载内置技能文件与用户技能目录，TASK383）。</summary>
    SkillCatalog,

    /// <summary>技能名相近建议子开关（<c>JCC_SKILL_CATALOG_SUGGESTIONS</c>，默认启用；挂在 SkillCatalog 下，关闭时未知技能只报错不给建议，TASK383）。</summary>
    SkillCatalogSuggestions,

    /// <summary>技能标签发现子开关（<c>JCC_SKILL_TAG_DISCOVERY</c>，默认启用；挂在 SkillCatalog 下，关闭时 /skills 不识别 --tags/--tag、搜索键不含标签，ADR 0263）。</summary>
    SkillTagDiscovery,

    /// <summary>技能列表分页与搜索子开关（<c>JCC_SKILL_LISTING_PAGING</c>，默认启用；挂在 SkillCatalog 下，关闭回退 TASK384 全量输出行为，ADR 0264）。</summary>
    SkillListingPaging,

    /// <summary>AI 主动斜杠命令总开关（<c>JCC_AI_SLASH_INVOKE</c>，默认关闭；开启后模型可见通用入口 slash_call，DSG084）。</summary>
    AiSlashInvoke,

    /// <summary>AI 主动斜杠命令影子模式（<c>JCC_AI_SLASH_INVOKE_SHADOW</c>，默认启用；挂在 AiSlashInvoke 下，只落调用意图台账不执行，DSG084）。</summary>
    AiSlashInvokeShadow,

    /// <summary>AI 主动斜杠命令压缩白名单（<c>JCC_AI_SLASH_INVOKE_COMPACT</c>，默认启用；挂在 AiSlashInvoke 下，关闭时拒绝 compact，DSG084）。</summary>
    AiSlashInvokeCompact,

    /// <summary>MapReduce 上下文折叠总开关（<c>JCC_CONTEXT_MAP_FOLD</c>，默认关闭；开启后压缩走分块 map → reduce → map 索引，DSG084）。</summary>
    ContextMapFold,

    /// <summary>MapReduce 上下文折叠影子模式（<c>JCC_CONTEXT_MAP_FOLD_SHADOW</c>，默认启用；挂在 ContextMapFold 下，只写索引与台账不切窗口，DSG084）。</summary>
    ContextMapFoldShadow,

    /// <summary>上下文地图按需检索（<c>JCC_CONTEXT_MAP_RETRIEVAL</c>，默认启用；挂在 ContextMapFold 下，正式臂注入指针并允许 recall_map 按需发现，DSG084）。</summary>
    ContextMapRetrieval,

    /// <summary>工具目录基础工具统一入口总开关（<c>JCC_TOOL_CATALOG_UNIFIED</c>，默认启用；开启后 read/write/edit/bash 可通过 jcc tool call/find/help 统一发现与调用，关闭回退旧行为，ADR 0265）。</summary>
    ToolCatalogUnified,

    /// <summary>工具目录相近名建议子开关（<c>JCC_TOOL_CATALOG_SUGGESTIONS</c>，默认启用；挂在 ToolCatalogUnified 下，关闭时未知工具/错分组只报错不给相近建议，ADR 0265）。</summary>
    ToolCatalogSuggestions,

    /// <summary>REVIEW.md 审查规则文件总开关（<c>JCC_REVIEW_MD_INSTRUCTIONS</c>，默认关闭；开启后 /review 注入仓库根与变更目录的 REVIEW.md，对齐 Claude Code 2.1.333/2.1.334）。</summary>
    ReviewMdInstructions,

    /// <summary>REVIEW.md 仓库根规则子开关（<c>JCC_REVIEW_MD_BASE</c>，默认启用；挂在 ReviewMdInstructions 下，关闭时不收仓库根规则）。</summary>
    ReviewMdBase,

    /// <summary>REVIEW.md 目录级规则子开关（<c>JCC_REVIEW_MD_NESTED</c>，默认启用；挂在 ReviewMdInstructions 下，关闭时不收变更目录规则）。</summary>
    ReviewMdNested,

    /// <summary>会话任务总览总开关（<c>JCC_TASKS_OVERVIEW_UNIFIED</c>，默认关闭；开启后 /tasks list 汇总目标/定时任务/对话分支，对齐 Claude Code 2.1.329）。</summary>
    TasksOverviewUnified,

    /// <summary>会话任务总览-目标子开关（<c>JCC_TASKS_OVERVIEW_GOAL</c>，默认启用；挂在 TasksOverviewUnified 下）。</summary>
    TasksOverviewGoal,

    /// <summary>会话任务总览-定时子开关（<c>JCC_TASKS_OVERVIEW_CRON</c>，默认启用；挂在 TasksOverviewUnified 下）。</summary>
    TasksOverviewCron,

    /// <summary>会话任务总览-分支子开关（<c>JCC_TASKS_OVERVIEW_FORK</c>，默认启用；挂在 TasksOverviewUnified 下）。</summary>
    TasksOverviewFork,

    /// <summary>项目记忆索引加载上限告警总开关（<c>JCC_MEMORY_INDEX_CAP_WARNING</c>，默认关闭；开启后 MEMORY.md 超 200 行 / 25KB 时启动告警，对齐 Claude Code 2.1.354）。</summary>
    MemoryIndexCapWarning,

    /// <summary>项目记忆索引加载上限-/status 行子开关（<c>JCC_MEMORY_INDEX_CAP_PANEL</c>，默认启用；挂在 MemoryIndexCapWarning 下）。</summary>
    MemoryIndexCapPanel,

    /// <summary>分支栈审查与 PR 评论总开关（<c>JCC_REVIEW_STACK_COMMENT</c>，默认关闭；开启后 /review 支持 --stack 分支栈逐层审查与 --comment 发 PR 评论，对齐 Claude Code 2.1.352）。</summary>
    ReviewStackComment,

    /// <summary>分支栈审查子开关（<c>JCC_REVIEW_STACK_CHAIN</c>，默认启用；挂在 ReviewStackComment 下，关闭时 --stack 不生效）。</summary>
    ReviewStackChain,

    /// <summary>PR 评论子开关（<c>JCC_REVIEW_COMMENT_POST</c>，默认启用；挂在 ReviewStackComment 下，关闭时 --comment 不生效）。</summary>
    ReviewCommentPost,

    /// <summary>审查评测构建总开关（<c>JCC_EVAL_BUILDER</c>，默认关闭；开启后 /eval-builder 在历史 PR 上对比 REVIEW.md 改动前后的审查结果，对齐 Claude Code 2.1.347）。</summary>
    EvalBuilder,

    /// <summary>审查评测-历史 PR 采样子开关（<c>JCC_EVAL_BUILDER_HISTORY</c>，默认启用；挂在 EvalBuilder 下，关闭时不调用 gh 采样历史 PR）。</summary>
    EvalBuilderHistory,

    /// <summary>审查评测-基线 REVIEW.md 子开关（<c>JCC_EVAL_BUILDER_BASELINE</c>，默认启用；挂在 EvalBuilder 下，关闭时不把仓库根 REVIEW.md 注入提示词）。</summary>
    EvalBuilderBaseline,

    /// <summary>插件 git 安装总开关（<c>JCC_PLUGIN_GIT_INSTALL</c>，默认关闭；开启后 /plugin install 支持 git 地址 / owner/repo 简写 / URL 克隆安装，对齐 Claude Code 2.1.337）。</summary>
    PluginGitInstall,

    /// <summary>插件 git 安装-克隆子开关（<c>JCC_PLUGIN_GIT_INSTALL_CLONE</c>，默认启用；挂在 PluginGitInstall 下，关闭时 git 来源按本地路径处理）。</summary>
    PluginGitInstallClone,

    /// <summary>插件 git 安装-plugin.yaml 检查子开关（<c>JCC_PLUGIN_GIT_INSTALL_MANIFEST</c>，默认启用；挂在 PluginGitInstall 下，关闭时克隆后不检查 plugin.yaml）。</summary>
    PluginGitInstallManifest,

    /// <summary>插件清单工具总开关（<c>JCC_PLUGIN_MANIFEST_TOOLS</c>，默认关闭；开启后 /plugin validate、optional-dependencies 检查与 plugins.redirects 生效，对齐 Claude Code 2.1.331~352）。</summary>
    PluginManifestTools,

    /// <summary>插件清单校验子开关（<c>JCC_PLUGIN_VALIDATE</c>，默认启用；挂在 PluginManifestTools 下，关闭时 /plugin validate 不执行）。</summary>
    PluginValidate,

    /// <summary>插件可选依赖检查子开关（<c>JCC_PLUGIN_OPTIONAL_DEPS</c>，默认启用；挂在 PluginManifestTools 下，关闭时校验跳过 optional-dependencies）。</summary>
    PluginOptionalDeps,

    /// <summary>插件重定向子开关（<c>JCC_PLUGIN_REDIRECTS</c>，默认启用；挂在 PluginManifestTools 下，关闭时 plugins.redirects 不生效）。</summary>
    PluginRedirects,

    /// <summary>MCP add --web 总开关（<c>JCC_MCP_ADD_WEB</c>，默认关闭；开启后 /mcp add &lt;name&gt; &lt;url&gt; --web 按远端 web 连接器添加，对齐 Claude Code 2.1.335）。</summary>
    McpAddWeb,

    /// <summary>MCP add --web 自动 http 传输子开关（<c>JCC_MCP_ADD_WEB_AUTO</c>，默认启用；挂在 McpAddWeb 下，未给 -t 时自动补 -t http）。</summary>
    McpAddWebAuto,

    /// <summary>MCP add --web 地址校验子开关（<c>JCC_MCP_ADD_WEB_CHECK</c>，默认启用；挂在 McpAddWeb 下，校验地址为 http/https 且不与 stdio 同用）。</summary>
    McpAddWebCheck,

    /// <summary>MCP 长时任务总开关（<c>JCC_MCP_TASKS</c>，默认关闭；开启后握手声明 tasks 能力并在 tools/call 返回任务时轮询 tasks/get → tasks/result，对齐 Claude Code MCP tasks）。</summary>
    McpTasks,

    /// <summary>MCP 长时任务-能力声明子开关（<c>JCC_MCP_TASKS_CAPABILITY</c>，默认启用；挂在 McpTasks 下，关闭时 initialize 不声明 tasks 能力）。</summary>
    McpTasksCapability,

    /// <summary>MCP 长时任务-跟随轮询子开关（<c>JCC_MCP_TASKS_FOLLOW</c>，默认启用；挂在 McpTasks 下，关闭时任务型 tools/call 结果按普通结果反序列化）。</summary>
    McpTasksFollow,

    /// <summary>MCP 服务器技能总开关（<c>JCC_MCP_SERVER_SKILLS</c>，默认关闭；开启后 /skills 列出 MCP 服务器经 skills/list 发布的技能，名称 server:skill，对齐 Claude Code 2.1.332）。</summary>
    McpServerSkills,

    /// <summary>MCP 服务器技能-读取子开关（<c>JCC_MCP_SERVER_SKILLS_READ</c>，默认启用；挂在 McpServerSkills 下，关闭时只按 skills/list 展示名称与描述，不读取 SKILL.md）。</summary>
    McpServerSkillsRead,

    /// <summary>MCP 工具调用认证提示总开关（<c>JCC_MCP_SIGN_IN_PROMPT</c>，默认关闭；开启后 tools/call 返回认证挑战时给出可操作的登录提示，对齐 Claude Code 2.1.349）。</summary>
    McpSignInPrompt,

    /// <summary>MCP 工具调用认证提示-文案子开关（<c>JCC_MCP_SIGN_IN_PROMPT_HINT</c>，默认启用；挂在 McpSignInPrompt 下，关闭时认证挑战按普通错误结果返回）。</summary>
    McpSignInPromptHint,

    /// <summary>MCP 事件订阅总开关（<c>JCC_MCP_EVENTS</c>，默认关闭；开启后 /mcp events 可列事件与订阅 webhook，MCP Events 扩展 SEP-3415，对齐 Claude Code 2.1.349）。</summary>
    McpEvents,

    /// <summary>MCP 事件订阅-订阅子开关（<c>JCC_MCP_EVENTS_SUBSCRIBE</c>，默认启用；挂在 McpEvents 下，关闭时 /mcp events 只能列事件定义不能发起订阅）。</summary>
    McpEventsSubscribe,

    /// <summary>回合中断 Hook 总开关（<c>JCC_INTERRUPT_HOOK</c>，默认关闭；开启后回合被取消时派发 Interrupt hook 事件，对齐 Claude Code 2.1.335）。</summary>
    InterruptHook,

    /// <summary>回合中断 Hook-来源子开关（<c>JCC_INTERRUPT_HOOK_REASON</c>，默认启用；挂在 InterruptHook 下，关闭时载荷只含 sessionId 不带 source/reason）。</summary>
    InterruptHookReason,

    /// <summary>技能内联 Shell 命令 Hook 总开关（<c>JCC_PRE_SKILL_INLINE_HOOK</c>，默认关闭；开启后技能 / 命令加载时派发 PreSkillShellCommand hook 判定内联命令，对齐 Claude Code 2.1.332）。</summary>
    PreSkillInlineHook,

    /// <summary>技能内联 Shell 命令 Hook-剥离子开关（<c>JCC_PRE_SKILL_INLINE_HOOK_STRIP</c>，默认启用；挂在 PreSkillInlineHook 下，关闭时 hook 拒绝只记消息不从正文剥离命令）。</summary>
    PreSkillInlineHookStrip,

    /// <summary>UserPromptSubmit Hook 上下文总开关（<c>JCC_USER_PROMPT_SUBMIT_CONTEXT</c>，默认关闭；开启后 UserPromptSubmit 载荷附 attachments / model / context_window，对齐 Claude Code 2.1.348 / 2.1.345）。</summary>
    UserPromptSubmitContext,

    /// <summary>UserPromptSubmit Hook-附件子开关（<c>JCC_USER_PROMPT_SUBMIT_ATTACHMENTS</c>，默认启用；挂在 UserPromptSubmitContext 下，开启时载荷带 attachments）。</summary>
    UserPromptSubmitAttachments,

    /// <summary>UserPromptSubmit Hook-运行上下文子开关（<c>JCC_USER_PROMPT_SUBMIT_RUNTIME</c>，默认启用；挂在 UserPromptSubmitContext 下，开启时载荷带 model 与 context_window）。</summary>
    UserPromptSubmitRuntime,

    /// <summary>钩子失败阻断总开关（<c>JCC_HOOK_FAILURE_BLOCK</c>，默认关闭；开启后声明了 onFailure: block 的钩子执行失败时升格为阻断，拒绝本次工具执行，对齐 Codex 0.173 / Claude Code 2.1.317）。</summary>
    HookFailureBlock,

    /// <summary>钩子失败阻断-详情子开关（<c>JCC_HOOK_FAILURE_BLOCK_DETAIL</c>，默认启用；挂在 HookFailureBlock 下，开启时阻断消息带钩子显示名与原始失败原因，关闭时用固定短文案）。</summary>
    HookFailureBlockDetail,

    /// <summary>工作流断点恢复总开关（<c>JCC_WORKFLOW_RESUME</c>，默认关闭；开启后 /workflows resume &lt;name&gt; 按快照跳过已完成步骤、从失败或被中止的步骤继续，对齐 Claude Code 2.1.345）。</summary>
    WorkflowResume,

    /// <summary>工作流断点恢复-报告子开关（<c>JCC_WORKFLOW_RESUME_REPORT</c>，默认启用；挂在 WorkflowResume 下，开启时恢复前输出已完成步数与下一步，关闭时不输出直接续跑）。</summary>
    WorkflowResumeReport,

    /// <summary>概括到此总开关（<c>JCC_REWIND_SUMMARIZE</c>，默认关闭；开启后 /rewind summarize &lt;n&gt; 把前 n 条消息概括为摘要并原样保留其后的消息，对齐 Claude Code /rewind 的 Summarize up to here）。</summary>
    RewindSummarize,

    /// <summary>概括到此-回执子开关（<c>JCC_REWIND_SUMMARIZE_REPORT</c>，默认启用；挂在 RewindSummarize 下，开启时回执输出概括条数与保留条数，关闭时只输出简短提示）。</summary>
    RewindSummarizeReport,

    /// <summary>模型选择器搜索框总开关（<c>JCC_PICKER_SEARCH</c>，默认关闭；开启后 /model 交互选择器在可选模型数超过阈值（默认 25）时显示搜索框，按关键字实时过滤模型，对齐 Claude Code 2.1.334）。</summary>
    PickerSearch,

    /// <summary>模型选择器搜索框-提示子开关（<c>JCC_PICKER_SEARCH_HINT</c>，默认启用；挂在 PickerSearch 下，开启时搜索行显示匹配计数并在无匹配时给出提示，关闭时只显示搜索行与过滤结果）。</summary>
    PickerSearchHint,

    /// <summary>沙箱细粒度配置总开关（<c>JCC_SANDBOX_FINE_CONFIG</c>，默认关闭；开启后消费 sandbox.filesystem.ask / sandbox.network.allowLocalPorts / sandbox.allowNewRepositories 三个细粒度键，对齐 Claude Code 2.1.346 / 2.1.352 / 2.1.354）。</summary>
    SandboxFineConfig,

    /// <summary>沙箱细粒度配置-询问确认子开关（<c>JCC_SANDBOX_ASK_CONFIRM</c>，默认启用；挂在 SandboxFineConfig 下，开启时引用 sandbox.filesystem.ask 路径的沙箱内命令取消自动免确认并转用户确认提示）。</summary>
    SandboxAskConfirm,

    /// <summary>CLI 模型参数总开关（<c>JCC_CLI_TUNING_PARAMS</c>，默认关闭；开启后 --effort 经 JCC_EFFORT_LEVEL 覆盖推理力度，--verbosity 经 JCC_VERBOSITY 写入请求，对齐 Codex 0.180 codex exec 的 --effort / --verbosity / --reasoning-summary）。</summary>
    CliTuningParams,

    /// <summary>CLI 模型参数-推理摘要子开关（<c>JCC_CLI_TUNING_SUMMARY</c>，默认启用；挂在 CliTuningParams 下，开启时 --reasoning-summary 经 JCC_REASONING_SUMMARY 写入 Responses 请求 reasoning.summary，关闭时忽略该参数）。</summary>
    CliTuningSummary,

    /// <summary>月度花费读总开关（<c>JCC_MONTHLY_SPEND</c>，默认关闭；开启后 /status 概览显示当月花费与月限额使用率，对齐 Codex 0.178）。</summary>
    MonthlySpend,

    /// <summary>月度花费警告子开关（<c>JCC_MONTHLY_SPEND_ALERTS</c>，默认启用；挂在 MonthlySpend 下，开启时当月花费达到月限额 70% / 85% 时输出告警行）。</summary>
    MonthlySpendAlerts,

    /// <summary>斜杠命令参数补全总开关（<c>JCC_SLASH_ARG_COMPLETION</c>，默认关闭；开启后 TUI 斜杠命令支持别名解析、二级/多 token 参数与动态值域补全，对齐 Claude Code 2.1.335 / Codex 0.172）。</summary>
    SlashArgCompletion,

    /// <summary>斜杠命令参数补全-回车按原文执行子开关（<c>JCC_SLASH_ARG_ENTER_TYPED</c>，默认启用；挂在 SlashArgCompletion 下，开启时参数建议激活下 Enter 提交输入原文，仅方向键选中某行后 Enter 才接受该行）。</summary>
    SlashArgEnterTyped,

    /// <summary>提示词输入区撤销重做总开关（<c>JCC_COMPOSER_UNDO_REDO</c>，默认关闭；开启后非 Vim 输入区 Ctrl+Shift+Z 重做，撤销/重做恢复大段粘贴与图片附件，对齐 Codex 0.171）。</summary>
    ComposerUndoRedo,

    /// <summary>输入区撤销重做-附件恢复子开关（<c>JCC_COMPOSER_UNDO_ATTACHMENTS</c>，默认启用；挂在 ComposerUndoRedo 下）。</summary>
    ComposerUndoAttachments,

    /// <summary>Vim 输入模式扩展键总开关（<c>JCC_VIM_EXTRA_BINDINGS</c>，默认关闭；开启后 NORMAL 模式支持 X 删除前字符、S 替换整行进入插入，对齐 Codex 0.177）。</summary>
    VimExtraBindings,

    /// <summary>Vim 扩展键-重做子开关（<c>JCC_VIM_REDO_KEY</c>，默认启用；挂在 VimExtraBindings 下，开启时 NORMAL 模式 Ctrl+R 重做）。</summary>
    VimRedoKey,

    /// <summary>TUI 专注模式总开关（<c>JCC_TUI_FOCUS</c>，默认关闭；开启后 Ctrl+X o 隐藏辅助面板聚焦对话并保留输入草稿，对齐 Codex 0.179）。</summary>
    TuiFocus,

    /// <summary>TUI 专注模式-隐藏辅助面板子开关（<c>JCC_TUI_FOCUS_HIDE_PANELS</c>，默认启用；挂在 TuiFocus 下）。</summary>
    TuiFocusHidePanels,

    /// <summary>企业托管设置总开关（<c>JCC_MANAGED_POLICY_SETTINGS</c>，默认关闭；开启后读取 managed-settings 的 customHeadersHelper 与 lockedEffortLevel 策略）。</summary>
    ManagedPolicySettings,

    /// <summary>企业托管设置-动态请求头子开关（<c>JCC_MANAGED_CUSTOM_HEADERS</c>，默认启用；挂在 ManagedPolicySettings 下）。</summary>
    ManagedCustomHeaders,

    /// <summary>企业托管设置-锁定推理力度子开关（<c>JCC_MANAGED_LOCKED_EFFORT</c>，默认启用；挂在 ManagedPolicySettings 下）。</summary>
    ManagedLockedEffort,

    /// <summary>TUI transcript 选择模式总开关（<c>JCC_TUI_TRANSCRIPT_SELECT</c>，默认关闭；开启后 Ctrl+X [ 进入选择模式并支持 Vim 风格选区与 yank）。</summary>
    TuiTranscriptSelect,

    /// <summary>TUI transcript 选择模式-复制子开关（<c>JCC_TUI_TRANSCRIPT_YANK</c>，默认启用；挂在 TuiTranscriptSelect 下）。</summary>
    TuiTranscriptYank,

    /// <summary>TUI 多栏工作区总开关（<c>JCC_TUI_WORKSPACE</c>，默认关闭；开启后主对话右侧可并排展示文件预览与子代理转录）。</summary>
    TuiWorkspace,

    /// <summary>TUI 多栏工作区-文件预览子开关（<c>JCC_TUI_WORKSPACE_PREVIEW</c>，默认启用；挂在 TuiWorkspace 下）。</summary>
    TuiWorkspacePreview,

    /// <summary>TUI 多栏工作区-子代理转录子开关（<c>JCC_TUI_WORKSPACE_SUBAGENT</c>，默认启用；挂在 TuiWorkspace 下）。</summary>
    TuiWorkspaceSubagent,
    /// <summary>/diff 多仓库标签行子开关（<c>JCC_DIFF_MULTI_REPO_LABEL</c>，默认启用；挂在 DiffMultiRepo 下，开启后为 Repo 来源渲染仓库标签行，关闭只隐藏标签行、Repo 来源 tab 与按仓库取 diff 仍生效）。</summary>
    DiffMultiRepoLabel,
    /// <summary>/diff 多仓库标签页总开关（<c>JCC_DIFF_MULTI_REPO</c>，默认关闭；开启后交互式 /diff 为附加目录中的其它 Git 仓库生成来源 tab，按对应仓库目录取 diff；关闭保持旧版来源集合与渲染逐字一致）。</summary>
    DiffMultiRepo,
    /// <summary>保留首条用户消息时是否跳过既往压缩摘要消息（<c>JCC_COMPACT_KEEP_FIRST_USER_SKIP_SUMMARY</c>，总开关 CompactKeepFirstUser 下；默认开启跳过摘要；关闭时摘要消息也可作为置顶候选）。</summary>
    CompactKeepFirstUserSkipSummary,
    /// <summary>/config list 分组折叠视图「查看完整清单: /config list all」提示行（<c>JCC_CONFIG_LIST_FOLD_HINT</c>，默认启用；挂在 ConfigListFold 下；关闭时分组视图不输出该提示行）。</summary>
    ConfigListFoldHint,
    /// <summary>压缩切窗后保留首条用户消息（<c>JCC_COMPACT_KEEP_FIRST_USER</c>，默认关闭；开启后 handoff/MapReduce 切窗置顶保留最早一条合格用户文本消息，跳过空文本与既往压缩摘要）。</summary>
    CompactKeepFirstUser,
    /// <summary>/config list 已知配置项分组折叠密度（<c>JCC_CONFIG_LIST_FOLD</c>，默认关闭；开启后 /config list 按前缀分组折叠，/config list all 展开完整清单）。</summary>
    ConfigListFold,
    /// <summary>JCC 统一协议总开关（<c>JCC_PROTOCOL</c>，默认启用；ADR 0271；关闭时所有 --jcc-* 协议入口不拦截，行为回到改造前）。</summary>
    JccProtocol,
    /// <summary>JCC 协议 --jcc-schema 入口子开关（<c>JCC_UNIFIED_PROTOCOL_SCHEMA</c>，默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    JccProtocolSchema,
    /// <summary>JCC 协议 --help 渲染格式子开关（<c>JCC_UNIFIED_PROTOCOL_HELP</c>，默认启用；挂在 JccProtocol 下，关闭时 --help-format 非 text 格式被拒绝）。</summary>
    JccProtocolHelp,
    /// <summary>JCC 协议 --jcc-complete 补全入口子开关（<c>JCC_UNIFIED_PROTOCOL_COMPLETE</c>，默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    JccProtocolComplete,
    /// <summary>JCC 协议 --jcc-config 配置空间入口子开关（<c>JCC_UNIFIED_PROTOCOL_CONFIG</c>，默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    JccProtocolConfig,
    /// <summary>JCC 协议 --jcc-object 对象空间入口子开关（<c>JCC_UNIFIED_PROTOCOL_OBJECT</c>，默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    JccProtocolObject,
    /// <summary>JCC 协议跨 exe 发现与补全子开关（<c>JCC_UNIFIED_PROTOCOL_PEER</c>，默认启用；挂在 JccProtocol 下，关闭时 --jcc-exes 与 --jcc-complete --exe 落回未知参数路径）。</summary>
    JccProtocolPeer,
}