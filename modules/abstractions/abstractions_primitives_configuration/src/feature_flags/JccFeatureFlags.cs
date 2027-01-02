namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// JCC 功能开关门面 — 统一消费布尔型环境变量，禁止散落 ad-hoc <c>GetEnvironmentVariable</c> 判定。
/// <para>
/// 默认值/环境变量名/说明的唯一来源是 <c>resources/config/feature_flags/</c> 分域目录（ADR 0213）；
/// 本门面只做「枚举 → 目录项」的强类型映射，环境变量仍可覆盖。
/// 真值集合：<c>1/true/yes/on</c>；假值集合：<c>0/false/no/off</c>。
/// 未设置或无法识别时按 YAML 默认值处理（fail-safe：拼错开关名不会关掉防护）。
/// </para>
/// </summary>
public static class JccFeatureFlags {
    /// <summary>ReAct 循环感知状态启用（ADR 0217）。</summary>
    public static bool PerceptionEnabled => IsEnabled(JccFeatureFlag.Perception);

    /// <summary>显式流程感知面启用（ADR 0237；关闭不探测不注入）。</summary>
    public static bool SituationPerceptionEnabled => IsEnabled(JccFeatureFlag.SituationPerception);

    /// <summary>后台任务统一感知启用（DSG078 §9 万物皆后台；默认启用）。</summary>
    public static bool BackgroundPerceptionEnabled => IsEnabled(JccFeatureFlag.BackgroundPerception);

    /// <summary>独立进程实时感知启用（ADR 0244；默认启用；关闭不拉起 jccperception、不装配 daemon provider）。</summary>
    public static bool PerceptionDaemonEnabled => IsEnabled(JccFeatureFlag.PerceptionDaemon);

    /// <summary>客户端心跳看门狗启用（ADR 0269 二期；默认启用；关闭不写心跳不投递 heartbeat_stale watch）。</summary>
    public static bool PerceptionWatchdogEnabled => IsEnabled(JccFeatureFlag.PerceptionWatchdog);

    /// <summary>结构化感知推荐与 PERCEPTION_DECISION 协议启用（DSG078；试点期默认关闭）。</summary>
    public static bool PerceptionRecommendationsEnabled => IsEnabled(JccFeatureFlag.PerceptionRecommendations);

    /// <summary>感知台账写入启用（DSG078；关闭不写 JSONL，写入失败只告警不阻断）。</summary>
    public static bool PerceptionLedgerEnabled => IsEnabled(JccFeatureFlag.PerceptionLedger);

    /// <summary>感知 A/B 实验分流启用（DSG078；关闭不做随机化、不改推荐策略）。</summary>
    public static bool PerceptionExperimentsEnabled => IsEnabled(JccFeatureFlag.PerceptionExperiments);

    /// <summary>D-ToT 前置检查启用。</summary>
    public static bool DToTEnabled => IsEnabled(JccFeatureFlag.DToT);

    /// <summary>调试日志启用。</summary>
    public static bool DebugLogEnabled => IsEnabled(JccFeatureFlag.DebugLog);

    /// <summary>后台等待目标身份与摘要分组启用（DSG058）。</summary>
    public static bool BackgroundWaitTargetEnabled => IsEnabled(JccFeatureFlag.BackgroundWaitTarget);

    /// <summary>后台通知断言/事实压实启用（DSG058）。</summary>
    public static bool NotifyCompactionEnabled => IsEnabled(JccFeatureFlag.NotifyCompaction);

    /// <summary>编译单一入口启用（DSG059）。</summary>
    public static bool BuildSingleEntryEnabled => IsEnabled(JccFeatureFlag.BuildSingleEntry);

    /// <summary>轮盘辩论发言模式总开关启用（DSG060；默认关闭）。</summary>
    public static bool TeamRoundRobinEnabled => IsEnabled(JccFeatureFlag.TeamRoundRobin);

    /// <summary>仓库大小写体检启用（默认启用，显式假值才关闭）。</summary>
    public static bool RepoCaseAuditEnabled => IsEnabled(JccFeatureFlag.RepoCaseAudit);

    /// <summary>删除二阶段确认启用（默认启用，显式假值才关闭；fail-safe）。</summary>
    public static bool DeletionConfirmEnabled => IsEnabled(JccFeatureFlag.DeletionConfirm);

    /// <summary>删除路径黑名单启用（默认启用，显式假值才关闭）。</summary>
    public static bool DeletionProtectSystemPathsEnabled => IsEnabled(JccFeatureFlag.DeletionProtectSystemPaths);

    /// <summary>删除优先移入隔离区启用（默认启用，显式假值才关闭）。</summary>
    public static bool DeletionSoftDeleteEnabled => IsEnabled(JccFeatureFlag.DeletionSoftDelete);

    /// <summary>时长参数单位防错门卫启用（默认启用，显式假值才关闭；ADR 0216）。</summary>
    public static bool DurationConfirmEnabled => IsEnabled(JccFeatureFlag.DurationConfirm);

    /// <summary>工具调用生命周期状态机启用（默认启用，显式假值才关闭；ADR 0220）。</summary>
    public static bool ToolLifecycleEnabled => IsEnabled(JccFeatureFlag.ToolLifecycle);

    /// <summary>所有业务工具后台启动启用（默认启用，显式假值才关闭；控制面除外，ADR 0221）。</summary>
    public static bool AllBackgroundEnabled => IsEnabled(JccFeatureFlag.AllBackground);

    /// <summary>全前台执行方案总开关（默认关闭；与 AllBackground 互为 AB 实验臂，ADR 0253）。</summary>
    public static bool AllForegroundEnabled => IsEnabled(JccFeatureFlag.AllForeground);

    /// <summary>全前台-工具域子开关（挂在 AllForeground 下，默认启用；关闭回退 AllBackground 分流，ADR 0253）。</summary>
    public static bool AllForegroundToolsEnabled => IsEnabled(JccFeatureFlag.AllForegroundTools);

    /// <summary>全前台-子代理域子开关（挂在 AllForeground 下，默认启用；关闭回退子代理默认后台，ADR 0253）。</summary>
    public static bool AllForegroundSubagentsEnabled => IsEnabled(JccFeatureFlag.AllForegroundSubagents);

    /// <summary>上下文交接总开关（默认关闭；关闭时逐位走现有渐进式压缩，DSG082）。</summary>
    public static bool ContextHandoffEnabled => IsEnabled(JccFeatureFlag.ContextHandoff);

    /// <summary>上下文交接影子模式（挂在 ContextHandoff 下，默认启用；只写交接文档与台账、不切窗口，DSG082）。</summary>
    public static bool ContextHandoffShadowEnabled => IsEnabled(JccFeatureFlag.ContextHandoffShadow);

    /// <summary>上下文交接档案检索（挂在 ContextHandoff 下，默认启用；关闭时不暴露 recall_history 工具做消融，DSG082）。</summary>
    public static bool ContextHandoffHistorySearchEnabled => IsEnabled(JccFeatureFlag.ContextHandoffHistorySearch);

    /// <summary>AI 主动斜杠命令总开关（默认关闭；开启后模型可见通用入口 slash_call，DSG084）。</summary>
    public static bool AiSlashInvokeEnabled => IsEnabled(JccFeatureFlag.AiSlashInvoke);

    /// <summary>AI 主动斜杠命令影子模式（挂在 AiSlashInvoke 下，默认启用；只落调用意图台账不执行，DSG084）。</summary>
    public static bool AiSlashInvokeShadowEnabled => IsEnabled(JccFeatureFlag.AiSlashInvokeShadow);

    /// <summary>AI 主动斜杠命令压缩白名单（挂在 AiSlashInvoke 下，默认启用；关闭时拒绝 compact，DSG084）。</summary>
    public static bool AiSlashInvokeCompactEnabled => IsEnabled(JccFeatureFlag.AiSlashInvokeCompact);

    /// <summary>MapReduce 上下文折叠总开关（默认关闭；开启后压缩走分块 map → reduce → map 索引，DSG084）。</summary>
    public static bool ContextMapFoldEnabled => IsEnabled(JccFeatureFlag.ContextMapFold);

    /// <summary>MapReduce 上下文折叠影子模式（挂在 ContextMapFold 下，默认启用；只写索引与台账不切窗口，DSG084）。</summary>
    public static bool ContextMapFoldShadowEnabled => IsEnabled(JccFeatureFlag.ContextMapFoldShadow);

    /// <summary>上下文地图按需检索（挂在 ContextMapFold 下，默认启用；正式臂注入指针并允许 recall_map 按需发现，DSG084）。</summary>
    public static bool ContextMapRetrievalEnabled => IsEnabled(JccFeatureFlag.ContextMapRetrieval);

    /// <summary>提示词工作流倒置总开关（默认关闭；关闭时默认提示词逐字节不变，ADR 0257）。</summary>
    public static bool PromptWorkflowInvertedEnabled => IsEnabled(JccFeatureFlag.PromptWorkflowInverted);

    /// <summary>提示词工作流倒置-顺序子开关（挂在 PromptWorkflowInverted 下，默认启用；按装配清单重排静态段，ADR 0257）。</summary>
    public static bool PromptWorkflowInvertedOrderEnabled => IsEnabled(JccFeatureFlag.PromptWorkflowInvertedOrder);

    /// <summary>提示词工作流倒置-文案子开关（挂在 PromptWorkflowInverted 下，默认启用；输出 acceptance_first 新段，ADR 0257）。</summary>
    public static bool PromptWorkflowInvertedContentEnabled => IsEnabled(JccFeatureFlag.PromptWorkflowInvertedContent);

    /// <summary>长任务每小时目标复核与停手闸泵送启用（默认启用，显式假值才关闭；ADR 0223）。</summary>
    public static bool LongTaskPumpEnabled => IsEnabled(JccFeatureFlag.LongTaskPump);

    /// <summary>长任务泵仅主代理启用（挂在 LongTaskPump 下，默认启用；关闭时子代理也接收小时泵；ADR 0223）。</summary>
    public static bool LongTaskPumpMainOnlyEnabled => IsEnabled(JccFeatureFlag.LongTaskPumpMainOnly);

    /// <summary>后台任务健康看门狗启用（默认启用，显式假值才关闭；ADR 0224）。</summary>
    public static bool ToolWatchdogEnabled => IsEnabled(JccFeatureFlag.ToolWatchdog);

    /// <summary>看门狗只读任务受限自动恢复启用（默认启用，显式假值才关闭；ADR 0225）。</summary>
    public static bool ToolWatchdogAutoRecoveryEnabled => IsEnabled(JccFeatureFlag.ToolWatchdogAutoRecovery);
    /// <summary>启动时后台检查更新总开关启用（默认启用，显式假值才关闭；ADR 0226）。</summary>
    public static bool UpdateCheckEnabled => IsEnabled(JccFeatureFlag.UpdateCheck);

    /// <summary>GitHub API 动态路由启用（默认启用，显式假值才关闭；ADR 0229）。</summary>
    public static bool GitHubApiDynamicRoutingEnabled => IsEnabled(JccFeatureFlag.GitHubApiDynamicRouting);

    /// <summary>GitHub API 延迟路由启用（默认启用，显式假值才关闭；ADR 0230）。</summary>
    public static bool GitHubApiLatencyRoutingEnabled => IsEnabled(JccFeatureFlag.GitHubApiLatencyRouting);

    /// <summary>工具瞬态失败托管重试启用（默认启用，显式假值才关闭；DSG066）。</summary>
    public static bool ToolTransientRetryEnabled => IsEnabled(JccFeatureFlag.ToolTransientRetry);

    /// <summary>CI 失败日志自动并行落盘启用（默认启用，显式假值才关闭；DSG066 P8）。</summary>
    public static bool GhCiFailureLogsEnabled => IsEnabled(JccFeatureFlag.GhCiFailureLogs);

    /// <summary>工具暴露 override 与首轮 CLI 列表生效（默认启用；关闭按 tiers 默认值回退到恒 4，DSG068 D7）。</summary>
    public static bool ToolExposureOverrideEnabled => IsEnabled(JccFeatureFlag.ToolExposureOverride);

    /// <summary>工具暴露逐工具门控总开关（默认启用；关闭回退 DSG068 静态暴露与 DSG084 遗留动态入口，ADR 0266）。</summary>
    public static bool ToolExposureGateEnabled => IsEnabled(JccFeatureFlag.ToolExposureGate);

    /// <summary>工具暴露门控-报错条件子开关（挂在 ToolExposureGate 下；关闭时 on_error 条件恒不满足，ADR 0266）。</summary>
    public static bool ToolExposureGateOnErrorEnabled => IsEnabled(JccFeatureFlag.ToolExposureGateOnError);

    /// <summary>工具暴露门控-时间窗口条件子开关（挂在 ToolExposureGate 下；关闭时忽略窗口限制，ADR 0266）。</summary>
    public static bool ToolExposureGateTimeWindowEnabled => IsEnabled(JccFeatureFlag.ToolExposureGateTimeWindow);

    /// <summary>开机预检总开关（默认启用；关闭回退静态提示词目录与旧版 exe 解析）。</summary>
    public static bool CliPreflightEnabled => IsEnabled(JccFeatureFlag.CliPreflight);

    /// <summary>开机预检-提示词目录子开关（挂在 CliPreflight 下；关闭时提示词静态全列 cli_groups）。</summary>
    public static bool CliPreflightPromptCatalogEnabled => IsEnabled(JccFeatureFlag.CliPreflightPromptCatalog);

    /// <summary>开机预检-命令路径解析子开关（挂在 CliPreflight 下；关闭时 jcc tool call 回退旧版 Windows-only 解析）。</summary>
    public static bool CliPreflightExeResolutionEnabled => IsEnabled(JccFeatureFlag.CliPreflightExeResolution);

    /// <summary>工具执行结构化 trace 启用（默认启用；关闭不写新记录，DSG071）。</summary>
    public static bool ToolTraceEnabled => IsEnabled(JccFeatureFlag.ToolTrace);

    /// <summary>环境事件惰性收件箱启用（默认启用；关闭不记录，DSG071）。</summary>
    public static bool EnvironmentInboxEnabled => IsEnabled(JccFeatureFlag.EnvironmentInbox);

    /// <summary>Bot 首次提示词追加 personality 偏好段启用（默认启用；DSG071）。</summary>
    public static bool BotPersonalityEnabled => IsEnabled(JccFeatureFlag.BotPersonality);

    /// <summary>Computer Use 扩展动作启用（scroll/hold_key/clipboard/select_text，默认启用；关闭不暴露新工具，TASK343）。</summary>
    public static bool ComputerUseExtendedEnabled => IsEnabled(JccFeatureFlag.ComputerUseExtended);

    /// <summary>光标落点回读校验启用（默认启用；关闭跳过回读校验，TASK343）。</summary>
    public static bool CoordinateVerifyEnabled => IsEnabled(JccFeatureFlag.CoordinateVerify);

    /// <summary>鼠标输入增强启用（修饰键/省略坐标/当前位置按下松开，默认启用；关闭拒绝修饰键且坐标必填，TASK345）。</summary>
    public static bool MouseInputExtendedEnabled => IsEnabled(JccFeatureFlag.MouseInputExtended);

/// <summary>子代理 worktree 自动回收总开关（默认启用；关闭恢复仅显式 worktree_remove 语义，TASK346）。</summary>
    public static bool WorktreeAutoReclaimEnabled => IsEnabled(JccFeatureFlag.WorktreeAutoReclaim);

    /// <summary>子代理任务自然结束自动回收 worktree 启用（默认启用；关闭不回收，TASK346）。</summary>
    public static bool WorktreeReclaimOnCompleteEnabled => IsEnabled(JccFeatureFlag.WorktreeReclaimOnComplete);

    /// <summary>会话启动清扫残留临时 worktree 启用（默认启用；关闭不扫描，TASK346）。</summary>
    public static bool WorktreeReclaimOnStartupEnabled => IsEnabled(JccFeatureFlag.WorktreeReclaimOnStartup);

    /// <summary>Goal 执行总开关启用（默认启用；关闭拒绝 /goal 启动）。</summary>
    public static bool GoalLoopEnabled => IsEnabled(JccFeatureFlag.GoalLoop);

    /// <summary>项目常驻元记忆固定字符预算闭环总开关（默认启用；关闭保持既有 memory 段与文件工具语义，TASK361）。</summary>
    public static bool MetaMemoryEnabled => IsEnabled(JccFeatureFlag.MetaMemory);

    /// <summary>每回合注入固定预算元记忆启用（默认启用；关闭回退 MemorySection 既有双路径无上限读取，TASK361）。</summary>
    public static bool MetaMemoryInjectEnabled => IsEnabled(JccFeatureFlag.MetaMemoryInject);

    /// <summary>LLM 专用写元记忆工具 memory_meta_write 启用（默认启用；关闭时工具拒绝写入，TASK361）。</summary>
    public static bool MetaMemoryWriteToolEnabled => IsEnabled(JccFeatureFlag.MetaMemoryWriteTool);

    /// <summary>写入防御链拦截通用文件工具写元记忆路径启用（默认启用；关闭不拦截，TASK361）。</summary>
    public static bool MetaMemoryWriteGuardEnabled => IsEnabled(JccFeatureFlag.MetaMemoryWriteGuard);

    /// <summary>项目记忆索引+主题分层启用（默认启用；关闭回退扁平 .jcc/MEMORY.md 全文模式，ADR 0249）。</summary>
    public static bool MetaMemoryTopicLayersEnabled => IsEnabled(JccFeatureFlag.MetaMemoryTopicLayers);

    /// <summary>记忆时效提示总开关启用（默认启用；关闭回退改造前无提示语义，ADR 0251）。</summary>
    public static bool MemoryFreshnessEnabled => IsEnabled(JccFeatureFlag.MemoryFreshness);

    /// <summary>统一中文记忆时效提示启用（默认启用；关闭回退既有英文提示，ADR 0251）。</summary>
    public static bool MemoryFreshnessPromptNoticeEnabled => IsEnabled(JccFeatureFlag.MemoryFreshnessPromptNotice);

    /// <summary>UTC 日历口径总开关（默认启用；关闭回退改造前的本地日期与双读时钟口径，ADR 0268）。</summary>
    public static bool UtcDateLedgerEnabled => IsEnabled(JccFeatureFlag.UtcDateLedger);

    /// <summary>环境节日期行 UTC 与本地日期双标注（默认启用；关闭回退只输出本地日期，ADR 0268）。</summary>
    public static bool UtcDateLineDualEnabled => IsEnabled(JccFeatureFlag.UtcDateLineDual);

    /// <summary>每日日志时间锚定 UTC（默认启用；关闭回退双读时钟与无 UTC 标记标题，ADR 0268）。</summary>
    public static bool UtcDailyLogAnchorEnabled => IsEnabled(JccFeatureFlag.UtcDailyLogAnchor);

    /// <summary>记忆时效天数按 UTC 日历日差（默认启用；关闭回退按经过 24 小时向下取整，ADR 0268）。</summary>
    public static bool UtcFreshnessCalendarDaysEnabled => IsEnabled(JccFeatureFlag.UtcFreshnessCalendarDays);

    /// <summary>记忆模块接线修复总开关（默认启用；关闭回退修复前各接入点语义，TASK360）。</summary>
    public static bool MemoryWiringEnabled => IsEnabled(JccFeatureFlag.MemoryWiring);

    /// <summary>remember 技能改用 memory_meta_write（默认启用；关闭回退旧技能定义，TASK360）。</summary>
    public static bool MemoryWiringRememberSkillEnabled => IsEnabled(JccFeatureFlag.MemoryWiringRememberSkill);

    /// <summary>Post-sampling 回调自动注册（默认启用；关闭不自动注册，TASK360）。</summary>
    public static bool MemoryWiringPostSamplingEnabled => IsEnabled(JccFeatureFlag.MemoryWiringPostSampling);

    /// <summary>ExtractMemories 合并写入规范元记忆（默认启用；关闭回退 .jcc/memory 主题文件模式，TASK360）。</summary>
    public static bool MemoryWiringExtractMetaEnabled => IsEnabled(JccFeatureFlag.MemoryWiringExtractMeta);

    /// <summary>/memory 命令与 MemoryPaths 统一到 memdir 并展示元记忆（默认启用；关闭回退旧目录展示，TASK360）。</summary>
    public static bool MemoryWiringMemoryCommandEnabled => IsEnabled(JccFeatureFlag.MemoryWiringMemoryCommand);

    /// <summary>Dream 整合结果落盘到规范元记忆（默认启用；关闭只记录 DreamTurn 不落盘，TASK360）。</summary>
    public static bool MemoryWiringDreamPersistEnabled => IsEnabled(JccFeatureFlag.MemoryWiringDreamPersist);

    /// <summary>沙箱执行超时兜底防护总开关（默认启用；关闭回退改造前「超时只告知不兜底」，TASK366）。</summary>
    public static bool SandboxTimeoutGuardEnabled => IsEnabled(JccFeatureFlag.SandboxTimeoutGuard);

    /// <summary>沙箱超时后无人决策自动终止（默认启用；关闭则超时后一直等 AI 决策，TASK366）。</summary>
    public static bool SandboxTimeoutAutoStopEnabled => IsEnabled(JccFeatureFlag.SandboxTimeoutAutoStop);

    /// <summary>后台任务运行时长预算总开关（默认启用；关闭后摘要不再带预算提示，TASK366）。</summary>
    public static bool ToolTaskBudgetEnabled => IsEnabled(JccFeatureFlag.ToolTaskBudget);

    /// <summary>后台任务接近预算软提示（默认启用；关闭只记预算不注入提示，TASK366）。</summary>
    public static bool ToolTaskBudgetNoticeEnabled => IsEnabled(JccFeatureFlag.ToolTaskBudgetNotice);
    /// <summary>蜂群编队总开关（默认关闭；关闭时 7 个 swarm_* 工具 fail-closed，DSG080）。</summary>
    public static bool SwarmFormationEnabled => IsEnabled(JccFeatureFlag.SwarmFormation);

    /// <summary>蜂群影子模式（默认启用；只校验并落 Shadow 记录，不跑蜂不发终态事件，DSG080）。</summary>
    public static bool SwarmFormationShadowEnabled => IsEnabled(JccFeatureFlag.SwarmFormationShadow);

    /// <summary>蜂群工具与角色隔离守卫（默认启用；关闭回退旧行为，DSG080）。</summary>
    public static bool SwarmFormationRoleIsolationEnabled => IsEnabled(JccFeatureFlag.SwarmFormationRoleIsolation);

    /// <summary>角色隔离子开关自身值（在途蜜蜂编队审计不受总开关关闭影响）。</summary>
    public static bool SwarmFormationRoleIsolationOwnEnabled => FeatureFlagCatalog.GetBoolOwnValue(JccFeatureFlag.SwarmFormationRoleIsolation);

    /// <summary>蜜蜂禁编译守卫（默认启用；关闭回退旧行为，DSG080）。</summary>
    public static bool SwarmFormationBeeBuildDenyEnabled => IsEnabled(JccFeatureFlag.SwarmFormationBeeBuildDeny);

    /// <summary>蜜蜂禁编译子开关自身值（在途蜜蜂禁编译不随总开关关闭失效，fail-safe）。</summary>
    public static bool SwarmFormationBeeBuildDenyOwnEnabled => FeatureFlagCatalog.GetBoolOwnValue(JccFeatureFlag.SwarmFormationBeeBuildDeny);

    /// <summary>蜂群模型透传（默认关闭；开启后 spec/节点 model 生效，DSG080）。</summary>
    public static bool SwarmFormationModelEnabled => IsEnabled(JccFeatureFlag.SwarmFormationModel);

    /// <summary>蜂群快照推送到 TUI 蜂群卡片（默认启用；挂在 SwarmFormation 下，关闭后回合结束边界不推送蜂群树）。</summary>
    public static bool SwarmFormationTuiSnapshotEnabled => IsEnabled(JccFeatureFlag.SwarmFormationTuiSnapshot);

    /// <summary>统一澄清模块总开关（默认启用；关闭回退 /ask 与 /goal 各自的旧提示词，TASK368）。</summary>
    public static bool UnifiedClarificationEnabled => IsEnabled(JccFeatureFlag.UnifiedClarification);

    /// <summary>澄清总结附实现路径图（默认启用；挂在 UnifiedClarification 下，关闭只保留统一澄清问答不出图，TASK368）。</summary>
    public static bool ClarificationPathDiagramEnabled => IsEnabled(JccFeatureFlag.ClarificationPathDiagram);

    /// <summary>澄清先查现状、给架构建议、从用法倒推验收并要求回答自明（默认启用；挂在 UnifiedClarification 下，关闭保持 TASK368 契约，TASK369）。</summary>
    public static bool ClarificationArchitectureAdviceEnabled => IsEnabled(JccFeatureFlag.ClarificationArchitectureAdvice);

    /// <summary>人性化登录引导总开关（默认启用；关闭后 TUI /login 与 GUI 均回退原提示）。</summary>
    public static bool LoginGuideEnabled => IsEnabled(JccFeatureFlag.LoginGuide);

    /// <summary>登录引导打开供应商注册页（默认启用；挂在 LoginGuide 下，关闭后只展示网址不打开浏览器）。</summary>
    public static bool LoginGuideOpenBrowserEnabled => IsEnabled(JccFeatureFlag.LoginGuideOpenBrowser);

    /// <summary>自定义供应商总开关（默认启用；关闭后 TUI/GUI 自定义供应商入口隐藏）。</summary>
    public static bool CustomVendorEnabled => IsEnabled(JccFeatureFlag.CustomVendor);

    /// <summary>自定义供应商连接测试（默认启用；挂在 CustomVendor 下，关闭后只保存不探测）。</summary>
    public static bool CustomVendorTestConnectionEnabled => IsEnabled(JccFeatureFlag.CustomVendorTestConnection);

    /// <summary>用户工程防污染总开关（默认启用；关闭后四个子开关全部回退旧行为，ADR 0258）。</summary>
    public static bool ProjectFootprintGuardEnabled => IsEnabled(JccFeatureFlag.ProjectFootprintGuard);

    /// <summary>项目足迹本地排除（默认启用；挂在 ProjectFootprintGuard 下，开启后把 .jcc/ 写入 git 本地 info/exclude，ADR 0258）。</summary>
    public static bool ProjectFootprintGitExcludeEnabled => IsEnabled(JccFeatureFlag.ProjectFootprintGitExclude);

    /// <summary>commit/PR AI 署名守卫（默认启用；挂在 ProjectFootprintGuard 下，开启后拒绝/剥离 AI 署名行，ADR 0258）。</summary>
    public static bool ProjectFootprintAttributionGuardEnabled => IsEnabled(JccFeatureFlag.ProjectFootprintAttributionGuard);

    /// <summary>worktree hooksPath 收敛（默认启用；挂在 ProjectFootprintGuard 下，开启后不再改写用户仓库共享 git 配置，ADR 0258）。</summary>
    public static bool ProjectFootprintWorktreeHooksEnabled => IsEnabled(JccFeatureFlag.ProjectFootprintWorktreeHooks);

    /// <summary>git_commit 约束回显拦截（默认启用；挂在 ProjectFootprintGuard 下，开启后拒绝把元指令/规则约束写进 commit 消息，FIX021）。</summary>
    public static bool ProjectFootprintCommitConstraintHidingEnabled => IsEnabled(JccFeatureFlag.ProjectFootprintCommitConstraintHiding);

    /// <summary>审核闭环收敛总开关（默认启用；关闭回退旧单发审查与旧闸门行为，ADR 0261，TASK382）。</summary>
    public static bool ReviewConvergenceEnabled => IsEnabled(JccFeatureFlag.ReviewConvergence);

    /// <summary>审核闭环收敛-单入口工作流子开关（默认启用；挂在 ReviewConvergence 下，关闭只做护栏、/review 旧单发，ADR 0261，TASK382）。</summary>
    public static bool ReviewConvergenceWorkflowEnabled => IsEnabled(JccFeatureFlag.ReviewConvergenceWorkflow);

    /// <summary>通用用户配置中心总开关（默认启用；关闭后 TUI/GUI 隐藏共享配置引导入口，ADR 0262）。</summary>
    public static bool UnifiedConfigCenterEnabled => IsEnabled(JccFeatureFlag.UnifiedConfigCenter);

    /// <summary>通用用户配置中心打开配置文件子开关（默认启用；挂在 UnifiedConfigCenter 下，关闭后只展示路径不打开文件，ADR 0262）。</summary>
    public static bool UnifiedConfigCenterOpenDocumentEnabled => IsEnabled(JccFeatureFlag.UnifiedConfigCenterOpenDocument);

    /// <summary>技能目录统一化总开关（默认启用；关闭回退旧 /skills 行为、不加载内置技能文件与用户技能目录，TASK383）。</summary>
    public static bool SkillCatalogEnabled => IsEnabled(JccFeatureFlag.SkillCatalog);

    /// <summary>技能名相近建议子开关（挂在 <c>SkillCatalog</c> 下；关闭时未知技能只报错不给建议）。</summary>
    public static bool SkillCatalogSuggestionsEnabled => IsEnabled(JccFeatureFlag.SkillCatalogSuggestions);

    /// <summary>技能标签发现子开关（挂在 <c>SkillCatalog</c> 下；关闭时 /skills 不识别 --tags/--tag、搜索键不含标签）。</summary>
    public static bool SkillTagDiscoveryEnabled => IsEnabled(JccFeatureFlag.SkillTagDiscovery);

    /// <summary>技能列表分页与搜索子开关（挂在 <c>SkillCatalog</c> 下；关闭回退全量输出）。</summary>
    public static bool SkillListingPagingEnabled => IsEnabled(JccFeatureFlag.SkillListingPaging);

    /// <summary>工具目录基础工具统一入口总开关（默认启用；关闭回退旧行为：基础工具无法经 jcc tool call/find/help 发现调用，ADR 0265）。</summary>
    public static bool ToolCatalogUnifiedEnabled => IsEnabled(JccFeatureFlag.ToolCatalogUnified);

    /// <summary>工具目录相近名建议子开关（挂在 <c>ToolCatalogUnified</c> 下；关闭时未知工具/错分组只报错不给相近建议，ADR 0265）。</summary>
    public static bool ToolCatalogSuggestionsEnabled => IsEnabled(JccFeatureFlag.ToolCatalogSuggestions);


    /// <summary>REVIEW.md 审查规则文件总开关（默认关闭；开启后 /review 注入仓库根与变更目录的 REVIEW.md 规则，对齐 Claude Code 2.1.333/2.1.334）。</summary>
    public static bool ReviewMdInstructionsEnabled => IsEnabled(JccFeatureFlag.ReviewMdInstructions);

    /// <summary>REVIEW.md 仓库根规则子开关（挂在 ReviewMdInstructions 下；关闭时不收仓库根 REVIEW.md）。</summary>
    public static bool ReviewMdBaseEnabled => IsEnabled(JccFeatureFlag.ReviewMdBase);

    /// <summary>REVIEW.md 目录级规则子开关（挂在 ReviewMdInstructions 下；关闭时不收变更文件祖先目录的 REVIEW.md）。</summary>
    public static bool ReviewMdNestedEnabled => IsEnabled(JccFeatureFlag.ReviewMdNested);

    /// <summary>会话任务总览总开关（默认关闭；开启后 /tasks list 汇总目标/定时任务/对话分支，对齐 Claude Code 2.1.329）。</summary>
    public static bool TasksOverviewUnifiedEnabled => IsEnabled(JccFeatureFlag.TasksOverviewUnified);

    /// <summary>会话任务总览-目标子开关（挂在 TasksOverviewUnified 下）。</summary>
    public static bool TasksOverviewGoalEnabled => IsEnabled(JccFeatureFlag.TasksOverviewGoal);

    /// <summary>会话任务总览-定时子开关（挂在 TasksOverviewUnified 下）。</summary>
    public static bool TasksOverviewCronEnabled => IsEnabled(JccFeatureFlag.TasksOverviewCron);

    /// <summary>会话任务总览-分支子开关（挂在 TasksOverviewUnified 下）。</summary>
    public static bool TasksOverviewForkEnabled => IsEnabled(JccFeatureFlag.TasksOverviewFork);

    /// <summary>项目记忆索引加载上限告警总开关（默认关闭；开启后 MEMORY.md 超 200 行 / 25KB 时启动告警并记诊断，对齐 Claude Code 2.1.354）。</summary>
    public static bool MemoryIndexCapWarningEnabled => IsEnabled(JccFeatureFlag.MemoryIndexCapWarning);

    /// <summary>项目记忆索引加载上限-/status 行子开关（挂在 MemoryIndexCapWarning 下）。</summary>
    public static bool MemoryIndexCapPanelEnabled => IsEnabled(JccFeatureFlag.MemoryIndexCapPanel);

    /// <summary>分支栈审查与 PR 评论总开关（默认关闭；开启后 /review 支持 --stack 与 --comment，对齐 Claude Code 2.1.352）。</summary>
    public static bool ReviewStackCommentEnabled => IsEnabled(JccFeatureFlag.ReviewStackComment);

    /// <summary>分支栈审查子开关（挂在 ReviewStackComment 下；关闭时 --stack 不生效）。</summary>
    public static bool ReviewStackChainEnabled => IsEnabled(JccFeatureFlag.ReviewStackChain);

    /// <summary>PR 评论子开关（挂在 ReviewStackComment 下；关闭时 --comment 不生效）。</summary>
    public static bool ReviewCommentPostEnabled => IsEnabled(JccFeatureFlag.ReviewCommentPost);

    /// <summary>审查评测构建总开关（默认关闭；开启后 /eval-builder 在历史 PR 上对比 REVIEW.md 改动前后的审查结果，对齐 Claude Code 2.1.347）。</summary>
    public static bool EvalBuilderEnabled => IsEnabled(JccFeatureFlag.EvalBuilder);

    /// <summary>审查评测-历史 PR 采样子开关（挂在 EvalBuilder 下；关闭时不调用 gh 采样历史 PR）。</summary>
    public static bool EvalBuilderHistoryEnabled => IsEnabled(JccFeatureFlag.EvalBuilderHistory);

    /// <summary>审查评测-基线 REVIEW.md 子开关（挂在 EvalBuilder 下；关闭时不注入仓库根 REVIEW.md）。</summary>
    public static bool EvalBuilderBaselineEnabled => IsEnabled(JccFeatureFlag.EvalBuilderBaseline);

    /// <summary>插件 git 安装总开关（默认关闭；开启后 /plugin install 支持 git 地址 / owner/repo 简写 / URL 克隆安装，对齐 Claude Code 2.1.337）。</summary>
    public static bool PluginGitInstallEnabled => IsEnabled(JccFeatureFlag.PluginGitInstall);

    /// <summary>插件 git 安装-克隆子开关（挂在 PluginGitInstall 下；关闭时 git 来源按本地路径处理）。</summary>
    public static bool PluginGitInstallCloneEnabled => IsEnabled(JccFeatureFlag.PluginGitInstallClone);

    /// <summary>插件 git 安装-plugin.yaml 检查子开关（挂在 PluginGitInstall 下；关闭时克隆后不检查 plugin.yaml）。</summary>
    public static bool PluginGitInstallManifestEnabled => IsEnabled(JccFeatureFlag.PluginGitInstallManifest);

    /// <summary>插件清单工具总开关（默认关闭；开启后 /plugin validate、optional-dependencies 检查与 plugins.redirects 生效）。</summary>
    public static bool PluginManifestToolsEnabled => IsEnabled(JccFeatureFlag.PluginManifestTools);

    /// <summary>插件清单校验子开关（挂在 PluginManifestTools 下；关闭时 /plugin validate 不执行）。</summary>
    public static bool PluginValidateEnabled => IsEnabled(JccFeatureFlag.PluginValidate);

    /// <summary>插件可选依赖检查子开关（挂在 PluginManifestTools 下；关闭时校验跳过 optional-dependencies）。</summary>
    public static bool PluginOptionalDepsEnabled => IsEnabled(JccFeatureFlag.PluginOptionalDeps);

    /// <summary>插件重定向子开关（挂在 PluginManifestTools 下；关闭时 plugins.redirects 不生效）。</summary>
    public static bool PluginRedirectsEnabled => IsEnabled(JccFeatureFlag.PluginRedirects);

    /// <summary>MCP add --web 总开关（默认关闭；开启后 /mcp add &lt;name&gt; &lt;url&gt; --web 按远端 web 连接器添加，对齐 Claude Code 2.1.335）。</summary>
    public static bool McpAddWebEnabled => IsEnabled(JccFeatureFlag.McpAddWeb);

    /// <summary>MCP add --web 自动 http 传输子开关（挂在 McpAddWeb 下；未给 -t 时自动补 -t http）。</summary>
    public static bool McpAddWebAutoEnabled => IsEnabled(JccFeatureFlag.McpAddWebAuto);

    /// <summary>MCP add --web 地址校验子开关（挂在 McpAddWeb 下；校验地址为 http/https 且不与 stdio 同用）。</summary>
    public static bool McpAddWebCheckEnabled => IsEnabled(JccFeatureFlag.McpAddWebCheck);

    /// <summary>MCP 长时任务总开关（默认关闭；开启后握手声明 tasks 能力并在 tools/call 返回任务时轮询 tasks/get → tasks/result）。</summary>
    public static bool McpTasksEnabled => IsEnabled(JccFeatureFlag.McpTasks);

    /// <summary>MCP 长时任务-能力声明子开关（挂在 McpTasks 下；关闭时 initialize 不声明 tasks 能力）。</summary>
    public static bool McpTasksCapabilityEnabled => IsEnabled(JccFeatureFlag.McpTasksCapability);

    /// <summary>MCP 长时任务-跟随轮询子开关（挂在 McpTasks 下；关闭时任务型 tools/call 结果按普通结果反序列化）。</summary>
    public static bool McpTasksFollowEnabled => IsEnabled(JccFeatureFlag.McpTasksFollow);

    /// <summary>MCP 服务器技能总开关（默认关闭；开启后 /skills 列出 MCP 服务器发布的技能，名称 server:skill）。</summary>
    public static bool McpServerSkillsEnabled => IsEnabled(JccFeatureFlag.McpServerSkills);

    /// <summary>MCP 服务器技能-读取子开关（挂在 McpServerSkills 下；关闭时只展示名称与描述，不读取 SKILL.md）。</summary>
    public static bool McpServerSkillsReadEnabled => IsEnabled(JccFeatureFlag.McpServerSkillsRead);

    /// <summary>MCP 工具调用认证提示总开关（默认关闭；开启后 tools/call 返回认证挑战时给出登录提示）。</summary>
    public static bool McpSignInPromptEnabled => IsEnabled(JccFeatureFlag.McpSignInPrompt);

    /// <summary>MCP 工具调用认证提示-文案子开关（挂在 McpSignInPrompt 下；关闭时认证挑战按普通错误结果返回）。</summary>
    public static bool McpSignInPromptHintEnabled => IsEnabled(JccFeatureFlag.McpSignInPromptHint);

    /// <summary>MCP 事件订阅总开关（默认关闭；开启后 /mcp events 可列事件与订阅 webhook）。</summary>
    public static bool McpEventsEnabled => IsEnabled(JccFeatureFlag.McpEvents);

    /// <summary>MCP 事件订阅-订阅子开关（挂在 McpEvents 下；关闭时只能列事件定义不能发起订阅）。</summary>
    public static bool McpEventsSubscribeEnabled => IsEnabled(JccFeatureFlag.McpEventsSubscribe);

    /// <summary>回合中断 Hook 总开关（默认关闭；开启后回合被取消时派发 Interrupt hook）。</summary>
    public static bool InterruptHookEnabled => IsEnabled(JccFeatureFlag.InterruptHook);

    /// <summary>回合中断 Hook-来源子开关（挂在 InterruptHook 下；关闭时载荷只含 sessionId）。</summary>
    public static bool InterruptHookReasonEnabled => IsEnabled(JccFeatureFlag.InterruptHookReason);

    /// <summary>技能内联 Shell 命令 Hook 总开关（默认关闭；开启后技能 / 命令加载时派发 PreSkillShellCommand hook）。</summary>
    public static bool PreSkillInlineHookEnabled => IsEnabled(JccFeatureFlag.PreSkillInlineHook);

    /// <summary>技能内联 Shell 命令 Hook-剥离子开关（挂在 PreSkillInlineHook 下；关闭时拒绝只记消息不剥离）。</summary>
    public static bool PreSkillInlineHookStripEnabled => IsEnabled(JccFeatureFlag.PreSkillInlineHookStrip);

    /// <summary>UserPromptSubmit Hook 上下文总开关（默认关闭；开启后载荷附 attachments / model / context_window）。</summary>
    public static bool UserPromptSubmitContextEnabled => IsEnabled(JccFeatureFlag.UserPromptSubmitContext);

    /// <summary>UserPromptSubmit Hook-附件子开关（挂在 UserPromptSubmitContext 下；开启时载荷带 attachments）。</summary>
    public static bool UserPromptSubmitAttachmentsEnabled => IsEnabled(JccFeatureFlag.UserPromptSubmitAttachments);

    /// <summary>UserPromptSubmit Hook-运行上下文子开关（挂在 UserPromptSubmitContext 下；开启时载荷带 model 与 context_window）。</summary>
    public static bool UserPromptSubmitRuntimeEnabled => IsEnabled(JccFeatureFlag.UserPromptSubmitRuntime);

    /// <summary>钩子失败阻断总开关（默认关闭；开启后声明了 onFailure: block 的钩子执行失败时升格为阻断，拒绝本次工具执行）。</summary>
    public static bool HookFailureBlockEnabled => IsEnabled(JccFeatureFlag.HookFailureBlock);

    /// <summary>钩子失败阻断-详情子开关（挂在 HookFailureBlock 下；开启时阻断消息带钩子显示名与原始失败原因，关闭时用固定短文案）。</summary>
    public static bool HookFailureBlockDetailEnabled => IsEnabled(JccFeatureFlag.HookFailureBlockDetail);

    /// <summary>工作流断点恢复总开关（默认关闭；开启后 /workflows resume &lt;name&gt; 按快照跳过已完成步骤、从失败或被中止的步骤继续）。</summary>
    public static bool WorkflowResumeEnabled => IsEnabled(JccFeatureFlag.WorkflowResume);

    /// <summary>工作流断点恢复-报告子开关（挂在 WorkflowResume 下；开启时恢复前输出已完成步数与下一步，关闭时不输出直接续跑）。</summary>
    public static bool WorkflowResumeReportEnabled => IsEnabled(JccFeatureFlag.WorkflowResumeReport);

    /// <summary>概括到此总开关（默认关闭；开启后 /rewind summarize &lt;n&gt; 把前 n 条消息概括为摘要并原样保留其后的消息）。</summary>
    public static bool RewindSummarizeEnabled => IsEnabled(JccFeatureFlag.RewindSummarize);

    /// <summary>概括到此-回执子开关（挂在 RewindSummarize 下；开启时回执输出概括条数与保留条数，关闭时只输出简短提示）。</summary>
    public static bool RewindSummarizeReportEnabled => IsEnabled(JccFeatureFlag.RewindSummarizeReport);

    /// <summary>模型选择器搜索框总开关（默认关闭；开启后 /model 交互选择器在可选模型数超过阈值（默认 25）时显示搜索框，按关键字实时过滤）。</summary>
    public static bool PickerSearchEnabled => IsEnabled(JccFeatureFlag.PickerSearch);

    /// <summary>模型选择器搜索框-提示子开关（挂在 PickerSearch 下；开启时显示匹配计数与无匹配提示，关闭时只显示搜索行与过滤结果）。</summary>
    public static bool PickerSearchHintEnabled => IsEnabled(JccFeatureFlag.PickerSearchHint);

    /// <summary>沙箱细粒度配置总开关（默认关闭；开启后消费 sandbox.filesystem.ask / sandbox.network.allowLocalPorts / sandbox.allowNewRepositories）。</summary>
    public static bool SandboxFineConfigEnabled => IsEnabled(JccFeatureFlag.SandboxFineConfig);

    /// <summary>沙箱细粒度配置-询问确认子开关（挂在 SandboxFineConfig 下；开启时引用 filesystem.ask 路径的沙箱内命令转用户确认提示）。</summary>
    public static bool SandboxAskConfirmEnabled => IsEnabled(JccFeatureFlag.SandboxAskConfirm);

    /// <summary>CLI 模型参数总开关（默认关闭；开启后 --effort / --verbosity / --reasoning-summary 生效）。</summary>
    public static bool CliTuningParamsEnabled => IsEnabled(JccFeatureFlag.CliTuningParams);

    /// <summary>CLI 模型参数-推理摘要子开关（挂在 CliTuningParams 下；开启时 --reasoning-summary 生效）。</summary>
    public static bool CliTuningSummaryEnabled => IsEnabled(JccFeatureFlag.CliTuningSummary);

    /// <summary>月度花费读总开关（默认关闭；开启后 /status 显示当月花费与月限额使用率）。</summary>
    public static bool MonthlySpendEnabled => IsEnabled(JccFeatureFlag.MonthlySpend);

    /// <summary>月度花费警告子开关（挂在 MonthlySpend 下；开启时当月花费达到月限额 70% / 85% 输出告警）。</summary>
    public static bool MonthlySpendAlertsEnabled => IsEnabled(JccFeatureFlag.MonthlySpendAlerts);

    /// <summary>斜杠命令参数补全总开关（默认关闭；开启后 TUI 斜杠命令支持别名解析、二级/多 token 参数与动态值域补全）。</summary>
    public static bool SlashArgCompletionEnabled => IsEnabled(JccFeatureFlag.SlashArgCompletion);

    /// <summary>斜杠命令参数补全-回车按原文执行子开关（挂在 SlashArgCompletion 下；开启时参数建议激活下 Enter 提交输入原文，仅方向键选中后 Enter 接受选中行）。</summary>
    public static bool SlashArgEnterTypedEnabled => IsEnabled(JccFeatureFlag.SlashArgEnterTyped);

    /// <summary>提示词输入区撤销重做总开关（默认关闭；开启后非 Vim 输入区 Ctrl+Shift+Z 重做并恢复附件）。</summary>
    public static bool ComposerUndoRedoEnabled => IsEnabled(JccFeatureFlag.ComposerUndoRedo);

    /// <summary>输入区撤销重做-附件恢复子开关（挂在 ComposerUndoRedo 下；开启时撤销/重做恢复图片附件）。</summary>
    public static bool ComposerUndoAttachmentsEnabled => IsEnabled(JccFeatureFlag.ComposerUndoAttachments);

    /// <summary>Vim 输入模式扩展键总开关（默认关闭；开启后 NORMAL 模式支持 X/S 键位）。</summary>
    public static bool VimExtraBindingsEnabled => IsEnabled(JccFeatureFlag.VimExtraBindings);

    /// <summary>Vim 扩展键-重做子开关（挂在 VimExtraBindings 下；开启时 NORMAL 模式 Ctrl+R 重做）。</summary>
    public static bool VimRedoKeyEnabled => IsEnabled(JccFeatureFlag.VimRedoKey);

    /// <summary>TUI 专注模式总开关（默认关闭；开启后 Ctrl+X o 隐藏辅助面板聚焦对话）。</summary>
    public static bool TuiFocusEnabled => IsEnabled(JccFeatureFlag.TuiFocus);

    /// <summary>TUI 专注模式-隐藏辅助面板子开关（挂在 TuiFocus 下）。</summary>
    public static bool TuiFocusHidePanelsEnabled => IsEnabled(JccFeatureFlag.TuiFocusHidePanels);

    /// <summary>企业托管设置总开关（默认关闭；开启后读取 managed-settings 的 customHeadersHelper 与 lockedEffortLevel）。</summary>
    public static bool ManagedPolicySettingsEnabled => IsEnabled(JccFeatureFlag.ManagedPolicySettings);

    /// <summary>企业托管设置-动态请求头子开关（挂在 ManagedPolicySettings 下；开启时每请求执行 customHeadersHelper）。</summary>
    public static bool ManagedCustomHeadersEnabled => IsEnabled(JccFeatureFlag.ManagedCustomHeaders);

    /// <summary>企业托管设置-锁定推理力度子开关（挂在 ManagedPolicySettings 下；开启时 lockedEffortLevel 覆盖 /effort）。</summary>
    public static bool ManagedLockedEffortEnabled => IsEnabled(JccFeatureFlag.ManagedLockedEffort);

    /// <summary>TUI transcript 选择模式总开关（默认关闭；开启后 Ctrl+X [ 进入选择模式）。</summary>
    public static bool TuiTranscriptSelectEnabled => IsEnabled(JccFeatureFlag.TuiTranscriptSelect);

    /// <summary>TUI transcript 选择模式-复制子开关（挂在 TuiTranscriptSelect 下）。</summary>
    public static bool TuiTranscriptYankEnabled => IsEnabled(JccFeatureFlag.TuiTranscriptYank);

    /// <summary>TUI 多栏工作区总开关（默认关闭；开启后右侧并排工作区）。</summary>
    public static bool TuiWorkspaceEnabled => IsEnabled(JccFeatureFlag.TuiWorkspace);

    /// <summary>TUI 多栏工作区-文件预览子开关（挂在 TuiWorkspace 下）。</summary>
    public static bool TuiWorkspacePreviewEnabled => IsEnabled(JccFeatureFlag.TuiWorkspacePreview);

    /// <summary>TUI 多栏工作区-子代理转录子开关（挂在 TuiWorkspace 下）。</summary>
    public static bool TuiWorkspaceSubagentEnabled => IsEnabled(JccFeatureFlag.TuiWorkspaceSubagent);

    /// <summary>/config list 已知配置项分组折叠密度启用（默认关闭；关闭保持旧平铺逐字输出，开启后默认分组折叠、/config list all 展开完整清单）。</summary>
    public static bool ConfigListFoldEnabled => IsEnabled(JccFeatureFlag.ConfigListFold);

    /// <summary>压缩切窗后保留首条用户消息启用（默认关闭；关闭时切窗后历史逐位不变，最早一条用户消息随旧窗口归档）。</summary>
    public static bool CompactKeepFirstUserEnabled => IsEnabled(JccFeatureFlag.CompactKeepFirstUser);

    /// <summary>/config list 分组折叠视图完整清单提示行启用（挂在 ConfigListFold 下；默认启用；关闭时分组视图不输出「查看完整清单: /config list all」）。</summary>
    public static bool ConfigListFoldHintEnabled => IsEnabled(JccFeatureFlag.ConfigListFoldHint);

    /// <summary>保留首条用户消息时跳过既往压缩摘要消息启用（总开关 CompactKeepFirstUser 下；默认开启；关闭时摘要消息也可作为置顶候选）。</summary>
    public static bool CompactKeepFirstUserSkipSummaryEnabled => IsEnabled(JccFeatureFlag.CompactKeepFirstUserSkipSummary);

    /// <summary>/diff 多仓库标签页总开关启用（默认关闭；关闭保持旧版来源集合、渲染与按键逐字一致，开启后为附加目录中的其它 Git 仓库生成 Repo 来源 tab 并按对应仓库目录取 diff）。</summary>
    public static bool DiffMultiRepoEnabled => IsEnabled(JccFeatureFlag.DiffMultiRepo);

    /// <summary>/diff 多仓库标签行子开关启用（默认启用；挂在 DiffMultiRepo 下，开启后为 Repo 来源渲染仓库标签行，关闭只隐藏标签行，Repo 来源 tab 与按仓库取 diff 仍生效）。</summary>
    public static bool DiffMultiRepoLabelEnabled => IsEnabled(JccFeatureFlag.DiffMultiRepoLabel);

    /// <summary>轮盘水位线默认阈值（与 RoundRobinScheduler.DefaultWaterlineThreshold 保持一致）。</summary>
    private static readonly int DefaultTeamWaterline = FeatureFlagCatalog.GetInt("JccFeatureFlags.DefaultTeamWaterline"); // yaml默认 3

    /// <summary>轮盘水位线阈值（<c>JCC_TEAM_WATERLINE</c>，默认 3）。</summary>
    public static int TeamWaterline {
        get {
            var raw = Environment.GetEnvironmentVariable(JccEnvVar.TeamWaterline.ToValue());
            return int.TryParse(raw, out var value) && value > 0 ? value : DefaultTeamWaterline;
        }
    }

    /// <summary>JCC 统一协议总开关（ADR 0271；默认启用；关闭时所有 --jcc-* 协议入口不拦截，行为回到改造前）。</summary>
    public static bool JccProtocolEnabled => IsEnabled(JccFeatureFlag.JccProtocol);

    /// <summary>JCC 协议 --jcc-schema 入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    public static bool JccProtocolSchemaEnabled => IsEnabled(JccFeatureFlag.JccProtocolSchema);

    /// <summary>JCC 协议 --help 渲染格式子开关（默认启用；挂在 JccProtocol 下，关闭时 --help-format 非 text 格式被拒绝）。</summary>
    public static bool JccProtocolHelpEnabled => IsEnabled(JccFeatureFlag.JccProtocolHelp);

    /// <summary>JCC 协议 --jcc-complete 补全入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    public static bool JccProtocolCompleteEnabled => IsEnabled(JccFeatureFlag.JccProtocolComplete);

    /// <summary>JCC 协议 --jcc-config 配置空间入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    public static bool JccProtocolConfigEnabled => IsEnabled(JccFeatureFlag.JccProtocolConfig);

    /// <summary>JCC 协议 --jcc-object 对象空间入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口落回未知参数路径）。</summary>
    public static bool JccProtocolObjectEnabled => IsEnabled(JccFeatureFlag.JccProtocolObject);

    /// <summary>JCC 协议跨 exe 发现与补全子开关（默认启用；挂在 JccProtocol 下，关闭时 --jcc-exes 与 --jcc-complete --exe 落回未知参数路径）。</summary>
    public static bool JccProtocolPeerEnabled => IsEnabled(JccFeatureFlag.JccProtocolPeer);

    /// <summary>判定指定开关是否启用。</summary>
    /// <param name="flag">开关标识。</param>
    /// <returns>启用时返回 <see langword="true"/>。</returns>
    public static bool IsEnabled(JccFeatureFlag flag) => FeatureFlagCatalog.GetBool(flag);
}
