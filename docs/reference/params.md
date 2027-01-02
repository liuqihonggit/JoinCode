# 可调开关与参数总表

> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。

> 唯一来源是 `resources/config/feature_flags/*.yaml` 分域目录（ADR 0213）与 `native_tui/resources/tui_params.yml`。AI 建议先读本页的域导航与计数，再按需只读对应分域 YAML。

总数：开关 **195** / 阈值 **6** / 参数 **1226** / TUI 参数 **169**；参数分域 **14** 个，目录下共 **16** 个分域文件。

## 参数分域导航

| 域 | 参数数 | 分域文件 |
|---|---:|---|
| `abstractions` | 310 | [resources/config/feature_flags/params-abstractions.yaml](../../resources/config/feature_flags/params-abstractions.yaml) |
| `apps` | 87 | [resources/config/feature_flags/params-apps.yaml](../../resources/config/feature_flags/params-apps.yaml) |
| `async_primitives` | 71 | [resources/config/feature_flags/params-async_primitives.yaml](../../resources/config/feature_flags/params-async_primitives.yaml) |
| `cognition` | 224 | [resources/config/feature_flags/params-cognition.yaml](../../resources/config/feature_flags/params-cognition.yaml) |
| `composition` | 41 | [resources/config/feature_flags/params-composition.yaml](../../resources/config/feature_flags/params-composition.yaml) |
| `guard` | 72 | [resources/config/feature_flags/params-guard.yaml](../../resources/config/feature_flags/params-guard.yaml) |
| `llm` | 73 | [resources/config/feature_flags/params-llm.yaml](../../resources/config/feature_flags/params-llm.yaml) |
| `mcp` | 55 | [resources/config/feature_flags/params-mcp.yaml](../../resources/config/feature_flags/params-mcp.yaml) |
| `native_gui` | 31 | [resources/config/feature_flags/params-native_gui.yaml](../../resources/config/feature_flags/params-native_gui.yaml) |
| `perception` | 17 | [resources/config/feature_flags/params-perception.yaml](../../resources/config/feature_flags/params-perception.yaml) |
| `plugins` | 9 | [resources/config/feature_flags/params-plugins.yaml](../../resources/config/feature_flags/params-plugins.yaml) |
| `services` | 94 | [resources/config/feature_flags/params-services.yaml](../../resources/config/feature_flags/params-services.yaml) |
| `storage` | 52 | [resources/config/feature_flags/params-storage.yaml](../../resources/config/feature_flags/params-storage.yaml) |
| `tools` | 90 | [resources/config/feature_flags/params-tools.yaml](../../resources/config/feature_flags/params-tools.yaml) |

## 安全开关（flags）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `Perception` | true | `JCC_PERCEPTION` | ReAct 循环感知状态（后台/远程/钩子/系统事件的有界投影与必达提示） |
| `SituationPerception` | true | `JCC_SITUATION_PERCEPTION` | 显式流程感知面（人类意图/OS/项目/Git/会话环境切换状态机与首步投影；关闭则不探测不注入，ADR 0237） |
| `BackgroundPerception` | true | `JCC_BACKGROUND_PERCEPTION` | 后台任务统一感知 provider（万物皆后台：每轮主动采集五类后台句柄、失联必达与查看入口；关闭由工厂跳过该 provider，DSG078 §9） |
| `PerceptionDaemon` | true | `JCC_PERCEPTION_DAEMON` | 独立进程实时感知（jccperception 承载 AI 投递的 watch 任务；关闭时不拉起进程、不装配 daemon provider，ADR 0244） |
| `PerceptionWatchdog` | true | `JCC_PERCEPTION_WATCHDOG` | 客户端心跳看门狗（主进程写心跳文件并投递 heartbeat_stale watch，jccperception 旁观卡死/异常退出并上报遥测端点；关闭不写心跳不投递，ADR 0269 二期） |
| `PerceptionRecommendations` | false | `JCC_PERCEPTION_RECOMMENDATIONS` | 结构化感知推荐与 PERCEPTION_DECISION 协议（DSG078 P0 试点期默认关闭；关闭退回纯文本事件，不注入选项不剥离协议行） |
| `PerceptionLedger` | true | `JCC_PERCEPTION_LEDGER` | 感知台账（条件评估/投递/决策/执行 append-only JSONL；关闭不写记录，写入失败只告警不阻断主任务，DSG078） |
| `PerceptionExperiments` | false | `JCC_PERCEPTION_EXPERIMENTS` | 感知 A/B 实验分流与曝光（关闭时不做随机化、不改推荐策略，DSG078 P2） |
| `DToT` | true | `JCC_DTOT` | D-ToT 确定性前置检查 |
| `DebugLog` | false | `JCC_DEBUGLOG` | 调试日志 |
| `BackgroundWaitTarget` | true | `JCC_BG_WAIT_TARGET` | 后台等待目标身份与摘要分组 |
| `NotifyCompaction` | true | `JCC_NOTIFY_COMPACT` | 后台通知断言/事实压实 |
| `BuildSingleEntry` | true | `JCC_BUILD_SINGLE_ENTRY` | 编译单一入口 |
| `TeamRoundRobin` | false | `JCC_TEAM_ROUND_ROBIN` | 轮盘辩论发言模式 |
| `RepoCaseAudit` | true | `JCC_REPO_CASE_AUDIT` | 仓库大小写体检 |
| `DeletionConfirm` | true | `JCC_DELETION_CONFIRM` | 删除确认：只控制 DeletionConfirmNode 首次 hash 提示；Ask 授权与硬闸永远保留 |
| `DeletionProtectSystemPaths` | true | `JCC_DELETION_PROTECT_SYSTEM_PATHS` | 删除路径黑名单（系统盘/Windows/Program Files/用户敏感目录/.git/数据库文件） |
| `DeletionSoftDelete` | true | `JCC_DELETION_SOFT_DELETE` | 删除优先移入隔离区（.jcc/trash），保留期后再物理清除 |
| `DurationConfirm` | true | `JCC_DURATION_CONFIRM` | 时长参数单位防错门卫（ADR 0216，超阈值秒/毫秒二阶段确认；显式 false 才关闭） |
| `ToolLifecycle` | true | `JCC_TOOL_LIFECYCLE_FSM` | 工具调用生命周期状态机（Declared/前台/托管/终态；关闭回退旧版执行分流） |
| `AllBackground` | true | `JCC_ALL_BACKGROUND` | 所有业务工具后台启动；控制面 tool_task_* 仍前台；等待用 tool_task_wait |
| `AllForeground` | false | `JCC_ALL_FOREGROUND` | 全前台执行方案总开关（AB 实验臂；开启后模型可见的工具与子代理同步等待并直接返回结果，覆盖 AllBackground，ADR 0253） |
| `AllForegroundTools` | true | `JCC_ALL_FOREGROUND_TOOLS` | 全前台-工具域子开关（挂在 AllForeground 下，默认随总开关生效；关闭回退 AllBackground 分流，ADR 0253） |
| `AllForegroundSubagents` | true | `JCC_ALL_FOREGROUND_SUBAGENTS` | 全前台-子代理域子开关（挂在 AllForeground 下，默认随总开关生效；关闭回退子代理默认后台，ADR 0253） |
| `ContextHandoff` | false | `JCC_CONTEXT_HANDOFF` | 上下文交接总开关（AB 实验臂；关闭时逐位走现有渐进式压缩，开启后进入交接文档 + 硬切窗口 + 档案检索路径，DSG082） |
| `ContextHandoffShadow` | true | `JCC_CONTEXT_HANDOFF_SHADOW` | 上下文交接影子模式（挂在 ContextHandoff 下，默认启用；只写交接文档与实验台账，不切窗口不改历史，DSG082） |
| `ContextHandoffHistorySearch` | true | `JCC_CONTEXT_HANDOFF_HISTORY_SEARCH` | 上下文交接档案检索（挂在 ContextHandoff 下，默认启用；正式模式暴露 recall_history，关闭用于消融档案检索贡献，DSG082） |
| `AiSlashInvoke` | false | `JCC_AI_SLASH_INVOKE` | AI 主动斜杠命令总开关（默认关闭；开启后模型可见通用入口 slash_call，活会话回合末执行白名单命令，DSG084） |
| `AiSlashInvokeShadow` | true | `JCC_AI_SLASH_INVOKE_SHADOW` | AI 主动斜杠命令影子模式（挂在 AiSlashInvoke 下，默认启用；只落调用意图台账不执行命令，DSG084） |
| `AiSlashInvokeCompact` | true | `JCC_AI_SLASH_INVOKE_COMPACT` | AI 主动斜杠命令压缩白名单（挂在 AiSlashInvoke 下，默认启用；关闭时白名单内也拒绝 compact，DSG084） |
| `ContextMapFold` | false | `JCC_CONTEXT_MAP_FOLD` | MapReduce 上下文折叠总开关（默认关闭；开启后压缩走分块 map → reduce → map 索引，DSG084） |
| `ContextMapFoldShadow` | true | `JCC_CONTEXT_MAP_FOLD_SHADOW` | MapReduce 上下文折叠影子模式（挂在 ContextMapFold 下，默认启用；只写索引与台账，不切窗口不改历史，DSG084） |
| `ContextMapRetrieval` | true | `JCC_CONTEXT_MAP_RETRIEVAL` | 上下文地图按需检索（挂在 ContextMapFold 下，默认启用；正式臂注入 map 指针并允许 recall_map 按需发现，关闭用于消融，DSG084） |
| `LongTaskPump` | true | `JCC_LONG_TASK_PUMP` | 长任务每小时目标复核与停手闸泵送总开关；提醒先对照最初目标，偏航/无进展/未授权高风险操作时立即停手汇报 |
| `LongTaskPumpMainOnly` | true | `JCC_LONG_TASK_PUMP_MAIN_ONLY` | 长任务泵仅主代理（挂在 LongTaskPump 下，默认启用；关闭时子代理也接收小时泵，用于消融/回退，ADR 0223） |
| `ToolWatchdog` | true | `JCC_TOOL_WATCHDOG` | 后台任务健康看门狗；超怀疑阈值提示诊断，超升级阈值要求 AI 检查进程/锁/通信/邮箱并决定取消或换工具 |
| `ToolWatchdogAutoRecovery` | true | `JCC_WATCHDOG_AUTO_RECOVERY` | 看门狗只读任务受限自动恢复（升级态且幂等分类为只读时取消并重启一次；写入/未知类只升级不自动重试） |
| `UpdateCheck` | true | `JCC_UPDATE_CHECK` | 启动时后台检查更新（间隔由 settings 的 update.checkIntervalHours 控制，0=每次打开；autoUpdate=true 自动下载替换，否则只提示；/upgrade 手动入口不受此开关影响） |
| `GitHubApiDynamicRouting` | true | `JCC_GITHUB_API_DYNAMIC_ROUTING` | GitHub API 动态路由（路由池+健康冷却+限流/滥用/5xx/传输失败自动切换；关闭回退单路由，ADR 0229） |
| `GitHubApiLatencyRouting` | true | `JCC_GITHUB_API_LATENCY_ROUTING` | GitHub API 延迟路由（实测延迟排序路由池：冷启动并发 HEAD 探测、预算内等待首个样本、跨进程 TTL 缓存；关闭只用主备原始顺序，ADR 0230） |
| `ToolTransientRetry` | true | `JCC_TOOL_TRANSIENT_RETRY` | 工具瞬态失败托管重试（DSG066：仅显式声明 retry transient 的只读长跑工具；结构化瞬态码 EF005/EF006 由托管层按预算自动重试，任务保持 Running；关闭退回瞬态即终态） |
| `GhCiFailureLogs` | true | `JCC_GH_CI_FAILURE_LOGS` | CI 失败时自动并行落盘失败 job 完整日志并提示 AI 读取（DSG066 P8：gh_run_wait / gh_run_watch / gh_pr_wait；关闭退回只给内联摘录） |
| `ToolExposureOverride` | true | `JCC_TOOL_EXPOSURE_OVERRIDE` | 工具暴露 override 与首轮 CLI 组列表生效（DSG068 D7：关闭后无视 tool_exposure.yaml 的 overrides 与 first_prompt.cli_groups，按 tiers 默认值回退到首轮恒 4 个一级工具） |
| `ToolExposureGate` | true | `JCC_TOOL_EXPOSURE_GATE` | 工具暴露逐工具门控总开关（默认启用；开启后按 tool_exposure.yaml 的 tools/dynamic_tools 逐工具通道与门控解析暴露面，支持 on_error / within_time_window 等可组合门控；关闭回退 DSG068 静态暴露与 DSG084 遗留动态入口，ADR 0266） |
| `ToolExposureGateOnError` | true | `JCC_TOOL_EXPOSURE_GATE_ON_ERROR` | 工具暴露门控-报错条件子开关（默认启用；挂在 ToolExposureGate 下，开启后 on_error 工具仅在最近一次工具调用失败后暴露、下一次成功调用收回；关闭时 on_error 条件恒不满足、相关工具不暴露，ADR 0266） |
| `ToolExposureGateTimeWindow` | true | `JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW` | 工具暴露门控-时间窗口条件子开关（默认启用；挂在 ToolExposureGate 下，开启后 within_time_window 工具只在触发后的窗口内可调用、超时自动收回；关闭时忽略窗口限制、仅受其余触发条件约束，ADR 0266） |
| `CliPreflight` | true | `JCC_CLI_PREFLIGHT` | 开机预检总开关（默认启用；启动时探测一次各 CLI 组可执行文件是否在当前机器可用并缓存为会话级清单，供首轮提示词目录与 jcc tool call 命令解析共用；关闭回退静态目录与旧版 Windows-only .exe 解析） |
| `CliPreflightPromptCatalog` | true | `JCC_CLI_PREFLIGHT_PROMPT_CATALOG` | 开机预检-提示词目录子开关（挂 CliPreflight 下；开启后首轮提示词按预检结果隐藏缺失可执行文件的组并展示当前平台真实可执行名（Windows 带 .exe，macOS/Linux 无后缀）；关闭时提示词仍按 cli_groups.yaml 静态全列） |
| `CliPreflightExeResolution` | true | `JCC_CLI_PREFLIGHT_EXE_RESOLUTION` | 开机预检-命令路径解析子开关（挂 CliPreflight 下；开启后 jcc tool call 分组 exe 定位走跨平台 CliGroupLocator（含 PATH 兜底与非 .exe 平台命名）；关闭时回退旧版 Windows-only jcc-tool-<组>.exe 解析） |
| `ToolTrace` | true | `JCC_TOOL_TRACE` | 工具执行结构化 trace（JSONL + jcc trace 摘要，默认脱敏截断；关闭不写新记录，DSG071） |
| `EnvironmentInbox` | true | `JCC_ENVIRONMENT_INBOX` | 环境事件惰性收件箱（记录 git HEAD/分支等变化，jcc inbox 按需读摘要；关闭不记录，DSG071） |
| `BotPersonality` | true | `JCC_BOT_PERSONALITY` | Bot 首次提示词追加 personality 偏好段（喜欢/不喜欢；关闭忽略 YAML 字段，DSG071） |
| `ComputerUseExtended` | true | `JCC_COMPUTER_USE_EXTENDED` | Computer Use 扩展动作总开关（scroll/hold_key/clipboard/select_text/mouse_input；关闭回退为不暴露新工具，TASK343） |
| `CoordinateVerify` | true | `JCC_COORDINATE_VERIFY` | 光标落点回读校验（SetCursorPos→GetCursorPos 比对；关闭跳过校验，TASK343） |
| `GoalLoop` | true | `JCC_GOAL_LOOP` | Goal 执行总开关（关闭拒绝 /goal 启动） |
| `MouseInputExtended` | true | `JCC_MOUSE_INPUT_EXTENDED` | 鼠标输入增强（点击/拖拽带修饰键、x/y 省略=当前光标、按下/松开在当前光标；关闭拒绝修饰键且坐标必填，TASK345） |
| `WorktreeAutoReclaim` | true | `JCC_WORKTREE_AUTO_RECLAIM` | 子代理 worktree 自动回收总开关（任务自然结束回收无变更 worktree + 会话启动清扫残留；关闭恢复仅显式 worktree_remove 语义，TASK346） |
| `WorktreeReclaimOnComplete` | true | `JCC_WORKTREE_RECLAIM_ON_COMPLETE` | 子代理任务自然结束后自动回收 worktree（无未提交变更且无独有提交才删，有变更保留；关闭不回收，TASK346） |
| `WorktreeReclaimOnStartup` | true | `JCC_WORKTREE_RECLAIM_ON_STARTUP` | 会话启动与后台家政清扫当前工作区 .jcc/worktrees 下超过宽限期的干净无独有提交临时 worktree（关闭不扫描，TASK346） |
| `MetaMemory` | true | `JCC_META_MEMORY` | 项目常驻元记忆固定字符预算闭环总开关（默认启用；关闭保持既有 memory 段双路径读取与通用文件工具语义，TASK361） |
| `MetaMemoryInject` | true | `JCC_META_MEMORY_INJECT` | 每回合注入项目常驻字符预算元记忆（读 .jcc/MEMORY.md，带预算头/超限截断提示；关闭回退 MemorySection 既有双路径无上限读取，TASK361） |
| `MetaMemoryWriteTool` | true | `JCC_META_MEMORY_WRITE_TOOL` | 启用 LLM 专用写工具 memory_meta_write（整篇覆盖+超限拒绝不落盘；关闭时工具拒绝写入，元记忆只读注入，TASK361） |
| `MetaMemoryWriteGuard` | true | `JCC_META_MEMORY_WRITE_GUARD` | 写入防御链 guard-meta-memory 步骤拦截通用 file_write/file_edit 等改写元记忆路径（关闭不拦截，TASK361） |
| `MetaMemoryTopicLayers` | true | `JCC_META_MEMORY_TOPIC_LAYERS` | 项目记忆索引+主题分层：每回合只注入 .jcc/memory/MEMORY.md 索引，正文按需读主题文件，写入口 memory_topic_write/archive（关闭回退扁平 .jcc/MEMORY.md，ADR 0249） |
| `MemoryFreshness` | true | `JCC_MEMORY_FRESHNESS` | 记忆时效提示总开关（默认启用；关闭回退改造前无提示语义，ADR 0251） |
| `MemoryFreshnessPromptNotice` | true | `JCC_MEMORY_FRESHNESS_PROMPT_NOTICE` | 统一中文记忆时效提示（默认启用；关闭回退既有英文提示，ADR 0251） |
| `UtcDateLedger` | true | `JCC_UTC_DATE_LEDGER` | UTC 日历口径总开关（默认启用；关闭回退改造前的本地日期与双读时钟口径，ADR 0268） |
| `UtcDateLineDual` | true | `JCC_UTC_DATE_LINE_DUAL` | 环境节日期行 UTC 与本地日期双标注（默认启用；关闭回退只输出本地日期，ADR 0268） |
| `UtcDailyLogAnchor` | true | `JCC_UTC_DAILY_LOG_ANCHOR` | 每日日志时间锚定 UTC：单次取时钟且标题标注 UTC（默认启用；关闭回退双读时钟与无标记标题，ADR 0268） |
| `UtcFreshnessCalendarDays` | true | `JCC_UTC_FRESHNESS_CALENDAR_DAYS` | 记忆时效天数按 UTC 日历日差（默认启用；关闭回退按经过 24 小时向下取整，ADR 0268） |
| `MemoryWiring` | true | `JCC_MEMORY_WIRING` | 记忆模块接线修复总开关（默认启用；关闭回退修复前各接入点语义，TASK360） |
| `MemoryWiringRememberSkill` | true | `JCC_MEMORY_WIRING_REMEMBER_SKILL` | remember 技能改用 memory_meta_write 并携带结构化参数（关闭回退旧技能定义，TASK360） |
| `MemoryWiringPostSampling` | true | `JCC_MEMORY_WIRING_POST_SAMPLING` | Post-sampling 回调从 DI 自动注册到管理器（关闭不自动注册，TASK360） |
| `MemoryWiringExtractMeta` | true | `JCC_MEMORY_WIRING_EXTRACT_META` | ExtractMemories 子代理改为合并写入规范元记忆 .jcc/MEMORY.md（关闭回退 .jcc/memory 主题文件模式，TASK360） |
| `MemoryWiringMemoryCommand` | true | `JCC_MEMORY_WIRING_MEMORY_COMMAND` | /memory 命令与 MemoryPaths 统一到 memdir 实际目录并展示元记忆（关闭回退旧目录展示，TASK360） |
| `MemoryWiringDreamPersist` | true | `JCC_MEMORY_WIRING_DREAM_PERSIST` | Dream 整合结果落盘到规范元记忆 .jcc/MEMORY.md（关闭只记录 DreamTurn 不落盘，TASK360） |
| `SandboxTimeoutGuard` | true | `JCC_SANDBOX_TIMEOUT_GUARD` | 沙箱执行超时兜底防护总开关（默认启用；关闭回退改造前「超时只告知不兜底」语义，TASK366） |
| `SandboxTimeoutAutoStop` | true | `JCC_SANDBOX_TIMEOUT_AUTO_STOP` | 沙箱超时后等待 AI 决策的宽限期到期自动终止（关闭则超时后一直等 AI 决策，TASK366） |
| `ToolTaskBudget` | true | `JCC_TOOL_TASK_BUDGET` | 后台任务运行时长预算总开关（默认启用；关闭后摘要不再带预算提示，TASK366） |
| `ToolTaskBudgetNotice` | true | `JCC_TOOL_TASK_BUDGET_NOTICE` | 后台任务接近预算软提示（关闭只记预算不注入提示，TASK366） |
| `SwarmFormation` | false | `JCC_SWARM_FORMATION` | 蜂群编队总开关（默认关闭；开启后主代理可用 7 个 swarm_* 控制工具，关闭时工具 fail-closed；关闭不撤回在途蜜蜂的边界与禁编译守卫，DSG080） |
| `SwarmFormationShadow` | true | `JCC_SWARM_FORMATION_SHADOW` | 蜂群影子模式（默认开；只校验并落 Shadow 记录返回 shadow=true，不跑蜂不发终态事件，DSG080） |
| `SwarmFormationRoleIsolation` | true | `JCC_SWARM_FORMATION_ROLE_ISOLATION` | 蜂群编队角色隔离守卫与 DeniedTools 注入（关闭回退旧行为；ctl 硬扣除不随开关放开，DSG080） |
| `SwarmFormationBeeBuildDeny` | true | `JCC_SWARM_FORMATION_BEE_BUILD_DENY` | 蜜蜂禁编译守卫（默认开；关闭回退旧行为且保留编译队列兜底；总开关关闭不撤回在途守卫，DSG080） |
| `SwarmFormationModel` | false | `JCC_SWARM_FORMATION_MODEL` | 蜂群模型透传（默认关；开启后 AtomicTaskSpec.model / 节点 model 生效，JCC_SUBAGENT_MODEL 优先，DSG080） |
| `SwarmFormationTuiSnapshot` | true | `JCC_SWARM_FORMATION_TUI_SNAPSHOT` | 蜂群快照推送到 TUI 蜂群卡片（默认开；关闭后回合结束边界不推送蜂群树，卡片不出；总开关关闭时无蜂群可推） |
| `UnifiedClarification` | true | `JCC_UNIFIED_CLARIFICATION` | 统一澄清模块总开关（默认启用；开启后 /ask 与 /goal 共用同一份澄清契约：模糊才触发/第一轮只澄清/兜底检索/实现路径图/确认后完成，关闭回退两侧旧提示词，TASK368） |
| `ClarificationPathDiagram` | true | `JCC_CLARIFICATION_PATH_DIAGRAM` | 澄清总结附实现路径图（默认启用；挂在 UnifiedClarification 下，开启后要求出 Mermaid 实现路径图 + 验收位置 + 「你怎么测」表并写进项目文档，关闭只保留统一澄清问答不出图，TASK368） |
| `ClarificationArchitectureAdvice` | true | `JCC_CLARIFICATION_ARCHITECTURE_ADVICE` | 澄清追加调研现状/架构建议/用法倒推验收/回答自明四段（默认启用；挂在 UnifiedClarification 下，开启后要求先查项目现状、给架构候选、从用户用法倒推验收并要求每轮真机二值验收与回答自明，关闭保持 TASK368 契约不变，TASK369） |
| `LoginGuide` | true | `JCC_LOGIN_GUIDE` | 人性化登录引导（默认启用；TUI /login 展示供应商注册网址、默认接入点与手改文件，GUI 注入登录引导面板；关闭回退原登录提示） |
| `LoginGuideOpenBrowser` | true | `JCC_LOGIN_GUIDE_OPEN_BROWSER` | 登录引导打开供应商注册页（默认启用；挂在 LoginGuide 下，TUI 输入 o 打开浏览器、GUI 展示可点击链接；关闭只展示网址供手动复制） |
| `CustomVendor` | true | `JCC_CUSTOM_VENDOR` | 自定义供应商总开关（默认启用；开启后 TUI /vendor add\|test\|remove 与 GUI 供应商面板可新增自定义协议/接入点/模型/思考深度/API Key，写入 ~/.jcc/vendors.yml 与 auth.yml；关闭隐藏入口与命令） |
| `CustomVendorTestConnection` | true | `JCC_CUSTOM_VENDOR_TEST` | 自定义供应商连接测试（默认启用；挂在 CustomVendor 下，开启后 TUI /vendor test 与 GUI「测试连接」按钮实际发起模型列表探测，关闭后只保存配置不发起探测） |
| `PromptWorkflowInverted` | false | `JCC_PROMPT_WORKFLOW_INVERTED` | 提示词工作流倒置总开关（AB 实验臂；开启后按 assembly_plans.yaml 重排静态段并输出 acceptance_first，关闭时默认提示词逐字节不变，ADR 0257） |
| `PromptWorkflowInvertedOrder` | true | `JCC_PROMPT_WORKFLOW_INVERTED_ORDER` | 提示词工作流倒置-顺序子开关（挂在 PromptWorkflowInverted 下，默认启用；开启仅重排静态段，关闭回退 sections.yaml 默认顺序，ADR 0257） |
| `PromptWorkflowInvertedContent` | true | `JCC_PROMPT_WORKFLOW_INVERTED_CONTENT` | 提示词工作流倒置-文案子开关（挂在 PromptWorkflowInverted 下，默认启用；开启输出 acceptance_first 新段，关闭是纯顺序臂，ADR 0257） |
| `ProjectFootprintGuard` | true | `JCC_PROJECT_FOOTPRINT_GUARD` | 用户工程防污染总开关（默认启用；挂在子开关 ProjectFootprintGitExclude 等之上，关闭后防御全部回退旧行为，ADR 0258） |
| `ProjectFootprintGitExclude` | true | `JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE` | 项目足迹本地排除（默认启用；挂在 ProjectFootprintGuard 下，开启后把项目本地 .jcc/ 幂等写入 git common dir 的 info/exclude，不改 .gitignore 与 git 配置，ADR 0258） |
| `ProjectFootprintAttributionGuard` | true | `JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD` | commit/PR AI 署名守卫（默认启用；挂在 ProjectFootprintGuard 下，开启后 git_commit 与 /commit 拒绝 AI 署名并提示重写，gh_pr_create/gh_pr_edit 剥离标题与正文署名行，ADR 0258） |
| `ProjectFootprintWorktreeHooks` | true | `JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS` | worktree hooksPath 收敛（默认启用；挂在 ProjectFootprintGuard 下，开启后 WorktreeConfigMiddleware 不再执行 git config core.hooksPath 改写用户仓库共享配置，ADR 0258） |
| `ProjectFootprintCommitConstraintHiding` | true | `JCC_PROJECT_FOOTPRINT_COMMIT_CONSTRAINT_HIDING` | git_commit 约束回显拦截（默认启用；挂在 ProjectFootprintGuard 下，开启后拒绝把元指令/规则约束写进 commit 消息，FIX021） |
| `ReviewConvergence` | true | `JCC_REVIEW_CONVERGENCE` | 审核闭环收敛总开关（默认开启；开启后审核发现账本/按类计数/去重/存量分流/增量复审提示/失败轮与返工熔断/严重度与连续 clean round 生效；关闭回退旧单发审查与旧闸门行为，ADR 0261，TASK382） |
| `ReviewConvergenceWorkflow` | true | `JCC_REVIEW_CONVERGENCE_WORKFLOW` | 审核闭环收敛-单入口工作流子开关（默认开启；挂在 ReviewConvergence 下，开启后 /review 启动审核鱼群工作流 + review_workflow 提示段 + 关键词注入 + 主机阶段门禁；关闭时总开下只做护栏、/review 旧单发，ADR 0261，TASK382） |
| `UnifiedConfigCenter` | true | `JCC_UNIFIED_CONFIG_CENTER` | 通用用户配置中心总开关（默认启用；开启后 TUI /config guide 多步交互与 GUI config/* RPC 及注入面板共用 L1 共享目录读写 settings.yml 公开键；关闭回退原 /config 用法并隐藏 GUI 入口，ADR 0262） |
| `UnifiedConfigCenterOpenDocument` | true | `JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT` | 通用用户配置中心打开配置文件子开关（默认启用；挂在 UnifiedConfigCenter 下，开启后 GUI 面板显示「打开 settings.yml」且 config/openDocument 调系统默认程序，关闭只展示文件路径，ADR 0262） |
| `SkillCatalog` | true | `JCC_SKILL_CATALOG` | 技能目录统一化总开关（默认启用；开启后加载内置 SKILL.md 技能与用户技能目录、/skills 统一列出内置/用户/自定义技能并把无效技能文件报错置顶、调用未知技能给出相近建议；关闭回退旧 /skills 行为，TASK383） |
| `SkillCatalogSuggestions` | true | `JCC_SKILL_CATALOG_SUGGESTIONS` | 技能名相近建议子开关（默认启用；挂在 SkillCatalog 下，开启后 /skills info 未知名与 skill 工具未知技能给出「你是不是要找/想用」建议，关闭时只报错不给建议，TASK383） |
| `SkillTagDiscovery` | true | `JCC_SKILL_TAG_DISCOVERY` | 技能标签发现子开关（默认启用；挂在 SkillCatalog 下，开启后 /skills 搜索键并入标签并提供 --tags 词表、--tag 筛选与按标签查找提示，关闭时回退 TASK383 行为，ADR 0263） |
| `SkillListingPaging` | true | `JCC_SKILL_LISTING_PAGING` | 技能列表分页与搜索子开关（默认启用；挂在 SkillCatalog 下，开启后 /skills、选择器、--tags 与 skill_list 支持分页/搜索/截断显示与疑似重复标签提示，关闭回退 TASK384 全量输出行为，ADR 0264） |
| `ToolCatalogUnified` | true | `JCC_TOOL_CATALOG_UNIFIED` | 工具目录统一入口总开关（默认启用；开启后基础工具 read/write/edit/bash 与 CLI 节点共用 jcc tool call/find/help，未知工具/错分组报错首行错误后给相近建议与正确写法；关闭回退旧行为，ADR 0265） |
| `ToolCatalogSuggestions` | true | `JCC_TOOL_CATALOG_SUGGESTIONS` | 工具目录相近名建议子开关（默认启用；挂在 ToolCatalogUnified 下，开启后未知工具/错分组给出「你是不是想用」相近建议，关闭只报错不给建议，ADR 0265） |
| `ReviewMdInstructions` | false | `JCC_REVIEW_MD_INSTRUCTIONS` | REVIEW.md 审查规则文件总开关（默认关闭；开启后 /review 把仓库根与变更文件祖先目录的 REVIEW.md 注入审查提示词，关闭时提示词逐字不变；对齐 Claude Code 2.1.333/2.1.334） |
| `ReviewMdBase` | true | `JCC_REVIEW_MD_BASE` | REVIEW.md 仓库根规则子开关（默认启用；挂在 ReviewMdInstructions 下，关闭时 /review 不读取仓库根 REVIEW.md） |
| `ReviewMdNested` | true | `JCC_REVIEW_MD_NESTED` | REVIEW.md 目录级规则子开关（默认启用；挂在 ReviewMdInstructions 下，关闭时 /review 不读取变更文件祖先目录的 REVIEW.md） |
| `TasksOverviewUnified` | false | `JCC_TASKS_OVERVIEW_UNIFIED` | 会话任务总览总开关（默认关闭；开启后 /tasks list 汇总会话目标、定时任务与对话分支，关闭时列表与旧版逐字一致；对齐 Claude Code 2.1.329） |
| `TasksOverviewGoal` | true | `JCC_TASKS_OVERVIEW_GOAL` | 会话任务总览-目标子开关（默认启用；挂在 TasksOverviewUnified 下，开启后 /tasks list 列出活跃 /goal 目标并允许 /tasks kill 暂停） |
| `TasksOverviewCron` | true | `JCC_TASKS_OVERVIEW_CRON` | 会话任务总览-定时子开关（默认启用；挂在 TasksOverviewUnified 下，开启后 /tasks list 列出 Cron 任务并允许 /tasks kill 删除） |
| `TasksOverviewFork` | true | `JCC_TASKS_OVERVIEW_FORK` | 会话任务总览-分支子开关（默认启用；挂在 TasksOverviewUnified 下，开启后 /tasks list 列出当前会话的 /fork 分支） |
| `MemoryIndexCapWarning` | false | `JCC_MEMORY_INDEX_CAP_WARNING` | 项目记忆索引加载上限告警总开关（默认关闭；开启后 .jcc/memory/MEMORY.md 超 200 行 / 25KB 时启动告警并记诊断，对齐 Claude Code 2.1.354） |
| `MemoryIndexCapPanel` | true | `JCC_MEMORY_INDEX_CAP_PANEL` | 项目记忆索引加载上限-/status 行子开关（默认启用；挂在 MemoryIndexCapWarning 下，开启后 /status 概览追加记忆索引超限行） |
| `ReviewStackComment` | false | `JCC_REVIEW_STACK_COMMENT` | 分支栈审查与 PR 评论总开关（默认关闭；开启后 /review 支持 --stack 分支栈逐层审查与 --comment 发 PR 评论，对齐 Claude Code 2.1.352） |
| `ReviewStackChain` | true | `JCC_REVIEW_STACK_CHAIN` | 分支栈审查子开关（默认启用；挂在 ReviewStackComment 下，开启后 /review --stack 解析分支栈并逐层给出 git diff 命令） |
| `ReviewCommentPost` | true | `JCC_REVIEW_COMMENT_POST` | PR 评论子开关（默认启用；挂在 ReviewStackComment 下，开启后 /review --comment 把每条发现发到它所属分支的 PR） |
| `EvalBuilder` | false | `JCC_EVAL_BUILDER` | 审查评测构建总开关（默认关闭；开启后 /eval-builder 在历史 PR 上对比 REVIEW.md 改动前后的 /review 结果，对齐 Claude Code 2.1.347） |
| `EvalBuilderHistory` | true | `JCC_EVAL_BUILDER_HISTORY` | 审查评测-历史 PR 采样子开关（默认启用；挂在 EvalBuilder 下，开启后 /eval-builder 用 gh 采样最近已合并 PR 并写入提示词） |
| `EvalBuilderBaseline` | true | `JCC_EVAL_BUILDER_BASELINE` | 审查评测-基线 REVIEW.md 子开关（默认启用；挂在 EvalBuilder 下，开启后把仓库根 REVIEW.md 正文作为基线注入提示词） |
| `PluginGitInstall` | false | `JCC_PLUGIN_GIT_INSTALL` | 插件 git 安装总开关（默认关闭；开启后 /plugin install 支持 git 地址 / owner/repo 简写 / URL 克隆进 ~/.jcc/plugins，对齐 Claude Code 2.1.337） |
| `PluginGitInstallClone` | true | `JCC_PLUGIN_GIT_INSTALL_CLONE` | 插件 git 安装-克隆子开关（默认启用；挂在 PluginGitInstall 下，关闭时 git 来源按本地路径处理） |
| `PluginGitInstallManifest` | true | `JCC_PLUGIN_GIT_INSTALL_MANIFEST` | 插件 git 安装-plugin.yaml 检查子开关（默认启用；挂在 PluginGitInstall 下，关闭时克隆后不检查 plugin.yaml 只报克隆完成） |
| `PluginManifestTools` | false | `JCC_PLUGIN_MANIFEST_TOOLS` | 插件清单工具总开关（默认关闭；开启后 /plugin validate、optional-dependencies 检查与 plugins.redirects 重定向生效，对齐 Claude Code 2.1.331~352） |
| `PluginValidate` | true | `JCC_PLUGIN_VALIDATE` | 插件清单校验子开关（默认启用；挂在 PluginManifestTools 下，开启后 /plugin validate <name\|path> 校验 plugin.yaml） |
| `PluginOptionalDeps` | true | `JCC_PLUGIN_OPTIONAL_DEPS` | 插件可选依赖检查子开关（默认启用；挂在 PluginManifestTools 下，开启后校验检查 optional-dependencies 悬空） |
| `PluginRedirects` | true | `JCC_PLUGIN_REDIRECTS` | 插件重定向子开关（默认启用；挂在 PluginManifestTools 下，开启后 enable/disable 按 plugins.redirects 把旧名映射到受管副本） |
| `McpAddWeb` | false | `JCC_MCP_ADD_WEB` | MCP add --web 总开关（默认关闭；开启后 /mcp add <name> <url> --web 按远端 web 连接器添加，对齐 Claude Code 2.1.335） |
| `McpAddWebAuto` | true | `JCC_MCP_ADD_WEB_AUTO` | MCP add --web 自动 http 传输子开关（默认启用；挂在 McpAddWeb 下，开启后未显式给 -t 时自动补 -t http） |
| `McpAddWebCheck` | true | `JCC_MCP_ADD_WEB_CHECK` | MCP add --web 地址校验子开关（默认启用；挂在 McpAddWeb 下，开启后校验地址为 http/https 且 -t 不能是 stdio） |
| `McpTasks` | false | `JCC_MCP_TASKS` | MCP 长时任务总开关（默认关闭；开启后 initialize 声明 tasks 能力，tools/call 返回任务时轮询 tasks/get → tasks/result，对齐 Claude Code MCP tasks） |
| `McpTasksCapability` | true | `JCC_MCP_TASKS_CAPABILITY` | MCP 长时任务-能力声明子开关（默认启用；挂在 McpTasks 下，关闭时 initialize 不声明 tasks 能力） |
| `McpTasksFollow` | true | `JCC_MCP_TASKS_FOLLOW` | MCP 长时任务-跟随轮询子开关（默认启用；挂在 McpTasks 下，关闭时任务型 tools/call 结果按普通工具结果反序列化） |
| `McpServerSkills` | false | `JCC_MCP_SERVER_SKILLS` | MCP 服务器技能总开关（默认关闭；开启后 /skills 列出 MCP 服务器经 skills/list 发布的技能，名称 server:skill，对齐 Claude Code 2.1.332） |
| `McpServerSkillsRead` | true | `JCC_MCP_SERVER_SKILLS_READ` | MCP 服务器技能-读取子开关（默认启用；挂在 McpServerSkills 下，开启时读取 skill://…/SKILL.md 并校验 sha256 摘要，关闭时只按 skills/list 展示名称与描述） |
| `McpSignInPrompt` | false | `JCC_MCP_SIGN_IN_PROMPT` | MCP 工具调用认证提示总开关（默认关闭；开启后 tools/call 返回认证挑战时给出可操作的登录提示，对齐 Claude Code 2.1.349） |
| `McpSignInPromptHint` | true | `JCC_MCP_SIGN_IN_PROMPT_HINT` | MCP 工具调用认证提示-文案子开关（默认启用；挂在 McpSignInPrompt 下，开启时认证挑战返回登录提示文案，关闭时按普通错误结果返回） |
| `McpEvents` | false | `JCC_MCP_EVENTS` | MCP 事件订阅总开关（默认关闭；开启后 /mcp events 可列事件与订阅 webhook，MCP Events 扩展 SEP-3415，对齐 Claude Code 2.1.349） |
| `McpEventsSubscribe` | true | `JCC_MCP_EVENTS_SUBSCRIBE` | MCP 事件订阅-订阅子开关（默认启用；挂在 McpEvents 下，开启时 /mcp events subscribe 可发起订阅，关闭时只能列事件定义） |
| `InterruptHook` | false | `JCC_INTERRUPT_HOOK` | 回合中断 Hook 总开关（默认关闭；开启后回合被取消时派发 Interrupt hook 事件，对齐 Claude Code 2.1.335） |
| `InterruptHookReason` | true | `JCC_INTERRUPT_HOOK_REASON` | 回合中断 Hook-来源子开关（默认启用；挂在 InterruptHook 下，开启时载荷带 source/reason，关闭时只含 sessionId） |
| `PreSkillInlineHook` | false | `JCC_PRE_SKILL_INLINE_HOOK` | 技能内联 Shell 命令 Hook 总开关（默认关闭；开启后技能 / 命令加载时派发 PreSkillShellCommand hook 判定内联命令，对齐 Claude Code 2.1.332） |
| `PreSkillInlineHookStrip` | true | `JCC_PRE_SKILL_INLINE_HOOK_STRIP` | 技能内联 Shell 命令 Hook-剥离子开关（默认启用；挂在 PreSkillInlineHook 下，开启时 hook 拒绝后从正文剥离被拒命令，关闭时只记消息） |
| `UserPromptSubmitContext` | false | `JCC_USER_PROMPT_SUBMIT_CONTEXT` | UserPromptSubmit Hook 上下文总开关（默认关闭；开启后 UserPromptSubmit 载荷附 attachments / model / context_window，对齐 Claude Code 2.1.348 / 2.1.345） |
| `UserPromptSubmitAttachments` | true | `JCC_USER_PROMPT_SUBMIT_ATTACHMENTS` | UserPromptSubmit Hook-附件子开关（默认启用；挂在 UserPromptSubmitContext 下，开启时载荷带 attachments 数组） |
| `UserPromptSubmitRuntime` | true | `JCC_USER_PROMPT_SUBMIT_RUNTIME` | UserPromptSubmit Hook-运行上下文子开关（默认启用；挂在 UserPromptSubmitContext 下，开启时载荷带 model 与 context_window.context_window_size） |
| `HookFailureBlock` | false | `JCC_HOOK_FAILURE_BLOCK` | 钩子失败阻断总开关（默认关闭；开启后声明了 onFailure: block 的钩子执行失败（非零退出 / 异常 / 超时）时升格为阻断，拒绝本次工具执行，对齐 Codex 0.173 / Claude Code 2.1.317） |
| `HookFailureBlockDetail` | true | `JCC_HOOK_FAILURE_BLOCK_DETAIL` | 钩子失败阻断-详情子开关（默认启用；挂在 HookFailureBlock 下，开启时阻断消息带钩子显示名与原始失败原因，关闭时用固定短文案） |
| `WorkflowResume` | false | `JCC_WORKFLOW_RESUME` | 工作流断点恢复总开关（默认关闭；开启后 /workflows resume 按快照跳过已完成步骤、从失败或被中止的步骤继续，对齐 Claude Code 2.1.345） |
| `WorkflowResumeReport` | true | `JCC_WORKFLOW_RESUME_REPORT` | 工作流断点恢复-报告子开关（默认启用；挂在 WorkflowResume 下，开启时恢复前输出已完成步数与下一步，关闭时不输出直接续跑） |
| `RewindSummarize` | false | `JCC_REWIND_SUMMARIZE` | 概括到此总开关（默认关闭；开启后 /rewind summarize <n> 把前 n 条消息概括为摘要并原样保留其后的消息，对齐 Claude Code /rewind 的 Summarize up to here） |
| `RewindSummarizeReport` | true | `JCC_REWIND_SUMMARIZE_REPORT` | 概括到此-回执子开关（默认启用；挂在 RewindSummarize 下，开启时回执输出概括条数与保留条数，关闭时只输出简短提示） |
| `PickerSearch` | false | `JCC_PICKER_SEARCH` | 模型选择器搜索框总开关（默认关闭；开启后 /model 交互选择器在可选模型数超过阈值（默认 25）时显示搜索框，按关键字实时过滤模型，对齐 Claude Code 2.1.334） |
| `PickerSearchHint` | true | `JCC_PICKER_SEARCH_HINT` | 模型选择器搜索框-提示子开关（默认启用；挂在 PickerSearch 下，开启时搜索行显示匹配计数并在无匹配时给出提示，关闭时只显示搜索行与过滤结果） |
| `SandboxFineConfig` | false | `JCC_SANDBOX_FINE_CONFIG` | 沙箱细粒度配置总开关（默认关闭；开启后消费 sandbox.filesystem.ask / sandbox.network.allowLocalPorts / sandbox.allowNewRepositories 三个细粒度键，对齐 Claude Code 2.1.346 / 2.1.352 / 2.1.354） |
| `SandboxAskConfirm` | true | `JCC_SANDBOX_ASK_CONFIRM` | 沙箱细粒度配置-询问确认子开关（默认启用；挂在 SandboxFineConfig 下，开启时引用 sandbox.filesystem.ask 路径的沙箱内命令取消自动免确认并转用户确认提示） |
| `CliTuningParams` | false | `JCC_CLI_TUNING_PARAMS` | CLI 模型参数总开关（默认关闭；开启后 --effort 经 JCC_EFFORT_LEVEL 覆盖推理力度，--verbosity 经 JCC_VERBOSITY 写入请求，对齐 Codex 0.180 codex exec 参数） |
| `CliTuningSummary` | true | `JCC_CLI_TUNING_SUMMARY` | CLI 模型参数-推理摘要子开关（默认启用；挂在 CliTuningParams 下，开启时 --reasoning-summary 经 JCC_REASONING_SUMMARY 写入 Responses 请求 reasoning.summary，关闭时忽略该参数） |
| `MonthlySpend` | false | `JCC_MONTHLY_SPEND` | 月度花费读总开关（默认关闭；开启后 /status 概览显示当月花费与月限额使用率，对齐 Codex 0.178 /status 月度支出） |
| `MonthlySpendAlerts` | true | `JCC_MONTHLY_SPEND_ALERTS` | 月度花费警告子开关（默认启用；挂在 MonthlySpend 下，开启时当月花费达到月限额 70% / 85% 时在 /status 输出告警行） |
| `SlashArgCompletion` | false | `JCC_SLASH_ARG_COMPLETION` | 斜杠命令参数补全总开关（默认关闭；开启后 TUI 斜杠命令支持别名解析、二级/多 token 参数与动态值域补全 — /color /model /mcp /plugin /config /advisor，对齐 Claude Code 2.1.335 / Codex 0.172） |
| `SlashArgEnterTyped` | true | `JCC_SLASH_ARG_ENTER_TYPED` | 斜杠命令参数补全-回车按原文执行子开关（默认启用；挂在 SlashArgCompletion 下，开启时参数建议激活下 Enter 提交输入原文，仅方向键选中某行后 Enter 才接受该行；关闭时恢复 Enter 接受选中建议并执行） |
| `ComposerUndoRedo` | false | `JCC_COMPOSER_UNDO_REDO` | 提示词输入区撤销重做总开关（默认关闭；开启后非 Vim 输入区 Ctrl+Shift+Z 重做，撤销/重做可恢复大段粘贴登记与图片附件，对齐 Codex 0.171） |
| `ComposerUndoAttachments` | true | `JCC_COMPOSER_UNDO_ATTACHMENTS` | 输入区撤销重做-附件恢复子开关（默认启用；挂在 ComposerUndoRedo 下，开启时撤销/重做同步恢复图片附件列表与编号，关闭时只回退文本与粘贴登记） |
| `VimExtraBindings` | false | `JCC_VIM_EXTRA_BINDINGS` | Vim 输入模式扩展键总开关（默认关闭；开启后 NORMAL 模式支持 X 删除前字符、S 替换整行进入插入，对齐 Codex 0.177 的 P/X/S 键位） |
| `VimRedoKey` | true | `JCC_VIM_REDO_KEY` | Vim 扩展键-重做子开关（默认启用；挂在 VimExtraBindings 下，开启时 NORMAL 模式 Ctrl+R 触发重做，与 u 撤销对称） |
| `TuiFocus` | false | `JCC_TUI_FOCUS` | TUI 专注模式总开关（默认关闭；开启后 Ctrl+X o 隐藏后台任务/帮助/排队/建议/消息操作条等辅助面板聚焦对话并保留输入草稿，对齐 Codex 0.179） |
| `TuiFocusHidePanels` | true | `JCC_TUI_FOCUS_HIDE_PANELS` | TUI 专注模式-隐藏辅助面板子开关（默认启用；挂在 TuiFocus 下，开启时隐藏辅助面板，关闭时只切换专注状态不改变布局） |
| `ManagedPolicySettings` | false | `JCC_MANAGED_POLICY_SETTINGS` | 企业托管设置总开关（默认关闭；开启后读取 managed-settings 的 customHeadersHelper 与 lockedEffortLevel 策略，对齐 Claude Code 2.1.340/2.1.341） |
| `ManagedCustomHeaders` | true | `JCC_MANAGED_CUSTOM_HEADERS` | 企业托管设置-动态请求头子开关（默认启用；挂在 ManagedPolicySettings 下，开启时按 managed-settings 的 customHeadersHelper 每请求执行并注入 HTTP 请求头） |
| `ManagedLockedEffort` | true | `JCC_MANAGED_LOCKED_EFFORT` | 企业托管设置-锁定推理力度子开关（默认启用；挂在 ManagedPolicySettings 下，开启时按 managed-settings 的 lockedEffortLevel 锁定 /effort 与自动化覆盖） |
| `TuiTranscriptSelect` | false | `JCC_TUI_TRANSCRIPT_SELECT` | TUI transcript 选择模式总开关（默认关闭；开启后 Ctrl+X [ 进入 transcript 选择模式，支持 Vim 风格 hjkl/w/b/e/0/$ 移动、v/V 选区、yy/yw/y$/yj/yk 等 yank 动作，对齐 Codex 0.179） |
| `TuiTranscriptYank` | true | `JCC_TUI_TRANSCRIPT_YANK` | TUI transcript 选择模式-复制子开关（默认启用；挂在 TuiTranscriptSelect 下，开启时 y/Y 把选中的 transcript 文本写入剪贴板，关闭时只允许浏览和选区不写剪贴板） |
| `TuiWorkspace` | false | `JCC_TUI_WORKSPACE` | TUI 多栏工作区总开关（默认关闭；开启后 Ctrl+X w 或 /workspace 在主对话右侧打开工作区面板，支持文档/代码/图片预览与子代理转录并排视图，对齐 Codex 0.171） |
| `TuiWorkspacePreview` | true | `JCC_TUI_WORKSPACE_PREVIEW` | TUI 多栏工作区-文件预览子开关（默认启用；挂在 TuiWorkspace 下，开启时 /workspace <path> 可在右侧栏预览文档、代码与 PNG 图片） |
| `TuiWorkspaceSubagent` | true | `JCC_TUI_WORKSPACE_SUBAGENT` | TUI 多栏工作区-子代理转录子开关（默认启用；挂在 TuiWorkspace 下，开启时工作区显示子代理面板与最近活动转录） |
| `ConfigListFold` | false | `JCC_CONFIG_LIST_FOLD` | /config list「已知配置项」分组折叠密度（默认关闭；开启后按键前缀分组汇总、默认只列已设置键，/config list all 展开完整清单；关闭保持旧平铺逐字输出） |
| `CompactKeepFirstUser` | false | `JCC_COMPACT_KEEP_FIRST_USER` | 压缩切窗后保留首条用户消息（默认关闭；开启后 handoff/MapReduce 切窗把压缩前最早的一条用户文本消息置顶保留在新窗口，跳过空文本与既往压缩摘要；关闭时逐位沿用既有切窗行为，最早一条用户消息随旧窗口归档） |
| `ConfigListFoldHint` | true | `JCC_CONFIG_LIST_FOLD_HINT` | /config list 分组折叠视图末尾「查看完整清单: /config list all」提示行（挂在 ConfigListFold 下；默认启用；关闭时分组视图不输出该提示行，总开关关闭不进入折叠视图） |
| `CompactKeepFirstUserSkipSummary` | true | `JCC_COMPACT_KEEP_FIRST_USER_SKIP_SUMMARY` | 保留首条用户消息时是否跳过既往压缩摘要消息（总开关 CompactKeepFirstUser 下；默认开启跳过摘要、继续找下一条合格用户消息；关闭时摘要消息也可作为置顶候选，仅跳过 system/tool/空文本） |
| `DiffMultiRepo` | false | `JCC_DIFF_MULTI_REPO` | /diff 多仓库标签页总开关（默认关闭；开启后交互式 /diff 为工作区附加目录中识别出的其它 Git 仓库各生成一个来源 tab，切换到对应 tab 时按该仓库目录取 diff；关闭时来源集合、渲染与左右键切换与旧版逐字一致） |
| `DiffMultiRepoLabel` | true | `JCC_DIFF_MULTI_REPO_LABEL` | /diff 多仓库标签行子开关（默认启用；挂在 DiffMultiRepo 下，开启后为 Repo 来源渲染「  仓库: {标签}」行，关闭只隐藏标签行、Repo 来源 tab 与按仓库取 diff 仍生效） |
| `JccProtocol` | true | `JCC_UNIFIED_PROTOCOL` | JCC 统一协议总开关（ADR 0271；默认启用；关闭时 --jcc-schema/--jcc-complete/--jcc-config/--jcc-object 入口全部不拦截，行为与改造前逐字一致） |
| `JccProtocolSchema` | true | `JCC_UNIFIED_PROTOCOL_SCHEMA` | JCC 协议 --jcc-schema 子开关（默认启用；挂在 JccProtocol 下，关闭时该入口不被拦截、落回原有未知参数处理路径） |
| `JccProtocolHelp` | true | `JCC_UNIFIED_PROTOCOL_HELP` | JCC 协议 --help 渲染格式子开关（默认启用；挂在 JccProtocol 下，关闭时 --help-format 非 text 格式被拒绝、仅保留 Text 输出） |
| `JccProtocolComplete` | true | `JCC_UNIFIED_PROTOCOL_COMPLETE` | JCC 协议 --jcc-complete 补全入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口不被拦截、落回原有未知参数处理路径） |
| `JccProtocolConfig` | true | `JCC_UNIFIED_PROTOCOL_CONFIG` | JCC 协议 --jcc-config 配置空间入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口不被拦截、落回原有未知参数处理路径） |
| `JccProtocolObject` | true | `JCC_UNIFIED_PROTOCOL_OBJECT` | JCC 协议 --jcc-object 对象空间入口子开关（默认启用；挂在 JccProtocol 下，关闭时该入口不被拦截、落回原有未知参数处理路径） |
| `JccProtocolPeer` | true | `JCC_UNIFIED_PROTOCOL_PEER` | JCC 协议跨 exe 发现与补全子开关（默认启用；挂在 JccProtocol 下，关闭时 --jcc-exes 与 --jcc-complete --exe 不被拦截） |

## 安全阈值（thresholds）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `DeletionWarnBytes` | 536870912 | `JCC_DELETION_WARN_BYTES` | 删除容量硬闸（0.5GB，达到即强制人工确认/拒绝） |
| `DeletionCautionBytes` | 1048576 | `JCC_DELETION_CAUTION_BYTES` | 删除容量软阈（超过即触发二阶段确认） |
| `DeletionScanMaxFiles` | 200000 | `JCC_DELETION_SCAN_MAX_FILES` | 删除容量扫描文件数上限 |
| `DeletionScanBudgetMs` | 1500 | `JCC_DELETION_SCAN_BUDGET_MS` | 删除容量扫描时限（毫秒） |
| `DeletionMaxFiles` | 1000 | `JCC_DELETION_MAX_FILES` | 删除文件数硬阈（超过即强制人工确认/拒绝） |
| `DeletionTrashRetentionDays` | 7 | `JCC_DELETION_TRASH_RETENTION_DAYS` | 隔离区保留天数（到期后物理清除） |

## 可调参数（parameters）

### abstractions（310）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `ActiveRuntimeClock.SuspendThresholdMs` | 60000 | `JCC_PARAM_ACTIVE_RUNTIME_CLOCK_SUSPEND_THRESHOLD_MS` | 活动运行时钟的挂起检测阈值（毫秒） |
| `ActorBackpressure.MaxRetries` | 16 | `JCC_PARAM_ACTOR_BACKPRESSURE_MAX_RETRIES` | Actor 背压重试最大次数 |
| `ActorBackpressure.RetryQueueCapacity` | 1024 | `JCC_PARAM_ACTOR_BACKPRESSURE_RETRY_QUEUE_CAPACITY` | Actor 背压重试队列容量 |
| `ActorBackpressure.SendTimeout1Ms` | 60000 | `JCC_PARAM_ACTOR_BACKPRESSURE_SEND_TIMEOUT1_MS` | ActorBackpressure SendTimeout（时长；默认 1 分钟） |
| `ActorBackpressure.SendTimeout2Ms` | 10000 | `JCC_PARAM_ACTOR_BACKPRESSURE_SEND_TIMEOUT2_MS` | ActorBackpressure SendTimeout（时长；默认 10 秒） |
| `ActorBackpressure.SendTimeout3Ms` | 60000 | `JCC_PARAM_ACTOR_BACKPRESSURE_SEND_TIMEOUT3_MS` | ActorBackpressure SendTimeout（时长；默认 1 分钟） |
| `ActorBackpressure.SendTimeoutMs` | 30000 | `JCC_PARAM_ACTOR_BACKPRESSURE_SEND_TIMEOUT_MS` | ActorBackpressure SendTimeout（时长；默认 30 秒） |
| `ActorBase.AskTimeoutMs` | 10000 | `JCC_PARAM_ACTOR_BASE_ASK_TIMEOUT_MS` | Actor Ask 等待超时（毫秒） |
| `ActorBase.BackoffBaseDelayMs` | 100 | `JCC_PARAM_ACTOR_BASE_BACKOFF_BASE_DELAY_MS` | Actor Ask 重试退避基础延迟（毫秒） |
| `ActorBase.BackoffMaxDelayMs` | 5000 | `JCC_PARAM_ACTOR_BASE_BACKOFF_MAX_DELAY_MS` | Actor Ask 重试退避最大延迟（毫秒） |
| `ActorBase.BackoffMaxExponent` | 10 | `JCC_PARAM_ACTOR_BASE_BACKOFF_MAX_EXPONENT` | Actor Ask 重试退避指数上限 |
| `ActorBase.BackpressureMaxRetries` | 16 | `JCC_PARAM_ACTOR_BASE_BACKPRESSURE_MAX_RETRIES` | 背压重试最大次数 |
| `ActorBase.DefaultChannelCapacity` | 2048 | `JCC_PARAM_ACTOR_BASE_DEFAULT_CHANNEL_CAPACITY` | 默认通道容量 — 无显式背压配置时使用,统一有界防 OOM |
| `ActorBase.RetryMaxRetries` | 16 | `JCC_PARAM_ACTOR_BASE_RETRY_MAX_RETRIES` | Actor Ask 重试最大次数 |
| `ActorBase.RetrySingleTimeoutMs` | 10000 | `JCC_PARAM_ACTOR_BASE_RETRY_SINGLE_TIMEOUT_MS` | Actor Ask 重试单次超时（毫秒） |
| `ActorGracefulStop.DelayMs` | 10 | `JCC_PARAM_ACTOR_GRACEFUL_STOP_DELAY_MS` | ActorGracefulStop Delay（时长；默认 10 毫秒） |
| `AgentInfo.LastHeartbeatThresholdMs` | 30000 | `JCC_PARAM_AGENT_INFO_LAST_HEARTBEAT_THRESHOLD_MS` | AgentInfo LastHeartbeatThreshold（时长；默认 30 秒） |
| `AgentWorktreeSession.StaleTimeoutMs` | 2592000000 | `JCC_PARAM_AGENT_WORKTREE_SESSION_STALE_TIMEOUT_MS` | AgentWorktreeSession StaleTimeout（时长；默认 30 天） |
| `AnalyticsFileSink.DurationMs` | 5000 | `JCC_PARAM_ANALYTICS_FILE_SINK_DURATION_MS` | AnalyticsFileSink Duration（时长；默认 5 秒） |
| `AnsiStripper.StackAllocThreshold` | 4096 | `JCC_PARAM_ANSI_STRIPPER_STACK_ALLOC_THRESHOLD` | ANSI 剥离栈上缓冲区长度阈值（字符） |
| `AsyncStderrWriter.DurationMs` | 50 | `JCC_PARAM_ASYNC_STDERR_WRITER_DURATION_MS` | AsyncStderrWriter Duration（时长；默认 50 毫秒） |
| `AsyncStderrWriter.MaxQueueSize` | 16384 | `JCC_PARAM_ASYNC_STDERR_WRITER_MAX_QUEUE_SIZE` | MaxQueueSize（abstractions） |
| `AtomicFile.Duration1Ms` | 30000 | `JCC_PARAM_ATOMIC_FILE_DURATION1_MS` | AtomicFile Duration（时长；默认 30 秒） |
| `AtomicFile.DurationMs` | 5000 | `JCC_PARAM_ATOMIC_FILE_DURATION_MS` | AtomicFile Duration（时长；默认 5 秒） |
| `AttentionFatigueDetector.CumulativeWindowMs` | 315360000000 | `JCC_PARAM_ATTENTION_FATIGUE_DETECTOR_CUMULATIVE_WINDOW_MS` | 注意力疲劳统计的累计观察窗口（默认 10 年） |
| `AttentionFatigueDetector.DurationThresholdMs` | 7200000 | `JCC_PARAM_ATTENTION_FATIGUE_DETECTOR_DURATION_THRESHOLD_MS` | AttentionFatigueDetector DurationThreshold（时长；默认 2 小时） |
| `BackgroundEntityReaperService.DurationMs` | 30000 | `JCC_PARAM_BACKGROUND_ENTITY_REAPER_SERVICE_DURATION_MS` | BackgroundEntityReaperService Duration（时长；默认 30 秒） |
| `BackgroundEventTexts.SleepDisplayThresholdMs` | 5000 | `JCC_PARAM_BACKGROUND_EVENT_TEXTS_SLEEP_DISPLAY_THRESHOLD_MS` | BackgroundEventTexts SleepDisplayThreshold（时长；默认 5 秒） |
| `BackgroundHousekeepingService.Duration1Ms` | 86400000 | `JCC_PARAM_BACKGROUND_HOUSEKEEPING_SERVICE_DURATION1_MS` | BackgroundHousekeepingService Duration（时长；默认 1 天） |
| `BackgroundHousekeepingService.DurationMs` | 600000 | `JCC_PARAM_BACKGROUND_HOUSEKEEPING_SERVICE_DURATION_MS` | BackgroundHousekeepingService Duration（时长；默认 10 分钟） |
| `BackgroundHousekeepingService.MarkerValidityMs` | 86400000 | `JCC_PARAM_BACKGROUND_HOUSEKEEPING_SERVICE_MARKER_VALIDITY_MS` | BackgroundHousekeepingService MarkerValidity（时长；默认 1 天） |
| `BackpressureChannel.DurationMs` | 50 | `JCC_PARAM_BACKPRESSURE_CHANNEL_DURATION_MS` | BackpressureChannel Duration（时长；默认 50 毫秒） |
| `BackpressureWriter.BackoffBaseMs` | 100 | `JCC_PARAM_BACKPRESSURE_WRITER_BACKOFF_BASE_MS` | 背压写入重试退避基础间隔（毫秒，按 2^retry 指数放大） |
| `BackpressureWriter.MaxRetries` | 16 | `JCC_PARAM_BACKPRESSURE_WRITER_MAX_RETRIES` | 最大重试次数 |
| `BuildCommandDetector.MaxDepth` | 3 | `JCC_PARAM_BUILD_COMMAND_DETECTOR_MAX_DEPTH` | 包装器递归展开深度上限 — 防构造深层嵌套把解析拖成 O(n^depth)。 |
| `CacheSettings.ExpirationMinutes` | 60 | `JCC_PARAM_CACHE_SETTINGS_EXPIRATION_MINUTES` | 缓存默认过期时间（分钟） |
| `CacheTtlResolver.AnthropicTtlMs` | 300000 | `JCC_PARAM_CACHE_TTL_RESOLVER_ANTHROPIC_TTL_MS` | CacheTtlResolver AnthropicTtl（时长；默认 5 分钟） |
| `CacheTtlResolver.DashScopeTtlMs` | 300000 | `JCC_PARAM_CACHE_TTL_RESOLVER_DASH_SCOPE_TTL_MS` | CacheTtlResolver DashScopeTtl（时长；默认 5 分钟） |
| `CacheTtlResolver.DeepSeekDefaultTtlMs` | 86400000 | `JCC_PARAM_CACHE_TTL_RESOLVER_DEEP_SEEK_DEFAULT_TTL_MS` | CacheTtlResolver DeepSeekDefaultTtl（时长；默认 1 天） |
| `CasRetry.MaxSpinCount` | 100 | `JCC_PARAM_CAS_RETRY_MAX_SPIN_COUNT` | CAS 自旋重试上限（超过判定活锁） |
| `CircuitBreakerConfig.OpenDurationMs` | 30000 | `JCC_PARAM_CIRCUIT_BREAKER_CONFIG_OPEN_DURATION_MS` | CircuitBreakerConfig OpenDuration（时长；默认 30 秒） |
| `CliAuthorizationBroker.GrantLifetimeMs` | 30000 | `JCC_PARAM_CLI_AUTHORIZATION_BROKER_GRANT_LIFETIME_MS` | CLI 一次性授权 grant 存活窗口（毫秒） |
| `CliNodeInheritanceResolver.MaxDepth` | 3 | `JCC_PARAM_CLI_NODE_INHERITANCE_RESOLVER_MAX_DEPTH` | CLI 节点继承链最大深度 |
| `CliNodeRunner.FullHelpEntryLimit` | 20 | `JCC_PARAM_CLI_NODE_RUNNER_FULL_HELP_ENTRY_LIMIT` | CLI 全量帮助直接展示的条目上限 |
| `CliToolAuthorizationClient.ConnectTimeoutMs` | 5000 | `JCC_PARAM_CLI_TOOL_AUTHORIZATION_CLIENT_CONNECT_TIMEOUT_MS` | CLI 授权管道连接超时（毫秒） |
| `CliToolHelp.ToolListPreviewLimit` | 20 | `JCC_PARAM_CLI_TOOL_HELP_TOOL_LIST_PREVIEW_LIMIT` | CLI 工具列表预览条目上限 |
| `ClockSeam.Delay1Ms` | 10 | `JCC_PARAM_CLOCK_SEAM_DELAY1_MS` | ClockSeam Delay（时长；默认 10 毫秒） |
| `ClockSeam.DelayMs` | 30 | `JCC_PARAM_CLOCK_SEAM_DELAY_MS` | ClockSeam Delay（时长；默认 30 毫秒） |
| `ClockSeam.Duration1Ms` | 50 | `JCC_PARAM_CLOCK_SEAM_DURATION1_MS` | ClockSeam Duration（时长；默认 50 毫秒） |
| `ClockSeam.Duration2Ms` | 50 | `JCC_PARAM_CLOCK_SEAM_DURATION2_MS` | ClockSeam Duration（时长；默认 50 毫秒） |
| `ClockSeam.DurationMs` | 1000 | `JCC_PARAM_CLOCK_SEAM_DURATION_MS` | ClockSeam Duration（时长；默认 1 秒） |
| `CompressionOptions.CompressionTimeoutMs` | 5000 | `JCC_PARAM_COMPRESSION_OPTIONS_COMPRESSION_TIMEOUT_MS` | 上下文压缩超时（毫秒） |
| `CompressionOptions.MaxOutputTokens` | 4000 | `JCC_PARAM_COMPRESSION_OPTIONS_MAX_OUTPUT_TOKENS` | 上下文压缩摘要输出最大 Token 数 |
| `CompressionOptions.MaxSummaryLength` | 500 | `JCC_PARAM_COMPRESSION_OPTIONS_MAX_SUMMARY_LENGTH` | 上下文压缩摘要最大字符数 |
| `ConsoleSuppressionGate.RingCap` | 1024 | `JCC_PARAM_CONSOLE_SUPPRESSION_GATE_RING_CAP` | RingCap（abstractions） |
| `ContentReplacementConstants.DefaultMaxResultSizeChars` | 50000 | `JCC_PARAM_CONTENT_REPLACEMENT_CONSTANTS_DEFAULT_MAX_RESULT_SIZE_CHARS` | DefaultMaxResultSizeChars（abstractions） |
| `ContentReplacementConstants.MaxToolResultsPerMessageChars` | 200000 | `JCC_PARAM_CONTENT_REPLACEMENT_CONSTANTS_MAX_TOOL_RESULTS_PER_MESSAGE_CHARS` | MaxToolResultsPerMessageChars（abstractions） |
| `ContentReplacementConstants.PreviewSizeChars` | 2000 | `JCC_PARAM_CONTENT_REPLACEMENT_CONSTANTS_PREVIEW_SIZE_CHARS` | PreviewSizeChars（abstractions） |
| `ContextFoldThresholds.PruneMinimumTokens` | 20000 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_PRUNE_MINIMUM_TOKENS` | 上下文剪裁可剪裁过期结果的 Token 门槛 |
| `ContextFoldThresholds.PruneProtectTokens` | 40000 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_PRUNE_PROTECT_TOKENS` | 上下文剪裁保护最近消息的 Token 阈值 |
| `ContextFoldThresholds.SnipHeadChars` | 8000 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_SNIP_HEAD_CHARS` | 上下文剪裁保留头部字符数 |
| `ContextFoldThresholds.SnipHeadLines` | 40 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_SNIP_HEAD_LINES` | 上下文剪裁保留头部行数 |
| `ContextFoldThresholds.SnipTailChars` | 8000 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_SNIP_TAIL_CHARS` | 上下文剪裁保留尾部字符数 |
| `ContextFoldThresholds.SnipTailLines` | 40 | `JCC_PARAM_CONTEXT_FOLD_THRESHOLDS_SNIP_TAIL_LINES` | 上下文剪裁保留尾部行数 |
| `ContextHierarchyOptions.MaxLayers` | 3 | `JCC_PARAM_CONTEXT_HIERARCHY_OPTIONS_MAX_LAYERS` | 上下文层级最大层数 |
| `ContextHierarchyOptions.TokenThreshold` | 4000 | `JCC_PARAM_CONTEXT_HIERARCHY_OPTIONS_TOKEN_THRESHOLD` | 上下文层级压缩触发 Token 阈值 |
| `CooldownService.DefaultCooldownMs` | 300000 | `JCC_PARAM_COOLDOWN_SERVICE_DEFAULT_COOLDOWN_MS` | CooldownService DefaultCooldown（时长；默认 5 分钟） |
| `CooldownService.DurationMs` | 3600000 | `JCC_PARAM_COOLDOWN_SERVICE_DURATION_MS` | CooldownService Duration（时长；默认 1 小时） |
| `CpuParallelism.DurationMs` | 1000 | `JCC_PARAM_CPU_PARALLELISM_DURATION_MS` | CpuParallelism Duration（时长；默认 1 秒） |
| `CronJitterConfig.OneShotMaxMs` | 90000 | `JCC_PARAM_CRON_JITTER_CONFIG_ONE_SHOT_MAX_MS` | 一次性任务抖动后向提前上限（毫秒） |
| `CronJitterConfig.RecurringCapMs` | 900000 | `JCC_PARAM_CRON_JITTER_CONFIG_RECURRING_CAP_MS` | 重复任务抖动前向延迟上限（毫秒） |
| `CronJitterConfig.RecurringMaxAgeMs` | 604800000 | `JCC_PARAM_CRON_JITTER_CONFIG_RECURRING_MAX_AGE_MS` | 重复任务最大存活时间（毫秒） |
| `CrossProcessLock.ClockSkewToleranceMs` | 2000 | `JCC_PARAM_CROSS_PROCESS_LOCK_CLOCK_SKEW_TOLERANCE_MS` | CrossProcessLock ClockSkewTolerance（时长；默认 2 秒） |
| `CrossProcessLock.DefaultTtlMs` | 15000 | `JCC_PARAM_CROSS_PROCESS_LOCK_DEFAULT_TTL_MS` | CrossProcessLock DefaultTtl（时长；默认 15 秒） |
| `CrossProcessLock.HeartbeatIntervalMs` | 5000 | `JCC_PARAM_CROSS_PROCESS_LOCK_HEARTBEAT_INTERVAL_MS` | CrossProcessLock HeartbeatInterval（时长；默认 5 秒） |
| `CrossProcessLock.MaxLeaseFileBytes` | 32768 | `JCC_PARAM_CROSS_PROCESS_LOCK_MAX_LEASE_FILE_BYTES` | 租约文件超过该大小时心跳触发压缩重写。 |
| `DebounceTracker.DebounceIntervalMs` | 500 | `JCC_PARAM_DEBOUNCE_TRACKER_DEBOUNCE_INTERVAL_MS` | DebounceTracker DebounceInterval（时长；默认 500 毫秒） |
| `EditDiagnosticBuilder.MaxFileLinesForSimilarity` | 5000 | `JCC_PARAM_EDIT_DIAGNOSTIC_BUILDER_MAX_FILE_LINES_FOR_SIMILARITY` | 超过此行数的文件跳过相似度计算（性能保护）。 |
| `EditDiagnosticBuilder.MaxOldStringLinesForDiff` | 100 | `JCC_PARAM_EDIT_DIAGNOSTIC_BUILDER_MAX_OLD_STRING_LINES_FOR_DIFF` | 超过此行数的 oldString 跳过行级 diff（性能保护）。 |
| `EditDiagnosticBuilder.SimilarSnippetContextLines` | 3 | `JCC_PARAM_EDIT_DIAGNOSTIC_BUILDER_SIMILAR_SNIPPET_CONTEXT_LINES` | 相似片段诊断展示的上下文行数 |
| `EditDiagnosticBuilder.SimilarityThreshold` | 0.3 | `JCC_PARAM_EDIT_DIAGNOSTIC_BUILDER_SIMILARITY_THRESHOLD` | 相似度阈值，超过此值才报告 SimilarFound。 |
| `EntityReaperConfig.MaxAgeBeforeLeakWarningMs` | 1800000 | `JCC_PARAM_ENTITY_REAPER_CONFIG_MAX_AGE_BEFORE_LEAK_WARNING_MS` | EntityReaperConfig MaxAgeBeforeLeakWarning（时长；默认 30 分钟） |
| `EntityReaperConfig.ScanIntervalMs` | 60000 | `JCC_PARAM_ENTITY_REAPER_CONFIG_SCAN_INTERVAL_MS` | EntityReaperConfig ScanInterval（时长；默认 1 分钟） |
| `ExponentialBackoff.Duration1Ms` | 30000 | `JCC_PARAM_EXPONENTIAL_BACKOFF_DURATION1_MS` | ExponentialBackoff Duration（时长；默认 30 秒） |
| `ExponentialBackoff.DurationMs` | 200 | `JCC_PARAM_EXPONENTIAL_BACKOFF_DURATION_MS` | ExponentialBackoff Duration（时长；默认 200 毫秒） |
| `FileOperationConfig.ApiImageMaxBase64Size` | 5242880 | `JCC_PARAM_FILE_OPERATION_CONFIG_API_IMAGE_MAX_BASE64_SIZE` | API 图像 base64 编码长度上限（字节） |
| `FileOperationConfig.ImageMaxHeight` | 2000 | `JCC_PARAM_FILE_OPERATION_CONFIG_IMAGE_MAX_HEIGHT` | 客户端最大图像高度（像素）。 TS: IMAGE_MAX_HEIGHT = 2000 |
| `FileOperationConfig.ImageMaxWidth` | 2000 | `JCC_PARAM_FILE_OPERATION_CONFIG_IMAGE_MAX_WIDTH` | 客户端最大图像宽度（像素）。 API 内部会调整超过 1568px 的图像（服务端处理）， 客户端限制稍大以保留质量。 TS: IMAGE_MAX_WIDTH = 2000 |
| `FileOperationConfig.ImageTargetRawSize` | 3932160 | `JCC_PARAM_FILE_OPERATION_CONFIG_IMAGE_TARGET_RAW_SIZE` | 图像压缩目标原始大小上限（字节） |
| `FileOperationConfig.PdfExtractSizeThreshold` | 3145728 | `JCC_PARAM_FILE_OPERATION_CONFIG_PDF_EXTRACT_SIZE_THRESHOLD` | PDF 提取大小阈值（3MB）。 超过此大小的 PDF 需要提取页面而非整文件发送。 TS: PDF_EXTRACT_SIZE_THRESHOLD = 3 * 1024 * 1024 |
| `FileOperationConfig.PdfMaxInlinePageCount` | 10 | `JCC_PARAM_FILE_OPERATION_CONFIG_PDF_MAX_INLINE_PAGE_COUNT` | PDF 内联读取最大页数。 超过此页数的 PDF 必须使用 pages 参数指定范围，不允许一次性读取。 TS: PDF_AT_MENTION_INLINE_THRESHOLD = 10 |
| `FileOperationConfig.PdfMaxPagesPerRead` | 20 | `JCC_PARAM_FILE_OPERATION_CONFIG_PDF_MAX_PAGES_PER_READ` | PDF 单次读取最大页数。 对齐 TS: PDF_MAX_PAGES_PER_READ = 20 |
| `FileOperationConfig.PdfTargetRawSize` | 20971520 | `JCC_PARAM_FILE_OPERATION_CONFIG_PDF_TARGET_RAW_SIZE` | PdfTargetRawSize（abstractions） |
| `FileReadToolPrompt.MaxLinesToRead` | 2000 | `JCC_PARAM_FILE_READ_TOOL_PROMPT_MAX_LINES_TO_READ` | MaxLinesToRead（abstractions） |
| `FileStateCache.DefaultMaxEntries` | 100 | `JCC_PARAM_FILE_STATE_CACHE_DEFAULT_MAX_ENTRIES` | 文件状态缓存默认最大条目数 |
| `FileStateCache.DefaultMaxSizeBytes` | 26214400 | `JCC_PARAM_FILE_STATE_CACHE_DEFAULT_MAX_SIZE_BYTES` | 文件状态缓存默认最大字节数 |
| `FileWatcherActorBase._internalWriteWindowMs` | 5000 | `JCC_PARAM_FILE_WATCHER_ACTOR_BASE_INTERNAL_WRITE_WINDOW_MS` | FileWatcherActorBase _internalWriteWindow（时长；默认 5 秒） |
| `FireAndForgetTracker.CleanupRetain` | 64 | `JCC_PARAM_FIRE_AND_FORGET_TRACKER_CLEANUP_RETAIN` | 已完成任务清理时保留的条目数 |
| `FireAndForgetTracker.CleanupThreshold` | 256 | `JCC_PARAM_FIRE_AND_FORGET_TRACKER_CLEANUP_THRESHOLD` | CleanupThreshold（abstractions） |
| `FrequencyGate.DurationMs` | 60000 | `JCC_PARAM_FREQUENCY_GATE_DURATION_MS` | FrequencyGate Duration（时长；默认 1 分钟） |
| `FrequencyGate.Window1Ms` | 60000 | `JCC_PARAM_FREQUENCY_GATE_WINDOW1_MS` | FrequencyGate Window（时长；默认 1 分钟） |
| `FrequencyGate.WindowMs` | 600000 | `JCC_PARAM_FREQUENCY_GATE_WINDOW_MS` | FrequencyGate Window（时长；默认 10 分钟） |
| `GatewayActor.Duration1Ms` | 30000 | `JCC_PARAM_GATEWAY_ACTOR_DURATION1_MS` | GatewayActor Duration（时长；默认 30 秒） |
| `GatewayActor.DurationMs` | 1000 | `JCC_PARAM_GATEWAY_ACTOR_DURATION_MS` | GatewayActor Duration（时长；默认 1 秒） |
| `GitHubCommandRunner.DefaultStreamingTimeoutMs` | 120000 | `JCC_PARAM_GIT_HUB_COMMAND_RUNNER_DEFAULT_STREAMING_TIMEOUT_MS` | gh 流式执行默认超时（毫秒） |
| `GitHubCommandRunner._initialBackoffMs` | 1000 | `JCC_PARAM_GIT_HUB_COMMAND_RUNNER_INITIAL_BACKOFF_MS` | GitHubCommandRunner _initialBackoff（时长；默认 1 秒） |
| `GitHubCommandRunner._maxBackoffMs` | 10000 | `JCC_PARAM_GIT_HUB_COMMAND_RUNNER_MAX_BACKOFF_MS` | GitHubCommandRunner _maxBackoff（时长；默认 10 秒） |
| `GitHubCommandRunner._timeoutMs` | 30000 | `JCC_PARAM_GIT_HUB_COMMAND_RUNNER_TIMEOUT_MS` | GitHubCommandRunner _timeout（时长；默认 30 秒） |
| `HealthCheckConfig.IntervalMs` | 10000 | `JCC_PARAM_HEALTH_CHECK_CONFIG_INTERVAL_MS` | HealthCheckConfig Interval（时长；默认 10 秒） |
| `HealthCheckConfig.TimeoutMs` | 5000 | `JCC_PARAM_HEALTH_CHECK_CONFIG_TIMEOUT_MS` | HealthCheckConfig Timeout（时长；默认 5 秒） |
| `HostContextSyncService.DurationMs` | 5000 | `JCC_PARAM_HOST_CONTEXT_SYNC_SERVICE_DURATION_MS` | HostContextSyncService Duration（时长；默认 5 秒） |
| `HostElectionService.CancelAfter1Ms` | 2000 | `JCC_PARAM_HOST_ELECTION_SERVICE_CANCEL_AFTER1_MS` | HostElectionService CancelAfter（时长；默认 2 秒） |
| `HostElectionService.CancelAfterMs` | 2000 | `JCC_PARAM_HOST_ELECTION_SERVICE_CANCEL_AFTER_MS` | HostElectionService CancelAfter（时长；默认 2 秒） |
| `HostElectionService.DurationMs` | 3000 | `JCC_PARAM_HOST_ELECTION_SERVICE_DURATION_MS` | HostElectionService Duration（时长；默认 3 秒） |
| `HostElectionService.TimeoutMs` | 10000 | `JCC_PARAM_HOST_ELECTION_SERVICE_TIMEOUT_MS` | HostElectionService Timeout（时长；默认 10 秒） |
| `HousekeepingService.DefaultRetentionDays` | 30 | `JCC_PARAM_HOUSEKEEPING_SERVICE_DEFAULT_RETENTION_DAYS` | 内务清理默认保留天数 |
| `IOThrottleOptions.DefaultDeleteTokenCost` | 5 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_DELETE_TOKEN_COST` | 删除操作默认令牌消耗 |
| `IOThrottleOptions.DefaultMaxConcurrentDeletes` | 3 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_MAX_CONCURRENT_DELETES` | 默认最大并发删除操作数 |
| `IOThrottleOptions.DefaultMaxConcurrentReads` | 10 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_MAX_CONCURRENT_READS` | 默认最大并发读操作数 |
| `IOThrottleOptions.DefaultMaxConcurrentWrites` | 5 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_MAX_CONCURRENT_WRITES` | 默认最大并发写操作数 |
| `IOThrottleOptions.DefaultReadTokenCost` | 1 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_READ_TOKEN_COST` | 读操作默认令牌消耗 |
| `IOThrottleOptions.DefaultTokenBucketCapacity` | 100 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_TOKEN_BUCKET_CAPACITY` | 默认令牌桶容量 |
| `IOThrottleOptions.DefaultTokenRefillRatePerSecond` | 50 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_TOKEN_REFILL_RATE_PER_SECOND` | 默认令牌填充速率（每秒令牌数） |
| `IOThrottleOptions.DefaultWriteTokenCost` | 3 | `JCC_PARAM_IOTHROTTLE_OPTIONS_DEFAULT_WRITE_TOKEN_COST` | 写操作默认令牌消耗 |
| `JccFeatureFlags.DefaultTeamWaterline` | 3 | `JCC_PARAM_JCC_FEATURE_FLAGS_DEFAULT_TEAM_WATERLINE` | 轮盘水位线默认阈值（与 RoundRobinScheduler.DefaultWaterlineThreshold 保持一致）。 |
| `KvStoreTtlCleanupService.Duration1Ms` | 86400000 | `JCC_PARAM_KV_STORE_TTL_CLEANUP_SERVICE_DURATION1_MS` | KvStoreTtlCleanupService Duration（时长；默认 1 天） |
| `KvStoreTtlCleanupService.DurationMs` | 30000 | `JCC_PARAM_KV_STORE_TTL_CLEANUP_SERVICE_DURATION_MS` | KvStoreTtlCleanupService Duration（时长；默认 30 秒） |
| `KvStoreTtlExtensions.RenewSuppressThresholdMs` | 60000 | `JCC_PARAM_KV_STORE_TTL_EXTENSIONS_RENEW_SUPPRESS_THRESHOLD_MS` | KvStoreTtlExtensions RenewSuppressThreshold（时长；默认 1 分钟） |
| `LlmExecutionSettings.MaxTokens` | 4096 | `JCC_PARAM_LLM_EXECUTION_SETTINGS_MAX_TOKENS` | LLM 执行配置默认最大输出 Token 数 |
| `LlmExecutionSettings.TimeoutSeconds` | 120 | `JCC_PARAM_LLM_EXECUTION_SETTINGS_TIMEOUT_SECONDS` | LLM 执行配置默认超时（秒） |
| `LoopLimits.DefaultMaxStopHookReplyRounds` | 5 | `JCC_PARAM_LOOP_LIMITS_DEFAULT_MAX_STOP_HOOK_REPLY_ROUNDS` | 默认 Stop hook 回灌轮次上限。 |
| `LoopLimits.DefaultMaxToolCallIterations` | 128 | `JCC_PARAM_LOOP_LIMITS_DEFAULT_MAX_TOOL_CALL_ITERATIONS` | 默认单回合最大工具调用轮次。 |
| `MailboxBase.DelayMs` | 500 | `JCC_PARAM_MAILBOX_BASE_DELAY_MS` | MailboxBase Delay（时长；默认 500 毫秒） |
| `MailboxBase.SendTimeoutMs` | 10000 | `JCC_PARAM_MAILBOX_BASE_SEND_TIMEOUT_MS` | MailboxBase SendTimeout（时长；默认 10 秒） |
| `MeetingBudget.DefaultTotalUsd` | 200 | `JCC_PARAM_MEETING_BUDGET_DEFAULT_TOTAL_USD` | 会议总池默认上限（USD）。 |
| `MeetingTurnPrompt.MaxContentChars` | 400 | `JCC_PARAM_MEETING_TURN_PROMPT_MAX_CONTENT_CHARS` | 单条历史发言在提示词中的最大保留字符数（避免上下文爆炸）。 |
| `MeshTransport.CancelAfterMs` | 5000 | `JCC_PARAM_MESH_TRANSPORT_CANCEL_AFTER_MS` | MeshTransport CancelAfter（时长；默认 5 秒） |
| `MeshTransport.ConnectRetryBackoffMs` | 100 | `JCC_PARAM_MESH_TRANSPORT_CONNECT_RETRY_BACKOFF_MS` | 连接重试退避基数（毫秒，按尝试次数线性放大）。 |
| `MeshTransport.ConnectRetryLimit` | 3 | `JCC_PARAM_MESH_TRANSPORT_CONNECT_RETRY_LIMIT` | 连接重试上限。 |
| `ModelInfo.DefaultContextWindow` | 200000 | `JCC_PARAM_MODEL_INFO_DEFAULT_CONTEXT_WINDOW` | DefaultContextWindow（abstractions） |
| `ModelPricingTable.DefaultCompletionCostPer1K` | 0.03 | `JCC_PARAM_MODEL_PRICING_TABLE_DEFAULT_COMPLETION_COST_PER1_K` | DefaultCompletionCostPer1K（abstractions） |
| `ModelPricingTable.DefaultPromptCostPer1K` | 0.01 | `JCC_PARAM_MODEL_PRICING_TABLE_DEFAULT_PROMPT_COST_PER1_K` | DefaultPromptCostPer1K（abstractions） |
| `NamedPipeFactory.PipeBufferSize` | 65536 | `JCC_PARAM_NAMED_PIPE_FACTORY_PIPE_BUFFER_SIZE` | 管道缓冲区大小 — 65536 字节(64KB)。 足够容纳多条消息,避免写操作因缓冲区满而阻塞。 历史根因: �' 缓冲区大小为0,写操作阻塞直到对端读取,导致死锁。 |
| `NetworkRetryOptions.BaseDelayMs` | 2000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_BASE_DELAY_MS` | NetworkRetryOptions BaseDelay（时长；默认 2 秒） |
| `NetworkRetryOptions.MaxDelayMs` | 30000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_MAX_DELAY_MS` | NetworkRetryOptions MaxDelay（时长；默认 30 秒） |
| `NetworkRetryOptions.ReconnectBaseDelayMs` | 2000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_RECONNECT_BASE_DELAY_MS` | NetworkRetryOptions ReconnectBaseDelay（时长；默认 2 秒） |
| `NetworkRetryOptions.ReconnectMaxDelayMs` | 300000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_RECONNECT_MAX_DELAY_MS` | NetworkRetryOptions ReconnectMaxDelay（时长；默认 5 分钟） |
| `NetworkRetryOptions.TotalBudgetMs` | 86400000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_TOTAL_BUDGET_MS` | NetworkRetryOptions TotalBudget（时长；默认 1 天） |
| `NetworkRetryOptions.UnattendedHeartbeatIntervalMs` | 30000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_UNATTENDED_HEARTBEAT_INTERVAL_MS` | NetworkRetryOptions UnattendedHeartbeatInterval（时长；默认 30 秒） |
| `NetworkRetryOptions.UnattendedSingleDelayCapMs` | 21600000 | `JCC_PARAM_NETWORK_RETRY_OPTIONS_UNATTENDED_SINGLE_DELAY_CAP_MS` | NetworkRetryOptions UnattendedSingleDelayCap（时长；默认 6 小时） |
| `NotebookReader.LargeOutputThreshold` | 10000 | `JCC_PARAM_NOTEBOOK_READER_LARGE_OUTPUT_THRESHOLD` | Notebook 读取输出视为大输出的阈值（字符） |
| `OutputInterventionPrompts.MaxConsecutiveMalformed` | 3 | `JCC_PARAM_OUTPUT_INTERVENTION_PROMPTS_MAX_CONSECUTIVE_MALFORMED` | 连续畸形输出触发干预的默认次数上限 |
| `PendingConfirmationQueue.DefaultMaxEntries` | 200 | `JCC_PARAM_PENDING_CONFIRMATION_QUEUE_DEFAULT_MAX_ENTRIES` | 默认票据上限 — 超过后丢弃最旧票据，避免长时间运行内存无界增长。 |
| `PendingConfirmationQueue.DefaultTtlMs` | 1800000 | `JCC_PARAM_PENDING_CONFIRMATION_QUEUE_DEFAULT_TTL_MS` | PendingConfirmationQueue DefaultTtl（时长；默认 30 分钟） |
| `PendingConfirmationQueue.MaxArgumentKeyLength` | 64 | `JCC_PARAM_PENDING_CONFIRMATION_QUEUE_MAX_ARGUMENT_KEY_LENGTH` | 参数键名展示上限（字符）。 |
| `PendingConfirmationQueue.MaxArgumentKeys` | 32 | `JCC_PARAM_PENDING_CONFIRMATION_QUEUE_MAX_ARGUMENT_KEYS` | 待确认队列参数快照的键数上限 |
| `PendingConfirmationQueue.MaxArgumentTextLength` | 512 | `JCC_PARAM_PENDING_CONFIRMATION_QUEUE_MAX_ARGUMENT_TEXT_LENGTH` | 待确认队列参数文本截断长度 |
| `PresencePolicy.DefaultErrorThreshold` | 3 | `JCC_PARAM_PRESENCE_POLICY_DEFAULT_ERROR_THRESHOLD` | 聊天室成员连续错误达到即掉线的默认阈值 |
| `ReferenceResolutionOptions.MaxResults` | 50 | `JCC_PARAM_REFERENCE_RESOLUTION_OPTIONS_MAX_RESULTS` | 引用解析最大返回结果数 |
| `ReferenceResolutionOptions.SearchDepth` | 10 | `JCC_PARAM_REFERENCE_RESOLUTION_OPTIONS_SEARCH_DEPTH` | 引用解析最大搜索深度 |
| `ResiliencePolicy.BaseDelayMs` | 1000 | `JCC_PARAM_RESILIENCE_POLICY_BASE_DELAY_MS` | ResiliencePolicy BaseDelay（时长；默认 1 秒） |
| `ResiliencePolicy.IntervalMs` | 5000 | `JCC_PARAM_RESILIENCE_POLICY_INTERVAL_MS` | ResiliencePolicy Interval（时长；默认 5 秒） |
| `ResiliencePolicy.MaxDelayMs` | 30000 | `JCC_PARAM_RESILIENCE_POLICY_MAX_DELAY_MS` | ResiliencePolicy MaxDelay（时长；默认 30 秒） |
| `ResiliencePolicy.OpenDuration1Ms` | 60000 | `JCC_PARAM_RESILIENCE_POLICY_OPEN_DURATION1_MS` | ResiliencePolicy OpenDuration（时长；默认 1 分钟） |
| `ResiliencePolicy.OpenDurationMs` | 30000 | `JCC_PARAM_RESILIENCE_POLICY_OPEN_DURATION_MS` | ResiliencePolicy OpenDuration（时长；默认 30 秒） |
| `ResiliencePolicy.OperationTimeout1Ms` | 30000 | `JCC_PARAM_RESILIENCE_POLICY_OPERATION_TIMEOUT1_MS` | ResiliencePolicy OperationTimeout（时长；默认 30 秒） |
| `ResiliencePolicy.OperationTimeout2Ms` | 30000 | `JCC_PARAM_RESILIENCE_POLICY_OPERATION_TIMEOUT2_MS` | ResiliencePolicy OperationTimeout（时长；默认 30 秒） |
| `ResiliencePolicy.OperationTimeoutMs` | 30000 | `JCC_PARAM_RESILIENCE_POLICY_OPERATION_TIMEOUT_MS` | ResiliencePolicy OperationTimeout（时长；默认 30 秒） |
| `ResiliencePolicy.TimeoutMs` | 5000 | `JCC_PARAM_RESILIENCE_POLICY_TIMEOUT_MS` | ResiliencePolicy Timeout（时长；默认 5 秒） |
| `ResiliencePolicy.TotalTimeout1Ms` | 120000 | `JCC_PARAM_RESILIENCE_POLICY_TOTAL_TIMEOUT1_MS` | ResiliencePolicy TotalTimeout（时长；默认 2 分钟） |
| `ResiliencePolicy.TotalTimeoutMs` | 60000 | `JCC_PARAM_RESILIENCE_POLICY_TOTAL_TIMEOUT_MS` | ResiliencePolicy TotalTimeout（时长；默认 1 分钟） |
| `ResilientHttpExecutor.DurationMs` | 30000 | `JCC_PARAM_RESILIENT_HTTP_EXECUTOR_DURATION_MS` | ResilientHttpExecutor Duration（时长；默认 30 秒） |
| `RetryConfig.BaseDelayMs` | 1000 | `JCC_PARAM_RETRY_CONFIG_BASE_DELAY_MS` | RetryConfig BaseDelay（时长；默认 1 秒） |
| `RetryConfig.MaxDelayMs` | 30000 | `JCC_PARAM_RETRY_CONFIG_MAX_DELAY_MS` | RetryConfig MaxDelay（时长；默认 30 秒） |
| `ReviewInstructions.MaxFileBytes` | 32768 | `JCC_PARAM_REVIEW_INSTRUCTIONS_MAX_FILE_BYTES` | REVIEW.md 单文件读取上限（字节）：超过即截断并在提示词块中标注（对齐 Claude Code 规则文件注入体积保护） |
| `ReviewWorkflowSession.CleanRoundsToConverge` | 2 | `JCC_PARAM_REVIEW_WORKFLOW_SESSION_CLEAN_ROUNDS_TO_CONVERGE` | 审核收敛所需连续 clean round 数（默认 2，TASK382）。 |
| `ReviewWorkflowSession.MaxChurn` | 1 | `JCC_PARAM_REVIEW_WORKFLOW_SESSION_MAX_CHURN` | 审核 churn 上限 — 同一返工项下一轮又出现新类达到该值强制转 7 重新规划（TASK382）。 |
| `ReviewWorkflowSession.MaxReviewRounds` | 3 | `JCC_PARAM_REVIEW_WORKFLOW_SESSION_MAX_REVIEW_ROUNDS` | 审核失败轮上限 — 达到强制转 7 重新规划（ReviewConvergence 开启时生效，TASK382）。 |
| `RgCore.BinaryDetectionBufferSize` | 8192 | `JCC_PARAM_RG_CORE_BINARY_DETECTION_BUFFER_SIZE` | BinaryDetectionBufferSize（abstractions） |
| `RoundGatePolicy.DefaultMaxStopRejections` | 6 | `JCC_PARAM_ROUND_GATE_POLICY_DEFAULT_MAX_STOP_REJECTIONS` | 默认收尾拦截上限 — 防止模型死不调用闸门时无限燃烧 token。 |
| `RoundGatePolicy.MaxChoiceNumber` | 11 | `JCC_PARAM_ROUND_GATE_POLICY_MAX_CHOICE_NUMBER` | 评审门禁可选编号上限 |
| `RoundGatePolicy.MinChoiceNumber` | 0 | `JCC_PARAM_ROUND_GATE_POLICY_MIN_CHOICE_NUMBER` | 评审门禁可选编号下限 |
| `RoundGateSession.MaxAppealStreak` | 2 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_APPEAL_STREAK` | 评审门禁申诉连续上限 |
| `RoundGateSession.MaxDefectReworks` | 2 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_DEFECT_REWORKS` | 同一缺陷最多返工次数 — 超过强制转 7 重新规划（怀疑方案本身有问题）。 |
| `RoundGateSession.MaxIdleStreak` | 2 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_IDLE_STREAK` | 评审门禁连续空转上限 |
| `RoundGateSession.MaxReplans` | 2 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_REPLANS` | 同一任务最多重规划次数 — 超过强制转 10 求助/升级。 |
| `RoundGateSession.MaxSelfAcceptFailStreak` | 3 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_SELF_ACCEPT_FAIL_STREAK` | 评审门禁自验收连续失败上限 |
| `RoundGateSession.MaxUserRejectStreak` | 2 | `JCC_PARAM_ROUND_GATE_SESSION_MAX_USER_REJECT_STREAK` | 评审门禁用户连续拒绝上限 |
| `RoundRobinScheduler.DefaultWaterlineThreshold` | 3 | `JCC_PARAM_ROUND_ROBIN_SCHEDULER_DEFAULT_WATERLINE_THRESHOLD` | 轮盘调度默认水位线阈值 |
| `SearchConfig.DefaultTopK` | 20 | `JCC_PARAM_SEARCH_CONFIG_DEFAULT_TOP_K` | 默认 top_k — 搜索结果数量 |
| `SearchConfig.ExactSymbolMatchBoost` | 0.1 | `JCC_PARAM_SEARCH_CONFIG_EXACT_SYMBOL_MATCH_BOOST` | 精确符号名匹配 boost — 查询完全匹配符号名时加分。 |
| `SearchConfig.FileNameWeight` | 0.15 | `JCC_PARAM_SEARCH_CONFIG_FILE_NAME_WEIGHT` | 文件名匹配权重。 |
| `SearchConfig.GraphCallWeight` | 0.05 | `JCC_PARAM_SEARCH_CONFIG_GRAPH_CALL_WEIGHT` | 图谱加权 — 调用关系。 |
| `SearchConfig.GraphSameFileWeight` | 0.03 | `JCC_PARAM_SEARCH_CONFIG_GRAPH_SAME_FILE_WEIGHT` | 图谱加权 — 同文件。 |
| `SearchConfig.GraphSameNamespaceWeight` | 0.02 | `JCC_PARAM_SEARCH_CONFIG_GRAPH_SAME_NAMESPACE_WEIGHT` | 图谱加权 — 同命名空间。 |
| `SearchConfig.InterfaceFileBoost` | 0.05 | `JCC_PARAM_SEARCH_CONFIG_INTERFACE_FILE_BOOST` | 接口文件 boost — 接口定义文件加分（抽象优先于实现）。 |
| `SearchConfig.KeywordWeight` | 0.25 | `JCC_PARAM_SEARCH_CONFIG_KEYWORD_WEIGHT` | 关键词重叠权重。 |
| `SearchConfig.OversampleFactor` | 5 | `JCC_PARAM_SEARCH_CONFIG_OVERSAMPLE_FACTOR` | 过采样倍数 — oversampleK = top_k × OversampleFactor |
| `SearchConfig.OversampleMinOffset` | 20 | `JCC_PARAM_SEARCH_CONFIG_OVERSAMPLE_MIN_OFFSET` | 过采样最小增量 — oversampleK = max(top_k × OversampleFactor, top_k + OversampleMinOffset)。 |
| `SearchConfig.SymbolExactInjectionScore` | 0.75 | `JCC_PARAM_SEARCH_CONFIG_SYMBOL_EXACT_INJECTION_SCORE` | 符号索引精确匹配注入分数 — 高值，确保精确匹配进入候选集前列。 |
| `SearchConfig.SymbolInjectionScore` | 0.5 | `JCC_PARAM_SEARCH_CONFIG_SYMBOL_INJECTION_SCORE` | 符号索引注入候选的初始分数 — 中等值，让重排序 boost 接管最终排名。 |
| `SearchConfig.SymbolWeight` | 0.25 | `JCC_PARAM_SEARCH_CONFIG_SYMBOL_WEIGHT` | 符号名匹配权重。 |
| `SearchConfig.TestFilePenalty` | 0.05 | `JCC_PARAM_SEARCH_CONFIG_TEST_FILE_PENALTY` | 测试文件 penalty — 测试文件减分（源码优先）。 |
| `SearchConfig.VectorWeight` | 0.35 | `JCC_PARAM_SEARCH_CONFIG_VECTOR_WEIGHT` | 向量余弦权重。 |
| `SearchRegexCompiler.RegexTimeoutMs` | 5000 | `JCC_PARAM_SEARCH_REGEX_COMPILER_REGEX_TIMEOUT_MS` | SearchRegexCompiler RegexTimeout（时长；默认 5 秒） |
| `SearchScopeSettings.SearchCommandTimeoutSeconds` | 30 | `JCC_PARAM_SEARCH_SCOPE_SETTINGS_SEARCH_COMMAND_TIMEOUT_SECONDS` | 搜索范围配置的搜索命令默认超时（秒） |
| `SecurityPatterns.RegexTimeout1Ms` | 5000 | `JCC_PARAM_SECURITY_PATTERNS_REGEX_TIMEOUT1_MS` | SecurityPatterns RegexTimeout（时长；默认 5 秒） |
| `SecurityPatterns.RegexTimeoutMs` | 5000 | `JCC_PARAM_SECURITY_PATTERNS_REGEX_TIMEOUT_MS` | SecurityPatterns RegexTimeout（时长；默认 5 秒） |
| `SecurityPatternsData.RegexTimeoutMs` | 5000 | `JCC_PARAM_SECURITY_PATTERNS_DATA_REGEX_TIMEOUT_MS` | SecurityPatternsData RegexTimeout（时长；默认 5 秒） |
| `ShellExecutionConfig.AbsoluteTimeoutSeconds` | 180 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_ABSOLUTE_TIMEOUT_SECONDS` | Shell 命令绝对超时上限（秒） |
| `ShellExecutionConfig.DefaultTimeoutSeconds` | 180 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_DEFAULT_TIMEOUT_SECONDS` | Shell 命令默认超时（秒） |
| `ShellExecutionConfig.MaxOutputBytes` | 30000 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_MAX_OUTPUT_BYTES` | Shell 命令最大输出字节数 |
| `ShellExecutionConfig.ResumeTimeoutSeconds` | 600 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_RESUME_TIMEOUT_SECONDS` | 超时任务续期默认超时（秒） |
| `ShellExecutionConfig.SearchCommandTimeoutSeconds` | 30 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_SEARCH_COMMAND_TIMEOUT_SECONDS` | 搜索类 Shell 命令默认超时（秒） |
| `ShellExecutionConfig.TimeoutKeywordBufferSeconds` | 30 | `JCC_PARAM_SHELL_EXECUTION_CONFIG_TIMEOUT_KEYWORD_BUFFER_SECONDS` | 超时关键字检测缓冲时间（秒） |
| `ShellModels.MaxInlineOutputChars` | 30000 | `JCC_PARAM_SHELL_MODELS_MAX_INLINE_OUTPUT_CHARS` | Bash 工具内联输出上限 — 对齐 TS maxResultSizeChars (30K) |
| `ShellModels.MaxPersistedSizeBytes` | 67108864 | `JCC_PARAM_SHELL_MODELS_MAX_PERSISTED_SIZE_BYTES` | 持久化输出硬上限 — 对齐 TS MAX_PERSISTED_SIZE (64MB) |
| `ShellProcessWatchdog.DelayMs` | 2000 | `JCC_PARAM_SHELL_PROCESS_WATCHDOG_DELAY_MS` | ShellProcessWatchdog Delay（时长；默认 2 秒） |
| `ShellProcessWatchdog.Interval1Ms` | 30000 | `JCC_PARAM_SHELL_PROCESS_WATCHDOG_INTERVAL1_MS` | ShellProcessWatchdog Interval（时长；默认 30 秒） |
| `ShellProcessWatchdog.IntervalMs` | 30000 | `JCC_PARAM_SHELL_PROCESS_WATCHDOG_INTERVAL_MS` | ShellProcessWatchdog Interval（时长；默认 30 秒） |
| `SkillDescriptionTruncator.CharsPerToken` | 4 | `JCC_PARAM_SKILL_DESCRIPTION_TRUNCATOR_CHARS_PER_TOKEN` | 每 token 字符数 — 对齐 TS CHARS_PER_TOKEN |
| `SkillDescriptionTruncator.DefaultCharBudget` | 8000 | `JCC_PARAM_SKILL_DESCRIPTION_TRUNCATOR_DEFAULT_CHAR_BUDGET` | 默认字符预算 — 对齐 TS DEFAULT_CHAR_BUDGET 1% of 200k × 4 = 8,000 |
| `SkillDescriptionTruncator.MaxListingDescChars` | 250 | `JCC_PARAM_SKILL_DESCRIPTION_TRUNCATOR_MAX_LISTING_DESC_CHARS` | 最大列表描述字符数 — 对齐 TS MAX_LISTING_DESC_CHARS |
| `SkillDescriptionTruncator.MinDescLength` | 20 | `JCC_PARAM_SKILL_DESCRIPTION_TRUNCATOR_MIN_DESC_LENGTH` | 最小描述长度 — 对齐 TS MIN_DESC_LENGTH 低于此值则退化为仅显示名称 |
| `SkillDescriptionTruncator.SkillBudgetContextPercent` | 0.01 | `JCC_PARAM_SKILL_DESCRIPTION_TRUNCATOR_SKILL_BUDGET_CONTEXT_PERCENT` | 技能预算上下文百分比 — 对齐 TS SKILL_BUDGET_CONTEXT_PERCENT 技能列表占用上下文窗口的 1% |
| `SocketsHttpHandlerFactory.ConnectTimeoutMs` | 5000 | `JCC_PARAM_SOCKETS_HTTP_HANDLER_FACTORY_CONNECT_TIMEOUT_MS` | HTTP 默认连接超时（毫秒） |
| `SocketsHttpHandlerFactory.PooledConnectionLifetimeMs` | 60000 | `JCC_PARAM_SOCKETS_HTTP_HANDLER_FACTORY_POOLED_CONNECTION_LIFETIME_MS` | HTTP 连接池默认存活时长（毫秒） |
| `SshSession.Delay1Ms` | 1000 | `JCC_PARAM_SSH_SESSION_DELAY1_MS` | SshSession Delay（时长；默认 1 秒） |
| `SshSession.DelayMs` | 1000 | `JCC_PARAM_SSH_SESSION_DELAY_MS` | SshSession Delay（时长；默认 1 秒） |
| `SshSessionConfig.ConnectionTimeoutMs` | 30000 | `JCC_PARAM_SSH_SESSION_CONFIG_CONNECTION_TIMEOUT_MS` | SSH 连接超时（毫秒） |
| `SshSessionConfig.KeepAliveIntervalMs` | 30000 | `JCC_PARAM_SSH_SESSION_CONFIG_KEEP_ALIVE_INTERVAL_MS` | SSH 保活间隔（毫秒） |
| `SshSessionConfig.MaxReconnectAttempts` | 10 | `JCC_PARAM_SSH_SESSION_CONFIG_MAX_RECONNECT_ATTEMPTS` | SSH 最大重连次数 |
| `SshSessionConfig.MaxReconnectDelayMs` | 30000 | `JCC_PARAM_SSH_SESSION_CONFIG_MAX_RECONNECT_DELAY_MS` | SSH 重连最大延迟（毫秒） |
| `SshSessionConfig.ReconnectDelayMs` | 1000 | `JCC_PARAM_SSH_SESSION_CONFIG_RECONNECT_DELAY_MS` | SSH 重连基础延迟（毫秒） |
| `StructuredPatchGenerator.DefaultContextLines` | 4 | `JCC_PARAM_STRUCTURED_PATCH_GENERATOR_DEFAULT_CONTEXT_LINES` | 结构化补丁默认上下文行数 |
| `StructuredPatchGenerator.DiffTimeoutMs` | 5000 | `JCC_PARAM_STRUCTURED_PATCH_GENERATOR_DIFF_TIMEOUT_MS` | Diff 超时时间 — 对齐 TS DIFF_TIMEOUT_MS = 5000 |
| `SubprocessResiliencePolicy.OpenDurationMs` | 60000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_OPEN_DURATION_MS` | SubprocessResiliencePolicy OpenDuration（时长；默认 1 分钟） |
| `SubprocessResiliencePolicy.ReadTimeout1Ms` | 30000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_READ_TIMEOUT1_MS` | SubprocessResiliencePolicy ReadTimeout（时长；默认 30 秒） |
| `SubprocessResiliencePolicy.ReadTimeout2Ms` | 30000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_READ_TIMEOUT2_MS` | SubprocessResiliencePolicy ReadTimeout（时长；默认 30 秒） |
| `SubprocessResiliencePolicy.ReadTimeout3Ms` | 30000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_READ_TIMEOUT3_MS` | SubprocessResiliencePolicy ReadTimeout（时长；默认 30 秒） |
| `SubprocessResiliencePolicy.ReadTimeoutMs` | 30000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_READ_TIMEOUT_MS` | SubprocessResiliencePolicy ReadTimeout（时长；默认 30 秒） |
| `SubprocessResiliencePolicy.WriteTimeout1Ms` | 10000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_WRITE_TIMEOUT1_MS` | SubprocessResiliencePolicy WriteTimeout（时长；默认 10 秒） |
| `SubprocessResiliencePolicy.WriteTimeout2Ms` | 10000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_WRITE_TIMEOUT2_MS` | SubprocessResiliencePolicy WriteTimeout（时长；默认 10 秒） |
| `SubprocessResiliencePolicy.WriteTimeout3Ms` | 10000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_WRITE_TIMEOUT3_MS` | SubprocessResiliencePolicy WriteTimeout（时长；默认 10 秒） |
| `SubprocessResiliencePolicy.WriteTimeoutMs` | 10000 | `JCC_PARAM_SUBPROCESS_RESILIENCE_POLICY_WRITE_TIMEOUT_MS` | SubprocessResiliencePolicy WriteTimeout（时长；默认 10 秒） |
| `SupervisedActor.Duration1Ms` | 60000 | `JCC_PARAM_SUPERVISED_ACTOR_DURATION1_MS` | SupervisedActor Duration（时长；默认 1 分钟） |
| `SupervisedActor.DurationMs` | 60000 | `JCC_PARAM_SUPERVISED_ACTOR_DURATION_MS` | SupervisedActor Duration（时长；默认 1 分钟） |
| `SystemActuatorBackgroundConstants.AssistantBlockingBudgetMs` | 15000 | `JCC_PARAM_SYSTEM_ACTUATOR_BACKGROUND_CONSTANTS_ASSISTANT_BLOCKING_BUDGET_MS` | 后台化预算（15s）— Assistant 模式下命令运行超过此时间自动转后台 |
| `SystemActuatorBackgroundConstants.ProgressThresholdMs` | 2000 | `JCC_PARAM_SYSTEM_ACTUATOR_BACKGROUND_CONSTANTS_PROGRESS_THRESHOLD_MS` | 前台注册阈值（2s）— 命令运行超过此时间才注册为前台任务 |
| `SystemActuatorExecutionResult.MaxInlineOutputChars` | 30000 | `JCC_PARAM_SYSTEM_ACTUATOR_EXECUTION_RESULT_MAX_INLINE_OUTPUT_CHARS` | 内联输出上限（30K） |
| `SystemActuatorExecutionResult.MaxPersistedSizeBytes` | 67108864 | `JCC_PARAM_SYSTEM_ACTUATOR_EXECUTION_RESULT_MAX_PERSISTED_SIZE_BYTES` | 持久化输出硬上限（64MB） |
| `TokenBucket.DelayMs` | 10 | `JCC_PARAM_TOKEN_BUCKET_DELAY_MS` | TokenBucket Delay（时长；默认 10 毫秒） |
| `ToolExecutionSettings.ToolCacheExpirationMinutes` | 60 | `JCC_PARAM_TOOL_EXECUTION_SETTINGS_TOOL_CACHE_EXPIRATION_MINUTES` | 工具缓存默认过期时间（分钟） |
| `ToolQuotaService.WindowMs` | 60000 | `JCC_PARAM_TOOL_QUOTA_SERVICE_WINDOW_MS` | ToolQuotaService Window（时长；默认 1 分钟） |
| `UnifiedCircuitBreaker.DurationMs` | 30000 | `JCC_PARAM_UNIFIED_CIRCUIT_BREAKER_DURATION_MS` | UnifiedCircuitBreaker Duration（时长；默认 30 秒） |
| `WaitTarget.MaxSubjectChars` | 40 | `JCC_PARAM_WAIT_TARGET_MAX_SUBJECT_CHARS` | 等待目标主题默认截断字符数 |
| `WorkflowConstants.Analytics.DefaultEventHistoryLimit` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_ANALYTICS_DEFAULT_EVENT_HISTORY_LIMIT` | 分析事件历史默认返回条数上限 |
| `WorkflowConstants.Analytics.MaxEvents` | 10000 | `JCC_PARAM_WORKFLOW_CONSTANTS_ANALYTICS_MAX_EVENTS` | 分析服务常量 |
| `WorkflowConstants.Bridge.DefaultErrorRetryDelayMs` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_DEFAULT_ERROR_RETRY_DELAY_MS` | Bridge 客户端常量 |
| `WorkflowConstants.Bridge.DefaultHeartbeatIntervalMs` | 30000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_DEFAULT_HEARTBEAT_INTERVAL_MS` | Bridge 客户端常量 |
| `WorkflowConstants.Bridge.DefaultMessageDeduplicationCapacity` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_DEFAULT_MESSAGE_DEDUPLICATION_CAPACITY` | Bridge 客户端常量 |
| `WorkflowConstants.Bridge.DefaultPollingIntervalMs` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_DEFAULT_POLLING_INTERVAL_MS` | Bridge 客户端常量 |
| `WorkflowConstants.Bridge.DefaultQRTokenTtlMs` | 300000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_DEFAULT_QR_TOKEN_TTL_MS` | Bridge QR 令牌默认有效期（毫秒） |
| `WorkflowConstants.Bridge.MaxReconnectDelayMs` | 30000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_MAX_RECONNECT_DELAY_MS` | Bridge 客户端常量 |
| `WorkflowConstants.Bridge.ReconnectDelayMs` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_BRIDGE_RECONNECT_DELAY_MS` | Bridge 客户端常量 |
| `WorkflowConstants.Budget.DefaultMonthlyLimit` | 100.0 | `JCC_PARAM_WORKFLOW_CONSTANTS_BUDGET_DEFAULT_MONTHLY_LIMIT` | 预算相关常量 |
| `WorkflowConstants.Budget.DefaultTotalLimit` | 1000.0 | `JCC_PARAM_WORKFLOW_CONSTANTS_BUDGET_DEFAULT_TOTAL_LIMIT` | 预算相关常量 |
| `WorkflowConstants.Cache.ContextCacheExpirationMinutes` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_CACHE_CONTEXT_CACHE_EXPIRATION_MINUTES` | 缓存相关常量 |
| `WorkflowConstants.Cache.MaxCacheItems` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_CACHE_MAX_CACHE_ITEMS` | 缓存/消息总线每通道最大条目数 |
| `WorkflowConstants.Cache.ToolInfoCacheExpirationMinutes` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_CACHE_TOOL_INFO_CACHE_EXPIRATION_MINUTES` | 缓存相关常量 |
| `WorkflowConstants.CodeExecution.MaxMemoryMB` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CODE_EXECUTION_MAX_MEMORY_MB` | 代码执行限制常量 |
| `WorkflowConstants.CodeExecution.MaxOpenFiles` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CODE_EXECUTION_MAX_OPEN_FILES` | 代码执行限制常量 |
| `WorkflowConstants.CodeExecution.MaxProcesses` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CODE_EXECUTION_MAX_PROCESSES` | 代码执行限制常量 |
| `WorkflowConstants.Collapse.ListItemThreshold` | 10 | `JCC_PARAM_WORKFLOW_CONSTANTS_COLLAPSE_LIST_ITEM_THRESHOLD` | 折叠分类：列表/代码行数阈值 |
| `WorkflowConstants.Collapse.LongTextThreshold` | 2000 | `JCC_PARAM_WORKFLOW_CONSTANTS_COLLAPSE_LONG_TEXT_THRESHOLD` | 折叠分类：长文本字符阈值 |
| `WorkflowConstants.Collapse.ShortTextThreshold` | 200 | `JCC_PARAM_WORKFLOW_CONSTANTS_COLLAPSE_SHORT_TEXT_THRESHOLD` | 折叠分类：短文本字符阈值 |
| `WorkflowConstants.ContextCompression.DefaultTokenThreshold` | 10000 | `JCC_PARAM_WORKFLOW_CONSTANTS_CONTEXT_COMPRESSION_DEFAULT_TOKEN_THRESHOLD` | 上下文压缩常量 |
| `WorkflowConstants.ContextCompression.LineCountThreshold` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_CONTEXT_COMPRESSION_LINE_COUNT_THRESHOLD` | 结果折叠的行数阈值 |
| `WorkflowConstants.ContextCompression.MaxHistorySize` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CONTEXT_COMPRESSION_MAX_HISTORY_SIZE` | 上下文压缩常量 |
| `WorkflowConstants.ContextCompression.MaxReferenceEntries` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CONTEXT_COMPRESSION_MAX_REFERENCE_ENTRIES` | 上下文压缩常量 |
| `WorkflowConstants.ContextCompression.MinCompressionThreshold` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_CONTEXT_COMPRESSION_MIN_COMPRESSION_THRESHOLD` | 上下文压缩常量 |
| `WorkflowConstants.Dream.MaxTurns` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_DREAM_MAX_TURNS` | Dream 任务保留的最大回合数 |
| `WorkflowConstants.Limits.BufferSizeBytes` | 8192 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_BUFFER_SIZE_BYTES` | 限制和阈值常量 |
| `WorkflowConstants.Limits.CodeBlockCollapseThreshold` | 500 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_CODE_BLOCK_COLLAPSE_THRESHOLD` | 限制和阈值常量 |
| `WorkflowConstants.Limits.CodeLengthMax` | 10000 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_CODE_LENGTH_MAX` | 限制和阈值常量 |
| `WorkflowConstants.Limits.DefaultGrepResultLimit` | 250 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_DEFAULT_GREP_RESULT_LIMIT` | 限制和阈值常量 |
| `WorkflowConstants.Limits.DefaultSearchResultLimit` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_DEFAULT_SEARCH_RESULT_LIMIT` | 默认搜索结果条数上限 |
| `WorkflowConstants.Limits.ExecutionHistoryMax` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_EXECUTION_HISTORY_MAX` | 限制和阈值常量 |
| `WorkflowConstants.Limits.GlobMaxResultSizeChars` | 100000 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_GLOB_MAX_RESULT_SIZE_CHARS` | 限制和阈值常量 — Glob 搜索结果最大字符数，对齐 TS GlobTool maxResultSizeChars = 100000 |
| `WorkflowConstants.Limits.GrepMaxResultSizeChars` | 20000 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_GREP_MAX_RESULT_SIZE_CHARS` | 限制和阈值常量 — Grep 搜索结果最大字符数，对齐 TS GrepTool maxResultSizeChars = 20000 |
| `WorkflowConstants.Limits.JsonTruncateLength` | 2000 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_JSON_TRUNCATE_LENGTH` | 限制和阈值常量 |
| `WorkflowConstants.Limits.LineLengthMax` | 120 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_LINE_LENGTH_MAX` | 限制和阈值常量 |
| `WorkflowConstants.Limits.OutputTruncateLength` | 500 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_OUTPUT_TRUNCATE_LENGTH` | 限制和阈值常量 |
| `WorkflowConstants.Limits.PreviewTextMediumLength` | 150 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_PREVIEW_TEXT_MEDIUM_LENGTH` | 限制和阈值常量 |
| `WorkflowConstants.Limits.PreviewTextShortLength` | 100 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_PREVIEW_TEXT_SHORT_LENGTH` | 限制和阈值常量 |
| `WorkflowConstants.Limits.SearchTimeoutSeconds` | 20 | `JCC_PARAM_WORKFLOW_CONSTANTS_LIMITS_SEARCH_TIMEOUT_SECONDS` | 限制和阈值常量 — 搜索操作超时时间（秒），对齐 TS ripgrep 20s 超时 |
| `WorkflowConstants.Retry.DefaultRetryDelayMs` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_RETRY_DEFAULT_RETRY_DELAY_MS` | 重试相关常量 |
| `WorkflowConstants.Retry.MaxDelayMs` | 30000 | `JCC_PARAM_WORKFLOW_CONSTANTS_RETRY_MAX_DELAY_MS` | 重试相关常量 |
| `WorkflowConstants.Retry.MaxReconnectAttempts` | 10 | `JCC_PARAM_WORKFLOW_CONSTANTS_RETRY_MAX_RECONNECT_ATTEMPTS` | 重试相关常量 |
| `WorkflowConstants.Scheduling.CronCheckIntervalMs` | 1000 | `JCC_PARAM_WORKFLOW_CONSTANTS_SCHEDULING_CRON_CHECK_INTERVAL_MS` | 调度相关常量 |
| `WorkflowConstants.Scheduling.OneShotMinuteMod` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_SCHEDULING_ONE_SHOT_MINUTE_MOD` | 调度相关常量 |
| `WorkflowConstants.Timeouts.AgentTimeoutSeconds` | 300 | `JCC_PARAM_WORKFLOW_CONSTANTS_TIMEOUTS_AGENT_TIMEOUT_SECONDS` | 超时相关常量（秒） |
| `WorkflowConstants.Timeouts.CodeExecutionTimeoutSeconds` | 10 | `JCC_PARAM_WORKFLOW_CONSTANTS_TIMEOUTS_CODE_EXECUTION_TIMEOUT_SECONDS` | 超时相关常量（秒） |
| `WorkflowConstants.Timeouts.DefaultTimeoutSeconds` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_TIMEOUTS_DEFAULT_TIMEOUT_SECONDS` | 超时相关常量（秒） |
| `WorkflowConstants.Timeouts.ToolDefaultTimeoutSeconds` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_TIMEOUTS_TOOL_DEFAULT_TIMEOUT_SECONDS` | 超时相关常量（秒） |
| `WorkflowConstants.ToolExecution.DefaultTimeoutMs` | 30000 | `JCC_PARAM_WORKFLOW_CONSTANTS_TOOL_EXECUTION_DEFAULT_TIMEOUT_MS` | 工具执行相关常量 |
| `WorkflowConstants.ToolExecution.MaxOutputLength` | 10000 | `JCC_PARAM_WORKFLOW_CONSTANTS_TOOL_EXECUTION_MAX_OUTPUT_LENGTH` | 工具输出最大长度（字符） |
| `WorkflowConstants.ToolExecution.PowerShellDefaultTimeoutMs` | 300000 | `JCC_PARAM_WORKFLOW_CONSTANTS_TOOL_EXECUTION_POWER_SHELL_DEFAULT_TIMEOUT_MS` | PowerShell 工具默认超时（毫秒） |
| `WorkflowConstants.ToolExecution.PowerShellMaxTimeoutMs` | 600000 | `JCC_PARAM_WORKFLOW_CONSTANTS_TOOL_EXECUTION_POWER_SHELL_MAX_TIMEOUT_MS` | PowerShell 工具最大超时（毫秒） |
| `WorkflowConstants.Worktree.StaleTimeoutDays` | 30 | `JCC_PARAM_WORKFLOW_CONSTANTS_WORKTREE_STALE_TIMEOUT_DAYS` | worktree 过期天数 |

### apps（87）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `ApiKeyRedLine.OpaqueSecretMinLength` | 24 | `JCC_PARAM_API_KEY_RED_LINE_OPAQUE_SECRET_MIN_LENGTH` | 不透明密钥形态的最小长度 —— 短于此的基本不是密钥。 |
| `ApplicationBuilder.Duration1Ms` | 900000 | `JCC_PARAM_APPLICATION_BUILDER_DURATION1_MS` | ApplicationBuilder Duration（时长；默认 15 分钟） |
| `ApplicationBuilder.DurationMs` | 600000 | `JCC_PARAM_APPLICATION_BUILDER_DURATION_MS` | ApplicationBuilder Duration（时长；默认 10 分钟） |
| `BridgeEventConsumer.ToolResultPreviewLines` | 3 | `JCC_PARAM_BRIDGE_EVENT_CONSUMER_TOOL_RESULT_PREVIEW_LINES` | 桥接事件流中工具结果预览行数 |
| `BridgeEventConsumer.ToolResultRawOutputLimit` | 65536 | `JCC_PARAM_BRIDGE_EVENT_CONSUMER_TOOL_RESULT_RAW_OUTPUT_LIMIT` | ToolResultRawOutputLimit（apps） |
| `BridgeEventConsumer.ToolResultSummaryLimit` | 200 | `JCC_PARAM_BRIDGE_EVENT_CONSUMER_TOOL_RESULT_SUMMARY_LIMIT` | 工具结果摘要截断上限（对齐 CliEventConsumer 的 200 字符显示截断）。 |
| `BridgeHeartbeatService.Duration1Ms` | 90000 | `JCC_PARAM_BRIDGE_HEARTBEAT_SERVICE_DURATION1_MS` | BridgeHeartbeatService Duration（时长；默认 90 秒） |
| `BridgeHeartbeatService.DurationMs` | 30000 | `JCC_PARAM_BRIDGE_HEARTBEAT_SERVICE_DURATION_MS` | BridgeHeartbeatService Duration（时长；默认 30 秒） |
| `CliGuardConfig.MaxArgCount` | 10000 | `JCC_PARAM_CLI_GUARD_CONFIG_MAX_ARG_COUNT` | 命令行参数数量上限，防止超量参数导致性能问题 |
| `CliGuardConfig.MaxArgLength` | 32768 | `JCC_PARAM_CLI_GUARD_CONFIG_MAX_ARG_LENGTH` | 单个参数长度上限（32KB），防止超长参数 |
| `CliGuardConfig.MaxAwaitSeconds` | 3600 | `JCC_PARAM_CLI_GUARD_CONFIG_MAX_AWAIT_SECONDS` | --await 超时上限（秒），3600 秒 = 1 小时 |
| `CliGuardConfig.MaxOutputPathLength` | 1024 | `JCC_PARAM_CLI_GUARD_CONFIG_MAX_OUTPUT_PATH_LENGTH` | 输出路径最大长度（Windows MAX_PATH 留余量） |
| `CliGuardConfig.MaxPromptLength` | 1048576 | `JCC_PARAM_CLI_GUARD_CONFIG_MAX_PROMPT_LENGTH` | 非交互模式 prompt 最大长度（1MB），-1 表示不限制 |
| `CliGuardConfig.MinAwaitSeconds` | 1 | `JCC_PARAM_CLI_GUARD_CONFIG_MIN_AWAIT_SECONDS` | --await 超时下限（秒），1 秒 |
| `CliGuardConfig.MinMsysPathLength` | 6 | `JCC_PARAM_CLI_GUARD_CONFIG_MIN_MSYS_PATH_LENGTH` | Git Bash 路径展开检测的最小长度（如 C:/Git/x 最少 8 字符） |
| `CliSession.DelayMs` | 5000 | `JCC_PARAM_CLI_SESSION_DELAY_MS` | CliSession Delay（时长；默认 5 秒） |
| `CliToolCommand.DefaultTimeoutSeconds` | 180 | `JCC_PARAM_CLI_TOOL_COMMAND_DEFAULT_TIMEOUT_SECONDS` | cli 工具调用默认超时（秒） |
| `CliToolCommand.TimeoutExitCode` | 124 | `JCC_PARAM_CLI_TOOL_COMMAND_TIMEOUT_EXIT_CODE` | 超时退出码 — 与 GNU timeout(1) 一致，便于上层脚本统一判断。 |
| `CliToolCommand.WaitTimeoutMs` | 2000 | `JCC_PARAM_CLI_TOOL_COMMAND_WAIT_TIMEOUT_MS` | CliToolCommand WaitTimeout（时长；默认 2 秒） |
| `CrossProcessSelftest.AcquiredWaitTimeoutMs` | 30000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_ACQUIRED_WAIT_TIMEOUT_MS` | CrossProcessSelftest AcquiredWaitTimeout（时长；默认 30 秒） |
| `CrossProcessSelftest.ChildTimeoutMs` | 60000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_CHILD_TIMEOUT_MS` | CrossProcessSelftest ChildTimeout（时长；默认 1 分钟） |
| `CrossProcessSelftest.CompeteSeconds` | 8 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_COMPETE_SECONDS` | 跨进程自检竞争窗口（秒） |
| `CrossProcessSelftest.Delay1Ms` | 120000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_DELAY1_MS` | CrossProcessSelftest Delay（时长；默认 2 分钟） |
| `CrossProcessSelftest.Delay2Ms` | 500 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_DELAY2_MS` | CrossProcessSelftest Delay（时长；默认 500 毫秒） |
| `CrossProcessSelftest.Delay3Ms` | 100 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_DELAY3_MS` | CrossProcessSelftest Delay（时长；默认 100 毫秒） |
| `CrossProcessSelftest.DelayMs` | 11000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_DELAY_MS` | CrossProcessSelftest Delay（时长；默认 11 秒） |
| `CrossProcessSelftest.HoldMs` | 60 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_HOLD_MS` | 跨进程自检持锁时长（毫秒） |
| `CrossProcessSelftest.MinTakeoverDelayMs` | 8000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_MIN_TAKEOVER_DELAY_MS` | CrossProcessSelftest MinTakeoverDelay（时长；默认 8 秒） |
| `CrossProcessSelftest.TakeoverWaitTimeoutMs` | 45000 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_TAKEOVER_WAIT_TIMEOUT_MS` | CrossProcessSelftest TakeoverWaitTimeout（时长；默认 45 秒） |
| `CrossProcessSelftest.WorkerCount` | 3 | `JCC_PARAM_CROSS_PROCESS_SELFTEST_WORKER_COUNT` | WorkerCount（apps） |
| `EngineApplicationBuilder.Timeout1Ms` | 2000 | `JCC_PARAM_ENGINE_APPLICATION_BUILDER_TIMEOUT1_MS` | EngineApplicationBuilder Timeout（时长；默认 2 秒） |
| `EngineApplicationBuilder.Timeout2Ms` | 2000 | `JCC_PARAM_ENGINE_APPLICATION_BUILDER_TIMEOUT2_MS` | EngineApplicationBuilder Timeout（时长；默认 2 秒） |
| `EngineApplicationBuilder.Timeout3Ms` | 2000 | `JCC_PARAM_ENGINE_APPLICATION_BUILDER_TIMEOUT3_MS` | EngineApplicationBuilder Timeout（时长；默认 2 秒） |
| `EngineApplicationBuilder.Timeout4Ms` | 2000 | `JCC_PARAM_ENGINE_APPLICATION_BUILDER_TIMEOUT4_MS` | EngineApplicationBuilder Timeout（时长；默认 2 秒） |
| `EngineApplicationBuilder.TimeoutMs` | 1000 | `JCC_PARAM_ENGINE_APPLICATION_BUILDER_TIMEOUT_MS` | EngineApplicationBuilder Timeout（时长；默认 1 秒） |
| `EngineSession.DelayMs` | 500 | `JCC_PARAM_ENGINE_SESSION_DELAY_MS` | EngineSession Delay（时长；默认 500 毫秒） |
| `EnvironmentInbox.MaxEvents` | 20 | `JCC_PARAM_ENVIRONMENT_INBOX_MAX_EVENTS` | jcc inbox 默认最多展示的未读环境事件数（DSG071） |
| `EnvironmentInbox.MaxLogBytes` | 1048576 | `JCC_PARAM_ENVIRONMENT_INBOX_MAX_LOG_BYTES` | 环境事件日志 env-events.jsonl 字节上限，超出后压缩保留最新一半（DSG071） |
| `EnvironmentInbox.TailReadBytes` | 8192 | `JCC_PARAM_ENVIRONMENT_INBOX_TAIL_READ_BYTES` | 读取事件日志最后一条完整事件 ID 时的尾部窗口字节数（DSG071） |
| `HistorySeeder.MaxProjectSessions` | 5 | `JCC_PARAM_HISTORY_SEEDER_MAX_PROJECT_SESSIONS` | TUI 历史种子最多读取的同项目会话数 |
| `HistorySeeder.ScanSessions` | 15 | `JCC_PARAM_HISTORY_SEEDER_SCAN_SESSIONS` | 启动时扫描历史会话的数量上限 |
| `HubLaunchCoordinator.Timeout1Ms` | 1000 | `JCC_PARAM_HUB_LAUNCH_COORDINATOR_TIMEOUT1_MS` | HubLaunchCoordinator Timeout（时长；默认 1 秒） |
| `HubLaunchCoordinator.Timeout2Ms` | 1000 | `JCC_PARAM_HUB_LAUNCH_COORDINATOR_TIMEOUT2_MS` | HubLaunchCoordinator Timeout（时长；默认 1 秒） |
| `HubLaunchCoordinator.TimeoutMs` | 1000 | `JCC_PARAM_HUB_LAUNCH_COORDINATOR_TIMEOUT_MS` | HubLaunchCoordinator Timeout（时长；默认 1 秒） |
| `HubSessionProbe.Timeout1Ms` | 2000 | `JCC_PARAM_HUB_SESSION_PROBE_TIMEOUT1_MS` | HubSessionProbe Timeout（时长；默认 2 秒） |
| `HubSessionProbe.TimeoutMs` | 2000 | `JCC_PARAM_HUB_SESSION_PROBE_TIMEOUT_MS` | HubSessionProbe Timeout（时长；默认 2 秒） |
| `InProcessEventConsumer.ToolResultPreviewLines` | 3 | `JCC_PARAM_IN_PROCESS_EVENT_CONSUMER_TOOL_RESULT_PREVIEW_LINES` | 进程内事件流中工具结果预览行数 |
| `InProcessEventConsumer.ToolResultRawOutputLimit` | 65536 | `JCC_PARAM_IN_PROCESS_EVENT_CONSUMER_TOOL_RESULT_RAW_OUTPUT_LIMIT` | 工具结果原始输出存储上限（字符）— 点击原地展开必须能看全常见输出； 旧值 960（= 基准 renderTruncatedContent 的 3 行渲染前缀预算）把数据本身截掉， 展开零新增行 = 数据丢失。64K 覆盖常见 read/g |
| `InProcessEventConsumer.ToolResultSummaryLimit` | 200 | `JCC_PARAM_IN_PROCESS_EVENT_CONSUMER_TOOL_RESULT_SUMMARY_LIMIT` | 工具结果摘要截断上限（对齐 engine BridgeEventConsumer 的 200 字符显示截断）。 |
| `NativeTuiHostProgram.CancelAfter1Ms` | 15000 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_CANCEL_AFTER1_MS` | NativeTuiHostProgram CancelAfter（时长；默认 15 秒） |
| `NativeTuiHostProgram.CancelAfter2Ms` | 5000 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_CANCEL_AFTER2_MS` | NativeTuiHostProgram CancelAfter（时长；默认 5 秒） |
| `NativeTuiHostProgram.CancelAfterMs` | 25000 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_CANCEL_AFTER_MS` | NativeTuiHostProgram CancelAfter（时长；默认 25 秒） |
| `NativeTuiHostProgram.Delay1Ms` | 100 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_DELAY1_MS` | NativeTuiHostProgram Delay（时长；默认 100 毫秒） |
| `NativeTuiHostProgram.Delay2Ms` | 100 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_DELAY2_MS` | NativeTuiHostProgram Delay（时长；默认 100 毫秒） |
| `NativeTuiHostProgram.Delay3Ms` | 100 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_DELAY3_MS` | NativeTuiHostProgram Delay（时长；默认 100 毫秒） |
| `NativeTuiHostProgram.Delay4Ms` | 10 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_DELAY4_MS` | NativeTuiHostProgram Delay（时长；默认 10 毫秒） |
| `NativeTuiHostProgram.DelayMs` | 5000 | `JCC_PARAM_NATIVE_TUI_HOST_PROGRAM_DELAY_MS` | NativeTuiHostProgram Delay（时长；默认 5 秒） |
| `OnboardingFlowController.TotalStepCount` | 4 | `JCC_PARAM_ONBOARDING_FLOW_CONTROLLER_TOTAL_STEP_COUNT` | 引导流程总步数 |
| `ProactiveTickScheduler.Duration1Ms` | 30000 | `JCC_PARAM_PROACTIVE_TICK_SCHEDULER_DURATION1_MS` | ProactiveTickScheduler Duration（时长；默认 30 秒） |
| `ProactiveTickScheduler.DurationMs` | 5000 | `JCC_PARAM_PROACTIVE_TICK_SCHEDULER_DURATION_MS` | ProactiveTickScheduler Duration（时长；默认 5 秒） |
| `RuntimeEvents.BootstrapCacheEntries` | 32 | `JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_CACHE_ENTRIES` | 0 轮冲突探测结果缓存的最大仓库条目数（DSG073） |
| `RuntimeEvents.BootstrapCacheTtlMs` | 5000 | `JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_CACHE_TTL_MS` | 0 轮冲突探测同仓库结果缓存时间（毫秒，DSG073） |
| `RuntimeEvents.BootstrapProbeTimeoutMs` | 3000 | `JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_PROBE_TIMEOUT_MS` | 0 轮冲突探测超时降级预算（毫秒，DSG073） |
| `RuntimeEvents.HintMaxChars` | 320 | `JCC_PARAM_RUNTIME_EVENTS_HINT_MAX_CHARS` | 注入 AI 的单条可忽略环境提示字符上限（DSG072） |
| `RuntimeEvents.InboxLockTimeoutMs` | 5000 | `JCC_PARAM_RUNTIME_EVENTS_INBOX_LOCK_TIMEOUT_MS` | 环境事件日志/游标跨进程租约获取超时（毫秒，DSG071） |
| `RuntimeEvents.MaxPathsPerEvent` | 10 | `JCC_PARAM_RUNTIME_EVENTS_MAX_PATHS_PER_EVENT` | 单个环境事件携带路径数量上限（DSG072） |
| `RuntimeEvents.MaxSeenEventIds` | 1024 | `JCC_PARAM_RUNTIME_EVENTS_MAX_SEEN_EVENT_IDS` | 环境感知源已见事件 ID 去重集合容量（DSG073） |
| `RuntimeEvents.NotifyCooldownMinutes` | 30 | `JCC_PARAM_RUNTIME_EVENTS_NOTIFY_COOLDOWN_MINUTES` | 环境事件人工通知同类冷却分钟数（DSG072） |
| `RuntimeEvents.RecentBranchDays` | 14 | `JCC_PARAM_RUNTIME_EVENTS_RECENT_BRANCH_DAYS` | 参与重叠检查的最近本地分支时间窗口天数（DSG072） |
| `RuntimeEvents.RoundZeroProbeCacheTtlMs` | 300000 | `JCC_PARAM_RUNTIME_EVENTS_ROUND_ZERO_PROBE_CACHE_TTL_MS` | 第 0 轮工具版本探测结果进程内缓存时长（毫秒，DSG074） |
| `RuntimeEvents.SmtpTimeoutMs` | 10000 | `JCC_PARAM_RUNTIME_EVENTS_SMTP_TIMEOUT_MS` | 运行时人工通知 SMTP 发信超时（毫秒，DSG072） |
| `RuntimeEvents.WorktreeMaxBranches` | 8 | `JCC_PARAM_RUNTIME_EVENTS_WORKTREE_MAX_BRANCHES` | 参与重叠检查的最近本地分支上限（DSG072） |
| `RuntimeEvents.WorktreeScanIntervalSeconds` | 30 | `JCC_PARAM_RUNTIME_EVENTS_WORKTREE_SCAN_INTERVAL_SECONDS` | 跨分支/worktree 重叠扫描按仓库节流秒数（DSG072） |
| `SdkModelSwitchApplier.MaxListedModels` | 8 | `JCC_PARAM_SDK_MODEL_SWITCH_APPLIER_MAX_LISTED_MODELS` | 错误信息里列出的候选上限 —— 模型多的供应商列全了读不动。 |
| `SessionController.Processing.DefaultContextWindowTokens` | 200000 | `JCC_PARAM_SESSION_CONTROLLER_PROCESSING_DEFAULT_CONTEXT_WINDOW_TOKENS` | 缺省上下文窗口兜底（对齐 ChatContextManager.DefaultContextWindowResolver 的 200K）。 |
| `ShellPrefixCommandHandler.DefaultTimeoutMs` | 30000 | `JCC_PARAM_SHELL_PREFIX_COMMAND_HANDLER_DEFAULT_TIMEOUT_MS` | DefaultTimeoutMs（apps） |
| `ShellPrefixCommandHandler.MaxOutputChars` | 50000 | `JCC_PARAM_SHELL_PREFIX_COMMAND_HANDLER_MAX_OUTPUT_CHARS` | MaxOutputChars（apps） |
| `SilentShellPrefixCommandHandler.DefaultTimeoutMs` | 30000 | `JCC_PARAM_SILENT_SHELL_PREFIX_COMMAND_HANDLER_DEFAULT_TIMEOUT_MS` | DefaultTimeoutMs（apps） |
| `SilentShellPrefixCommandHandler.MaxOutputChars` | 50000 | `JCC_PARAM_SILENT_SHELL_PREFIX_COMMAND_HANDLER_MAX_OUTPUT_CHARS` | MaxOutputChars（apps） |
| `SubagentSelftest.WaitTimeout1Ms` | 30000 | `JCC_PARAM_SUBAGENT_SELFTEST_WAIT_TIMEOUT1_MS` | SubagentSelftest WaitTimeout（时长；默认 30 秒） |
| `SubagentSelftest.WaitTimeoutMs` | 25000 | `JCC_PARAM_SUBAGENT_SELFTEST_WAIT_TIMEOUT_MS` | SubagentSelftest WaitTimeout（时长；默认 25 秒） |
| `TerminalHelper.DurationMs` | 2000 | `JCC_PARAM_TERMINAL_HELPER_DURATION_MS` | TerminalHelper Duration（时长；默认 2 秒） |
| `TerminalInputProbe.PollMilliseconds` | 50 | `JCC_PARAM_TERMINAL_INPUT_PROBE_POLL_MILLISECONDS` | PollMilliseconds（apps） |
| `TerminalInputProbe.SampleWindowMilliseconds` | 180000 | `JCC_PARAM_TERMINAL_INPUT_PROBE_SAMPLE_WINDOW_MILLISECONDS` | SampleWindowMilliseconds（apps） |
| `TerminalInteractiveService.DelayMs` | 100 | `JCC_PARAM_TERMINAL_INTERACTIVE_SERVICE_DELAY_MS` | TerminalInteractiveService Delay（时长；默认 100 毫秒） |
| `TuiPermissionProbe.BetweenCasesMs` | 350 | `JCC_PARAM_TUI_PERMISSION_PROBE_BETWEEN_CASES_MS` | BetweenCasesMs（apps） |
| `TuiPermissionProbe.WarmupMs` | 2500 | `JCC_PARAM_TUI_PERMISSION_PROBE_WARMUP_MS` | WarmupMs（apps） |

### async_primitives（71）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `BridgeDebugUtils.DebugTruncateLimit` | 2000 | `JCC_PARAM_BRIDGE_DEBUG_UTILS_DEBUG_TRUNCATE_LIMIT` | 桥调试日志文本截断长度 |
| `BridgeTokenRefreshScheduler.FailureRetryDelayMs` | 60000 | `JCC_PARAM_BRIDGE_TOKEN_REFRESH_SCHEDULER_FAILURE_RETRY_DELAY_MS` | FailureRetryDelayMs（async_primitives） |
| `BridgeTokenRefreshScheduler.FallbackRefreshIntervalMs` | 1800000 | `JCC_PARAM_BRIDGE_TOKEN_REFRESH_SCHEDULER_FALLBACK_REFRESH_INTERVAL_MS` | FallbackRefreshIntervalMs（async_primitives） |
| `BridgeTokenRefreshScheduler.MaxRefreshFailures` | 3 | `JCC_PARAM_BRIDGE_TOKEN_REFRESH_SCHEDULER_MAX_REFRESH_FAILURES` | MaxRefreshFailures（async_primitives） |
| `BridgeTokenRefreshScheduler.MinRefreshDelayMs` | 30000 | `JCC_PARAM_BRIDGE_TOKEN_REFRESH_SCHEDULER_MIN_REFRESH_DELAY_MS` | 刷新延迟下限（TASK071 #3 — 对齐 TS jwtUtils.ts:157 clamp 30s：buffer 超过 expires_in 时防紧循环）。 |
| `ConnectionManager.WaitTimeoutMs` | 30000 | `JCC_PARAM_CONNECTION_MANAGER_WAIT_TIMEOUT_MS` | ConnectionManager WaitTimeout（时长；默认 30 秒） |
| `FlushGateOptions.DefaultFlushIntervalMs` | 1000 | `JCC_PARAM_FLUSH_GATE_OPTIONS_DEFAULT_FLUSH_INTERVAL_MS` | 定时刷新间隔（毫秒） |
| `FlushGateOptions.DefaultMaxBatchSize` | 100 | `JCC_PARAM_FLUSH_GATE_OPTIONS_DEFAULT_MAX_BATCH_SIZE` | 每批最大条目数 |
| `FlushGateOptions.DefaultMaxWaitMs` | 5000 | `JCC_PARAM_FLUSH_GATE_OPTIONS_DEFAULT_MAX_WAIT_MS` | 最大等待时间（毫秒），超过此时间强制刷新 |
| `HttpRequestSerializer.DefaultBufferSize` | 4096 | `JCC_PARAM_HTTP_REQUEST_SERIALIZER_DEFAULT_BUFFER_SIZE` | DefaultBufferSize（async_primitives） |
| `NdjsonParser.MaxSummaryLen` | 80 | `JCC_PARAM_NDJSON_PARSER_MAX_SUMMARY_LEN` | NDJSON 事件摘要截断长度 |
| `PipeHttpMessageHandler.ConnectTimeoutMs` | 5000 | `JCC_PARAM_PIPE_HTTP_MESSAGE_HANDLER_CONNECT_TIMEOUT_MS` | ConnectTimeoutMs（async_primitives） |
| `SerialBatchUploaderOptions.BaseDelayMs` | 500 | `JCC_PARAM_SERIAL_BATCH_UPLOADER_OPTIONS_BASE_DELAY_MS` | 批量事件上传指数退避基础延迟（毫秒） |
| `SerialBatchUploaderOptions.JitterMs` | 1000 | `JCC_PARAM_SERIAL_BATCH_UPLOADER_OPTIONS_JITTER_MS` | 批量事件上传抖动范围（毫秒） |
| `SerialBatchUploaderOptions.MaxBatchSize` | 500 | `JCC_PARAM_SERIAL_BATCH_UPLOADER_OPTIONS_MAX_BATCH_SIZE` | 批量事件上传最大批次大小 |
| `SerialBatchUploaderOptions.MaxDelayMs` | 8000 | `JCC_PARAM_SERIAL_BATCH_UPLOADER_OPTIONS_MAX_DELAY_MS` | 批量事件上传指数退避最大延迟（毫秒） |
| `SerialBatchUploaderOptions.MaxQueueSize` | 100000 | `JCC_PARAM_SERIAL_BATCH_UPLOADER_OPTIONS_MAX_QUEUE_SIZE` | 批量事件上传最大队列深度 |
| `SseAgentTransport.ConnectTimeoutMs` | 10000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_CONNECT_TIMEOUT_MS` | SseAgentTransport ConnectTimeout（时长；默认 10 秒） |
| `SseAgentTransport.Delay1Ms` | 50 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DELAY1_MS` | SseAgentTransport Delay（时长；默认 50 毫秒） |
| `SseAgentTransport.DelayMs` | 50 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DELAY_MS` | SseAgentTransport Delay（时长；默认 50 毫秒） |
| `SseAgentTransport.Duration1Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION1_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration2Ms` | 30000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION2_MS` | SseAgentTransport Duration（时长；默认 30 秒） |
| `SseAgentTransport.Duration3Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION3_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration4Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION4_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration5Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION5_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration6Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION6_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration7Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION7_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.Duration8Ms` | 5000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION8_MS` | SseAgentTransport Duration（时长；默认 5 秒） |
| `SseAgentTransport.DurationMs` | 30000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_DURATION_MS` | SseAgentTransport Duration（时长；默认 30 秒） |
| `SseAgentTransport.TimeoutMs` | 300000 | `JCC_PARAM_SSE_AGENT_TRANSPORT_TIMEOUT_MS` | SseAgentTransport Timeout（时长；默认 5 分钟） |
| `StdioProcessManager.Delay1Ms` | 50 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DELAY1_MS` | StdioProcessManager Delay（时长；默认 50 毫秒） |
| `StdioProcessManager.Delay2Ms` | 50 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DELAY2_MS` | StdioProcessManager Delay（时长；默认 50 毫秒） |
| `StdioProcessManager.DelayMs` | 500 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DELAY_MS` | StdioProcessManager Delay（时长；默认 500 毫秒） |
| `StdioProcessManager.Duration1Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION1_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration2Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION2_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration3Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION3_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration4Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION4_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration5Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION5_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration6Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION6_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.Duration7Ms` | 30000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION7_MS` | StdioProcessManager Duration（时长；默认 30 秒） |
| `StdioProcessManager.Duration8Ms` | 5000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION8_MS` | StdioProcessManager Duration（时长；默认 5 秒） |
| `StdioProcessManager.DurationMs` | 30000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_DURATION_MS` | StdioProcessManager Duration（时长；默认 30 秒） |
| `StdioProcessManager.WaitTimeout1Ms` | 30000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_WAIT_TIMEOUT1_MS` | StdioProcessManager WaitTimeout（时长；默认 30 秒） |
| `StdioProcessManager.WaitTimeoutMs` | 30000 | `JCC_PARAM_STDIO_PROCESS_MANAGER_WAIT_TIMEOUT_MS` | StdioProcessManager WaitTimeout（时长；默认 30 秒） |
| `TransportConfiguration.DefaultBufferSizeBytes` | 8192 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_BUFFER_SIZE_BYTES` | 默认缓冲区大小（字节） |
| `TransportConfiguration.DefaultMaxReconnectAttempts` | 10 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_MAX_RECONNECT_ATTEMPTS` | 默认最大重连次数 |
| `TransportConfiguration.DefaultMaxReconnectDelayMs` | 30000 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_MAX_RECONNECT_DELAY_MS` | 默认最大重连延迟（毫秒） |
| `TransportConfiguration.DefaultMessageDeduplicationCapacity` | 1000 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_MESSAGE_DEDUPLICATION_CAPACITY` | 默认消息去重容量 |
| `TransportConfiguration.DefaultReconnectDelayMs` | 1000 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_RECONNECT_DELAY_MS` | 默认重连延迟（毫秒） |
| `TransportConfiguration.DefaultRetryDelayMs` | 1000 | `JCC_PARAM_TRANSPORT_CONFIGURATION_DEFAULT_RETRY_DELAY_MS` | 默认重试延迟（毫秒） |
| `V1ReplBridgeTransport.BaseDelayMs` | 500 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_BASE_DELAY_MS` | 桥 v1 传输上传退避基础延迟（毫秒） |
| `V1ReplBridgeTransport.BatchFlushIntervalMs` | 100 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_BATCH_FLUSH_INTERVAL_MS` | BatchFlushIntervalMs（async_primitives） |
| `V1ReplBridgeTransport.BatchSize` | 500 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_BATCH_SIZE` | 桥 v1 传输上传最大批次大小 |
| `V1ReplBridgeTransport.CloseGraceMs` | 3000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_CLOSE_GRACE_MS` | CloseGraceMs（async_primitives） |
| `V1ReplBridgeTransport.DefaultBaseReconnectDelayMs` | 1000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_DEFAULT_BASE_RECONNECT_DELAY_MS` | DefaultBaseReconnectDelayMs（async_primitives） |
| `V1ReplBridgeTransport.DefaultMaxReconnectDelayMs` | 30000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_DEFAULT_MAX_RECONNECT_DELAY_MS` | DefaultMaxReconnectDelayMs（async_primitives） |
| `V1ReplBridgeTransport.DefaultReconnectGiveUpMs` | 600000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_DEFAULT_RECONNECT_GIVE_UP_MS` | DefaultReconnectGiveUpMs（async_primitives） |
| `V1ReplBridgeTransport.JitterMs` | 1000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_JITTER_MS` | 桥 v1 传输上传抖动范围（毫秒） |
| `V1ReplBridgeTransport.MaxDelayMs` | 8000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_MAX_DELAY_MS` | 桥 v1 传输上传退避最大延迟（毫秒） |
| `V1ReplBridgeTransport.MaxQueueSize` | 100000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_MAX_QUEUE_SIZE` | 桥 v1 传输上传最大队列深度 |
| `V1ReplBridgeTransport.PostTimeoutMs` | 15000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_POST_TIMEOUT_MS` | PostTimeoutMs（async_primitives） |
| `V1ReplBridgeTransport.SleepDetectionThresholdMs` | 60000 | `JCC_PARAM_V1_REPL_BRIDGE_TRANSPORT_SLEEP_DETECTION_THRESHOLD_MS` | SleepDetectionThresholdMs（async_primitives） |
| `V2ReplBridgeTransport.DelayMs` | 1000 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_DELAY_MS` | V2ReplBridgeTransport Delay（时长；默认 1 秒） |
| `V2ReplBridgeTransport.DeliveryBaseDelayMs` | 50 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_DELIVERY_BASE_DELAY_MS` | 桥 v2 投递上传退避基础延迟（毫秒） |
| `V2ReplBridgeTransport.DeliveryBatchSize` | 100 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_DELIVERY_BATCH_SIZE` | 桥 v2 投递上传最大批次大小 |
| `V2ReplBridgeTransport.DeliveryJitterMs` | 500 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_DELIVERY_JITTER_MS` | 桥 v2 投递上传抖动范围（毫秒） |
| `V2ReplBridgeTransport.DeliveryMaxQueueSize` | 10000 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_DELIVERY_MAX_QUEUE_SIZE` | 桥 v2 投递上传最大队列深度 |
| `V2ReplBridgeTransport.EventBaseDelayMs` | 100 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_EVENT_BASE_DELAY_MS` | 桥 v2 事件上传退避基础延迟（毫秒） |
| `V2ReplBridgeTransport.EventBatchSize` | 100 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_EVENT_BATCH_SIZE` | 桥 v2 事件上传最大批次大小 |
| `V2ReplBridgeTransport.EventJitterMs` | 500 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_EVENT_JITTER_MS` | 桥 v2 事件上传抖动范围（毫秒） |
| `V2ReplBridgeTransport.EventMaxQueueSize` | 10000 | `JCC_PARAM_V2_REPL_BRIDGE_TRANSPORT_EVENT_MAX_QUEUE_SIZE` | 桥 v2 事件上传最大队列深度 |

### cognition（224）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `AbsoluteTimeoutMiddleware.MaxSliceMs` | 30000 | `JCC_PARAM_ABSOLUTE_TIMEOUT_MIDDLEWARE_MAX_SLICE_MS` | AbsoluteTimeoutMiddleware MaxSlice（时长；默认 30 秒） |
| `AgentBackgroundSpawnMiddleware.SyncWaitBudgetMs` | 60000 | `JCC_PARAM_AGENT_BACKGROUND_SPAWN_MIDDLEWARE_SYNC_WAIT_BUDGET_MS` | AgentBackgroundSpawnMiddleware SyncWaitBudget（时长；默认 1 分钟） |
| `AiSlashPending.TtlMs` | 86400000 | `JCC_PARAM_AI_SLASH_PENDING_TTL_MS` | AI 斜杠待执行项最长保留时长（毫秒，默认 24 小时）— 超时孤儿文件由后续入队或回合末 Drain 清扫（ADR 0266） |
| `AnthropicSearchProvider.DefaultPriority` | 500 | `JCC_PARAM_ANTHROPIC_SEARCH_PROVIDER_DEFAULT_PRIORITY` | AnthropicSearchProvider 默认搜索优先级 |
| `ApiClient.Timeout1Ms` | 30000 | `JCC_PARAM_API_CLIENT_TIMEOUT1_MS` | ApiClient Timeout（时长；默认 30 秒） |
| `ApiClient.TimeoutMs` | 30000 | `JCC_PARAM_API_CLIENT_TIMEOUT_MS` | ApiClient Timeout（时长；默认 30 秒） |
| `ApiClient.WaitTimeoutMs` | 30000 | `JCC_PARAM_API_CLIENT_WAIT_TIMEOUT_MS` | ApiClient WaitTimeout（时长；默认 30 秒） |
| `ApiContextManagementService.DefaultMaxInputTokens` | 180000 | `JCC_PARAM_API_CONTEXT_MANAGEMENT_SERVICE_DEFAULT_MAX_INPUT_TOKENS` | DefaultMaxInputTokens（cognition） |
| `ApiContextManagementService.DefaultTargetInputTokens` | 40000 | `JCC_PARAM_API_CONTEXT_MANAGEMENT_SERVICE_DEFAULT_TARGET_INPUT_TOKENS` | DefaultTargetInputTokens（cognition） |
| `AwaySummaryOptions.AutoSaveIntervalMs` | 300000 | `JCC_PARAM_AWAY_SUMMARY_OPTIONS_AUTO_SAVE_INTERVAL_MS` | AwaySummaryOptions AutoSaveInterval（时长；默认 5 分钟） |
| `AwaySummaryOptions.MaxEventAgeMs` | 86400000 | `JCC_PARAM_AWAY_SUMMARY_OPTIONS_MAX_EVENT_AGE_MS` | AwaySummaryOptions MaxEventAge（时长；默认 1 天） |
| `BashSystemActuator.MaxSnapshotCount` | 200 | `JCC_PARAM_BASH_SYSTEM_ACTUATOR_MAX_SNAPSHOT_COUNT` | Bash 环境快照保留数量上限 |
| `BatchSkill.MaxAgents` | 30 | `JCC_PARAM_BATCH_SKILL_MAX_AGENTS` | MaxAgents（cognition） |
| `BatchSkill.MinAgents` | 5 | `JCC_PARAM_BATCH_SKILL_MIN_AGENTS` | MinAgents（cognition） |
| `BraveSearchProvider.DefaultPriority` | 300 | `JCC_PARAM_BRAVE_SEARCH_PROVIDER_DEFAULT_PRIORITY` | BraveSearchProvider 默认搜索优先级 |
| `BriefLogic.DefaultMaxAttachmentSize` | 10485760 | `JCC_PARAM_BRIEF_LOGIC_DEFAULT_MAX_ATTACHMENT_SIZE` | DefaultMaxAttachmentSize（cognition） |
| `BuildQueueBase.DurationMs` | 30000 | `JCC_PARAM_BUILD_QUEUE_BASE_DURATION_MS` | BuildQueueBase Duration（时长；默认 30 秒） |
| `CacheBreakDetector.CacheEvictionAbsoluteThreshold` | 2000 | `JCC_PARAM_CACHE_BREAK_DETECTOR_CACHE_EVICTION_ABSOLUTE_THRESHOLD` | CacheEvictionAbsoluteThreshold（cognition） |
| `CacheBreakDetector.CacheEvictionRelativeThreshold` | 0.95 | `JCC_PARAM_CACHE_BREAK_DETECTOR_CACHE_EVICTION_RELATIVE_THRESHOLD` | CacheEvictionRelativeThreshold（cognition） |
| `CacheBreakDetector.Ttl1HourMs` | 3600000 | `JCC_PARAM_CACHE_BREAK_DETECTOR_TTL1_HOUR_MS` | CacheBreakDetector Ttl1Hour（时长；默认 1 小时） |
| `CacheBreakDetector.Ttl5MinMs` | 300000 | `JCC_PARAM_CACHE_BREAK_DETECTOR_TTL5_MIN_MS` | CacheBreakDetector Ttl5Min（时长；默认 5 分钟） |
| `CodeCacheMiddleware.DurationMs` | 3600000 | `JCC_PARAM_CODE_CACHE_MIDDLEWARE_DURATION_MS` | CodeCacheMiddleware Duration（时长；默认 1 小时） |
| `CompoundOperationToolHandlers.DelayMs` | 300 | `JCC_PARAM_COMPOUND_OPERATION_TOOL_HANDLERS_DELAY_MS` | CompoundOperationToolHandlers Delay（时长；默认 300 毫秒） |
| `ContextCollapseOptions.MaxSegmentsToCollapse` | 10 | `JCC_PARAM_CONTEXT_COLLAPSE_OPTIONS_MAX_SEGMENTS_TO_COLLAPSE` | 上下文折叠单次最多折叠段数 |
| `ContextCollapseOptions.MaxSummaryLength` | 200 | `JCC_PARAM_CONTEXT_COLLAPSE_OPTIONS_MAX_SUMMARY_LENGTH` | 上下文折叠摘要最大字符数 |
| `ContextCollapseOptions.MinSegmentTokenCount` | 100 | `JCC_PARAM_CONTEXT_COLLAPSE_OPTIONS_MIN_SEGMENT_TOKEN_COUNT` | 上下文折叠可折叠段最小 Token 数 |
| `ContextHandoff.CheckpointMaxTokens` | 2000 | `JCC_PARAM_CONTEXT_HANDOFF_CHECKPOINT_MAX_TOKENS` | 交接文档 token 上限；超限拒绝切换并回退 Legacy（DSG082） |
| `ContextHandoff.RecallMaxTokens` | 4000 | `JCC_PARAM_CONTEXT_HANDOFF_RECALL_MAX_TOKENS` | recall_history 返回内容 token 上限（默认 4K，超限截断并记日志，DSG082） |
| `ContextHandoff.RecentMessagesToKeep` | 6 | `JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP` | 上下文交接新窗口保留的最近完整消息条数（按 tool-call 组对齐，不拆组，DSG082） |
| `ContextHandoff.TriggerPercent` | 80 | `JCC_PARAM_CONTEXT_HANDOFF_TRIGGER_PERCENT` | 上下文交接触发阈值（占上下文窗口百分比；必须低于现有自动压缩硬阈值，DSG082） |
| `ContextHandoff.WriteTimeoutMs` | 60000 | `JCC_PARAM_CONTEXT_HANDOFF_WRITE_TIMEOUT_MS` | 写交接文档/存档超时（毫秒）；超时即回退 Legacy，不阻塞回合（DSG082） |
| `ContextLayer.DefaultIndexLength` | 50 | `JCC_PARAM_CONTEXT_LAYER_DEFAULT_INDEX_LENGTH` | 上下文层默认索引摘要长度（字符） |
| `ContextLayer.DefaultSummaryLength` | 200 | `JCC_PARAM_CONTEXT_LAYER_DEFAULT_SUMMARY_LENGTH` | 上下文层默认内容摘要长度（字符） |
| `ContextLayer.IndexTargetRatio` | 10 | `JCC_PARAM_CONTEXT_LAYER_INDEX_TARGET_RATIO` | IndexTargetRatio（cognition） |
| `ContextLayer.SummaryTargetRatio` | 4 | `JCC_PARAM_CONTEXT_LAYER_SUMMARY_TARGET_RATIO` | SummaryTargetRatio（cognition） |
| `ContextMapFold.ChunkTokenBudget` | 12000 | `JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET` | 单块 map 的 token 预算（按 tool-call 组对齐不拆组，DSG084） |
| `ContextMapFold.MapSummaryMaxTokens` | 800 | `JCC_PARAM_CONTEXT_MAP_FOLD_MAP_SUMMARY_MAX_TOKENS` | 单块 map 输出 token 上限（超限/格式错拒绝该块并回退 Legacy，DSG084） |
| `ContextMapFold.ReduceMaxTokens` | 2000 | `JCC_PARAM_CONTEXT_MAP_FOLD_REDUCE_MAX_TOKENS` | 顶层交接文档/根 map token 上限（超限拒绝切窗，DSG084） |
| `ContextMapFold.WriteTimeoutMs` | 60000 | `JCC_PARAM_CONTEXT_MAP_FOLD_WRITE_TIMEOUT_MS` | 生成/存档/切换硬超时（毫秒；超时回退 Legacy 不阻塞回合，DSG084） |
| `ContextMapRetrieval.MaxTokens` | 4000 | `JCC_PARAM_CONTEXT_MAP_RETRIEVAL_MAX_TOKENS` | 单次 recall_map 返回内容 token 上限（超限截断并记日志，DSG084） |
| `CrossProcessBuildLock.PollIntervalMs` | 100 | `JCC_PARAM_CROSS_PROCESS_BUILD_LOCK_POLL_INTERVAL_MS` | CrossProcessBuildLock PollInterval（时长；默认 100 毫秒） |
| `DToTProbes.GitLogLimit` | 300 | `JCC_PARAM_DTO_TPROBES_GIT_LOG_LIMIT` | GitLogLimit（cognition） |
| `DToTProbes.MaxCodeFiles` | 6000 | `JCC_PARAM_DTO_TPROBES_MAX_CODE_FILES` | MaxCodeFiles（cognition） |
| `DToTProbes.MaxDocFiles` | 4000 | `JCC_PARAM_DTO_TPROBES_MAX_DOC_FILES` | MaxDocFiles（cognition） |
| `DToTProbes.MaxFileBytes` | 524288 | `JCC_PARAM_DTO_TPROBES_MAX_FILE_BYTES` | MaxFileBytes（cognition） |
| `DToTProbes.MaxMemoryFiles` | 1000 | `JCC_PARAM_DTO_TPROBES_MAX_MEMORY_FILES` | MaxMemoryFiles（cognition） |
| `DToTProbes.MaxRefs` | 5 | `JCC_PARAM_DTO_TPROBES_MAX_REFS` | MaxRefs（cognition） |
| `DToTStateMachine.MaxSteps` | 64 | `JCC_PARAM_DTO_TSTATE_MACHINE_MAX_STEPS` | MaxSteps（cognition） |
| `DToTStateMachine.SupplementWindowMs` | 1800000 | `JCC_PARAM_DTO_TSTATE_MACHINE_SUPPLEMENT_WINDOW_MS` | DToTStateMachine SupplementWindow（时长；默认 30 分钟） |
| `DeepSeekSearchProvider.DefaultPriority` | 90 | `JCC_PARAM_DEEP_SEEK_SEARCH_PROVIDER_DEFAULT_PRIORITY` | DeepSeekSearchProvider 默认搜索优先级 |
| `DesktopInputToolHandlers.MaxHoldMs` | 60000 | `JCC_PARAM_DESKTOP_INPUT_TOOL_HANDLERS_MAX_HOLD_MS` | 规范层 hold_key 长按最大时长（毫秒，防秒/毫秒误传，TASK343） |
| `DesktopOverlayToolHandlers.DelayMs` | 50 | `JCC_PARAM_DESKTOP_OVERLAY_TOOL_HANDLERS_DELAY_MS` | DesktopOverlayToolHandlers Delay（时长；默认 50 毫秒） |
| `DesktopPulseOverlay.FrameCount` | 10 | `JCC_PARAM_DESKTOP_PULSE_OVERLAY_FRAME_COUNT` | FrameCount（cognition） |
| `DesktopSceneZoomService.ClearThreshold` | 64 | `JCC_PARAM_DESKTOP_SCENE_ZOOM_SERVICE_CLEAR_THRESHOLD` | ClearThreshold（cognition） |
| `DiminishingReturnsDetector.ConsecutiveThreshold` | 3 | `JCC_PARAM_DIMINISHING_RETURNS_DETECTOR_CONSECUTIVE_THRESHOLD` | ConsecutiveThreshold（cognition） |
| `DiminishingReturnsDetector.LowValueThreshold` | 0.1 | `JCC_PARAM_DIMINISHING_RETURNS_DETECTOR_LOW_VALUE_THRESHOLD` | LowValueThreshold（cognition） |
| `DiminishingReturnsDetector.MinimumSampleSize` | 2 | `JCC_PARAM_DIMINISHING_RETURNS_DETECTOR_MINIMUM_SAMPLE_SIZE` | MinimumSampleSize（cognition） |
| `DynamicKeywordConfig.RegexTimeoutMs` | 500 | `JCC_PARAM_DYNAMIC_KEYWORD_CONFIG_REGEX_TIMEOUT_MS` | DynamicKeywordConfig RegexTimeout（时长；默认 500 毫秒） |
| `DynamicKeywordConfigService.DebounceIntervalMs` | 200 | `JCC_PARAM_DYNAMIC_KEYWORD_CONFIG_SERVICE_DEBOUNCE_INTERVAL_MS` | DynamicKeywordConfigService DebounceInterval（时长；默认 200 毫秒） |
| `EnvironmentToolHandlers.MaxWaitForIdleSeconds` | 120 | `JCC_PARAM_ENVIRONMENT_TOOL_HANDLERS_MAX_WAIT_FOR_IDLE_SECONDS` | 桌面 wait_for_idle 最大等待（秒） |
| `FeatureFlagOptions.Duration1Ms` | 600000 | `JCC_PARAM_FEATURE_FLAG_OPTIONS_DURATION1_MS` | FeatureFlagOptions Duration（时长；默认 10 分钟） |
| `FeatureFlagOptions.DurationMs` | 300000 | `JCC_PARAM_FEATURE_FLAG_OPTIONS_DURATION_MS` | FeatureFlagOptions Duration（时长；默认 5 分钟） |
| `FileSpecialFormatReader.DefaultMaxReadTokens` | 25000 | `JCC_PARAM_FILE_SPECIAL_FORMAT_READER_DEFAULT_MAX_READ_TOKENS` | DefaultMaxReadTokens（cognition） |
| `HistorySnipService.EstimatedCharsPerToken` | 4 | `JCC_PARAM_HISTORY_SNIP_SERVICE_ESTIMATED_CHARS_PER_TOKEN` | EstimatedCharsPerToken（cognition） |
| `InformationEntropyGuardian.MinDetectionLength` | 100 | `JCC_PARAM_INFORMATION_ENTROPY_GUARDIAN_MIN_DETECTION_LENGTH` | MinDetectionLength（cognition） |
| `InformationEntropyGuardian.SbCheckInterval` | 50 | `JCC_PARAM_INFORMATION_ENTROPY_GUARDIAN_SB_CHECK_INTERVAL` | SbCheckInterval（cognition） |
| `KeywordInjectionMiddleware.MaxMissLogSize` | 1048576 | `JCC_PARAM_KEYWORD_INJECTION_MIDDLEWARE_MAX_MISS_LOG_SIZE` | MaxMissLogSize（cognition） |
| `LogicFingerprintConfig.FingerprintPrefixLen` | 200 | `JCC_PARAM_LOGIC_FINGERPRINT_CONFIG_FINGERPRINT_PREFIX_LEN` | 逻辑指纹检测前缀长度（字符） |
| `LogicFingerprintConfig.FingerprintSuffixLen` | 200 | `JCC_PARAM_LOGIC_FINGERPRINT_CONFIG_FINGERPRINT_SUFFIX_LEN` | 逻辑指纹检测后缀长度（字符） |
| `LongRunningTaskRegistry.MaxRetries` | 5 | `JCC_PARAM_LONG_RUNNING_TASK_REGISTRY_MAX_RETRIES` | 长时间任务最大续期次数 |
| `LoopInterventionMiddleware.InductionIntervalMs` | 600000 | `JCC_PARAM_LOOP_INTERVENTION_MIDDLEWARE_INDUCTION_INTERVAL_MS` | LoopInterventionMiddleware InductionInterval（时长；默认 10 分钟） |
| `LoopInterventionOptions.ConfirmationWindowMs` | 5000 | `JCC_PARAM_LOOP_INTERVENTION_OPTIONS_CONFIRMATION_WINDOW_MS` | LoopInterventionOptions ConfirmationWindow（时长；默认 5 秒） |
| `LoopPatternDetectorConfig.WindowSize` | 100 | `JCC_PARAM_LOOP_PATTERN_DETECTOR_CONFIG_WINDOW_SIZE` | 循环模式检测器基类默认窗口大小 |
| `MemoryRecallMiddleware.MaxContentChars` | 240 | `JCC_PARAM_MEMORY_RECALL_MIDDLEWARE_MAX_CONTENT_CHARS` | 单条内容截断长度。 |
| `MemoryRecallMiddleware.MaxMemories` | 5 | `JCC_PARAM_MEMORY_RECALL_MIDDLEWARE_MAX_MEMORIES` | 查询期记忆召回单轮最多注入条数 |
| `MemoryRecallMiddleware.MaxTotalChars` | 2500 | `JCC_PARAM_MEMORY_RECALL_MIDDLEWARE_MAX_TOTAL_CHARS` | 查询期相关记忆召回注入文本总字符上限（默认 2500，对齐 WorkBuddy 整理主题目录预算） |
| `MemoryRecallMiddleware.MinQueryLength` | 4 | `JCC_PARAM_MEMORY_RECALL_MIDDLEWARE_MIN_QUERY_LENGTH` | 触发召回的最小输入长度（基准用「含空格」，中文没有词边界，改用字符数）。 |
| `MemoryRecallMiddleware.MinTopScore` | 0.15 | `JCC_PARAM_MEMORY_RECALL_MIDDLEWARE_MIN_TOP_SCORE` | 最高分低于此值视为「全不相关」，宁可不注入。 |
| `MessageHealer.DefaultMaxToolResultChars` | 50000 | `JCC_PARAM_MESSAGE_HEALER_DEFAULT_MAX_TOOL_RESULT_CHARS` | 消息修复默认截断工具结果的最大字符数 |
| `MicrocompactService.BytesPerToken` | 4 | `JCC_PARAM_MICROCOMPACT_SERVICE_BYTES_PER_TOKEN` | 粗略估算：每4字节≈1个token（英文为主时约4字符/token） |
| `MicrocompactService.ImageMaxTokenSize` | 2000 | `JCC_PARAM_MICROCOMPACT_SERVICE_IMAGE_MAX_TOKEN_SIZE` | 图片/文档类内容块的固定token估算值 — 对齐 TS 端逻辑 |
| `OutputLoopConfig.CheckInterval` | 50 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_CHECK_INTERVAL` | 输出循环检测最小检查间隔（字符） |
| `OutputLoopConfig.CooldownChars` | 500 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_COOLDOWN_CHARS` | 输出循环检测冷却期字符数 |
| `OutputLoopConfig.MaxPatternLength` | 500 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_MAX_PATTERN_LENGTH` | 输出循环检测最大重复模式长度 |
| `OutputLoopConfig.MinPatternLength` | 10 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_MIN_PATTERN_LENGTH` | 输出循环检测最小重复模式长度 |
| `OutputLoopConfig.RequiredRepeats` | 10 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_REQUIRED_REPEATS` | 输出循环检测触发所需重复次数 |
| `OutputLoopConfig.WindowSize` | 2000 | `JCC_PARAM_OUTPUT_LOOP_CONFIG_WINDOW_SIZE` | 输出循环检测器窗口大小（字符） |
| `OutputLoopDetector.CheckInterval` | 50 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_CHECK_INTERVAL` | 输出循环检测器默认检查间隔（字符） |
| `OutputLoopDetector.CooldownChars` | 500 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_COOLDOWN_CHARS` | 输出循环检测器默认冷却期字符数 |
| `OutputLoopDetector.MaxPatternLength` | 500 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_MAX_PATTERN_LENGTH` | 输出循环检测器默认最大模式长度 |
| `OutputLoopDetector.MinPatternLength` | 10 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_MIN_PATTERN_LENGTH` | 输出循环检测器默认最小模式长度 |
| `OutputLoopDetector.RequiredRepeats` | 10 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_REQUIRED_REPEATS` | 输出循环检测器默认所需重复次数 |
| `OutputLoopDetector.WindowSize` | 2000 | `JCC_PARAM_OUTPUT_LOOP_DETECTOR_WINDOW_SIZE` | 输出循环检测器默认窗口大小（字符） |
| `PdfPageRenderer.JpegQuality` | 80 | `JCC_PARAM_PDF_PAGE_RENDERER_JPEG_QUALITY` | PDF 页渲染 JPEG 质量（1-100） |
| `PdfPageRenderer.RenderHeight` | 1100 | `JCC_PARAM_PDF_PAGE_RENDERER_RENDER_HEIGHT` | PDF 页渲染高度（像素） |
| `PdfPageRenderer.RenderWidth` | 850 | `JCC_PARAM_PDF_PAGE_RENDERER_RENDER_WIDTH` | PDF 页渲染宽度（像素） |
| `PerceptionDaemon.DefaultIntervalMs` | 1000 | `JCC_PARAM_PERCEPTION_DAEMON_DEFAULT_INTERVAL_MS` | watch 默认评估间隔（毫秒） |
| `PerceptionDaemon.DefaultTtlMs` | 1800000 | `JCC_PARAM_PERCEPTION_DAEMON_DEFAULT_TTL_MS` | watch 默认存活时间（毫秒） |
| `PerceptionDaemon.IdleTimeoutMs` | 300000 | `JCC_PARAM_PERCEPTION_DAEMON_IDLE_TIMEOUT_MS` | 独立进程无活动 watch/请求后的空闲退出时间（毫秒） |
| `PerceptionDaemon.MaxContentBytes` | 65536 | `JCC_PARAM_PERCEPTION_DAEMON_MAX_CONTENT_BYTES` | file_contains 最大读取字节数与请求体上限 |
| `PerceptionDaemon.MaxIntervalMs` | 60000 | `JCC_PARAM_PERCEPTION_DAEMON_MAX_INTERVAL_MS` | watch 最大评估间隔（毫秒） |
| `PerceptionDaemon.MaxTtlMs` | 86400000 | `JCC_PARAM_PERCEPTION_DAEMON_MAX_TTL_MS` | watch 最大存活时间（毫秒） |
| `PerceptionDaemon.MaxWatches` | 32 | `JCC_PARAM_PERCEPTION_DAEMON_MAX_WATCHES` | 独立进程最多保留的 watch 数量 |
| `PerceptionDaemon.MinIntervalMs` | 500 | `JCC_PARAM_PERCEPTION_DAEMON_MIN_INTERVAL_MS` | watch 最小评估间隔（毫秒）— 防止投递高频探测拖垮进程 |
| `PerceptionDaemon.MinTtlMs` | 100 | `JCC_PARAM_PERCEPTION_DAEMON_MIN_TTL_MS` | watch 最小存活时间（毫秒） |
| `PerceptionDaemon.Port` | 43000 | `JCC_PARAM_PERCEPTION_DAEMON_PORT` | 感知独立进程基础端口（按 appdata 稳定哈希偏移，避免不同环境串台） |
| `PerceptionDaemon.SourceTimeoutMs` | 250 | `JCC_PARAM_PERCEPTION_DAEMON_SOURCE_TIMEOUT_MS` | 查询端 daemon 感知源单轮收集超时（毫秒）— 超时显式降级，不阻塞快路径 |
| `PerceptionDaemon.StartupTimeoutMs` | 900 | `JCC_PARAM_PERCEPTION_DAEMON_STARTUP_TIMEOUT_MS` | 自动拉起独立进程时等待健康检查的上限（毫秒） |
| `PerceptionDaemon.TickMs` | 200 | `JCC_PARAM_PERCEPTION_DAEMON_TICK_MS` | 独立进程评估循环 tick（毫秒） |
| `PerceptionDaemon.WatchdogStaleMs` | 60000 | `JCC_PARAM_PERCEPTION_DAEMON_WATCHDOG_STALE_MS` | 心跳看门狗停滞阈值（毫秒）：心跳文件最近写入距今超过该值判定卡死（ADR 0269 二期） |
| `PerceptionSession.DeadReapGraceMs` | 5000 | `JCC_PARAM_PERCEPTION_SESSION_DEAD_REAP_GRACE_MS` | 死进程对账宽限（活跃毫秒）— 避免与正常注销收尾竞态 |
| `PerceptionSession.LongTaskPumpIntervalMs` | 3600000 | `JCC_PARAM_PERCEPTION_SESSION_LONG_TASK_PUMP_INTERVAL_MS` | 长任务自检泵送间隔（毫秒，默认 1 小时）— 要求诚实汇报、检查主任务偏差、写记忆并回溯历史 |
| `PerceptionSession.MaxEventChars` | 240 | `JCC_PARAM_PERCEPTION_SESSION_MAX_EVENT_CHARS` | 单条感知事件文本上限（字符） |
| `PerceptionSession.MaxHandles` | 6 | `JCC_PARAM_PERCEPTION_SESSION_MAX_HANDLES` | 单次感知最多列出的运行中句柄数 |
| `PerceptionSession.MaxMustDeliverRounds` | 2 | `JCC_PARAM_PERCEPTION_SESSION_MAX_MUST_DELIVER_ROUNDS` | 收尾前必达事件回灌轮次上限 — 防止感知事件永久卡住收尾 |
| `PerceptionSession.ReNotifyActiveMs` | 120000 | `JCC_PARAM_PERCEPTION_SESSION_RE_NOTIFY_ACTIVE_MS` | 运行中句柄重复提示间隔（活跃毫秒）— 无变化不重复注入 |
| `PerceptionSession.SourceTimeoutMs` | 300 | `JCC_PARAM_PERCEPTION_SESSION_SOURCE_TIMEOUT_MS` | 单个感知源超时（毫秒）— 超时降级为 Unknown，不拖慢循环 |
| `PerceptionSession.TotalBudgetMs` | 800 | `JCC_PARAM_PERCEPTION_SESSION_TOTAL_BUDGET_MS` | 单次感知总预算（毫秒）— 全部源并行收集的上限 |
| `PerceptionSession.WarningActiveMs` | 30000 | `JCC_PARAM_PERCEPTION_SESSION_WARNING_ACTIVE_MS` | 运行中句柄首次告警阈值（活跃毫秒） |
| `PerceptionSession.WatchdogEscalateMs` | 3600000 | `JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_ESCALATE_MS` | 后台任务健康看门狗升级阈值（活跃毫秒，默认 1 小时）— 要求 AI 查进程/锁/通信/邮箱并决定取消或换工具 |
| `PerceptionSession.WatchdogMonitorIntervalMs` | 5000 | `JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_MONITOR_INTERVAL_MS` | 会话级常驻看门狗后台扫描间隔（毫秒，默认 5 秒）— 跨查询独立定时采样并主动唤醒空闲会话（ADR 0227） |
| `PerceptionSession.WatchdogRecoveryMaxAttempts` | 2 | `JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_RECOVERY_MAX_ATTEMPTS` | 看门狗只读任务自动恢复的最大尝试次数（含首次，默认 2）— 超过后只升级不重启 |
| `PerceptionSession.WatchdogSuspectMs` | 300000 | `JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_SUSPECT_MS` | 后台任务健康看门狗怀疑阈值（活跃毫秒，默认 5 分钟）— 进入 Suspect/Diagnosing 并提示 AI 查进度 |
| `PlanSlugGenerator.MaxSlugRetries` | 10 | `JCC_PARAM_PLAN_SLUG_GENERATOR_MAX_SLUG_RETRIES` | MaxSlugRetries（cognition） |
| `PreRequestBudgetGuardMiddleware.CjkCharsPerToken` | 1.5 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_CJK_CHARS_PER_TOKEN` | CjkCharsPerToken（cognition） |
| `PreRequestBudgetGuardMiddleware.EmergencyTargetRatio` | 0.5 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_EMERGENCY_TARGET_RATIO` | EmergencyTargetRatio（cognition） |
| `PreRequestBudgetGuardMiddleware.EmergencyThreshold` | 1.0 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_EMERGENCY_THRESHOLD` | EmergencyThreshold（cognition） |
| `PreRequestBudgetGuardMiddleware.MessageOverheadTokens` | 4.0 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_MESSAGE_OVERHEAD_TOKENS` | MessageOverheadTokens（cognition） |
| `PreRequestBudgetGuardMiddleware.NonCjkCharsPerToken` | 4.0 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_NON_CJK_CHARS_PER_TOKEN` | NonCjkCharsPerToken（cognition） |
| `PreRequestBudgetGuardMiddleware.PreventiveTargetRatio` | 0.65 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_PREVENTIVE_TARGET_RATIO` | PreventiveTargetRatio（cognition） |
| `PreRequestBudgetGuardMiddleware.PreventiveThreshold` | 0.7 | `JCC_PARAM_PRE_REQUEST_BUDGET_GUARD_MIDDLEWARE_PREVENTIVE_THRESHOLD` | 请求前预算守卫的预防性裁剪触发占比 |
| `ProcessOutputCollector.SpillThresholdChars` | 100000 | `JCC_PARAM_PROCESS_OUTPUT_COLLECTOR_SPILL_THRESHOLD_CHARS` | SpillThresholdChars（cognition） |
| `ProcessToolHandlers.DelayMs` | 500 | `JCC_PARAM_PROCESS_TOOL_HANDLERS_DELAY_MS` | ProcessToolHandlers Delay（时长；默认 500 毫秒） |
| `QueryEngine.LoopIntervention.MaxLoopWarnings` | 3 | `JCC_PARAM_QUERY_ENGINE_LOOP_INTERVENTION_MAX_LOOP_WARNINGS` | 查询循环检测的累计警告上限，达到后强制结束 |
| `QueryEngine.LoopIntervention.MaxRepeatedToolCalls` | 3 | `JCC_PARAM_QUERY_ENGINE_LOOP_INTERVENTION_MAX_REPEATED_TOOL_CALLS` | 同签名工具连续重复调用次数上限 |
| `QueryLoopMiddleware.QueryBackendChannelCapacity` | 256 | `JCC_PARAM_QUERY_LOOP_MIDDLEWARE_QUERY_BACKEND_CHANNEL_CAPACITY` | 查询后端 chunk 通道容量 — 有界通道向引擎施加背压，防止消费端停滞时无限堆积。 |
| `QueryLoopMiddleware.QueryBackendPollIntervalMs` | 50 | `JCC_PARAM_QUERY_LOOP_MIDDLEWARE_QUERY_BACKEND_POLL_INTERVAL_MS` | 查询后端等待引擎 chunk 的轮询间隔（毫秒）— 期间排空子代理事件。 |
| `ReleaseNotesService.DurationMs` | 3600000 | `JCC_PARAM_RELEASE_NOTES_SERVICE_DURATION_MS` | ReleaseNotesService Duration（时长；默认 1 小时） |
| `ReleaseNotesService.TimeoutMs` | 5000 | `JCC_PARAM_RELEASE_NOTES_SERVICE_TIMEOUT_MS` | ReleaseNotesService Timeout（时长；默认 5 秒） |
| `ReminderInjectionMiddleware.DurationMs` | 120000 | `JCC_PARAM_REMINDER_INJECTION_MIDDLEWARE_DURATION_MS` | ReminderInjectionMiddleware Duration（时长；默认 2 分钟） |
| `RemoteTriggerService.LinkedTimeoutMs` | 20000 | `JCC_PARAM_REMOTE_TRIGGER_SERVICE_LINKED_TIMEOUT_MS` | RemoteTriggerService LinkedTimeout（时长；默认 20 秒） |
| `SaveContextMiddleware.DelayMs` | 200 | `JCC_PARAM_SAVE_CONTEXT_MIDDLEWARE_DELAY_MS` | SaveContextMiddleware Delay（时长；默认 200 毫秒） |
| `SearXngSearchProvider.DefaultPriority` | 400 | `JCC_PARAM_SEAR_XNG_SEARCH_PROVIDER_DEFAULT_PRIORITY` | SearXngSearchProvider 默认搜索优先级 |
| `SearchService.MaxContentLineLength` | 500 | `JCC_PARAM_SEARCH_SERVICE_MAX_CONTENT_LINE_LENGTH` | MaxContentLineLength（cognition） |
| `SedEditParser.RegexTimeoutMs` | 5000 | `JCC_PARAM_SED_EDIT_PARSER_REGEX_TIMEOUT_MS` | SedEditParser RegexTimeout（时长；默认 5 秒） |
| `SendReminderInjector.DefaultCooldownMs` | 600000 | `JCC_PARAM_SEND_REMINDER_INJECTOR_DEFAULT_COOLDOWN_MS` | SendReminderInjector DefaultCooldown（时长；默认 10 分钟） |
| `SerperSearchProvider.DefaultPriority` | 200 | `JCC_PARAM_SERPER_SEARCH_PROVIDER_DEFAULT_PRIORITY` | SerperSearchProvider 默认搜索优先级 |
| `SessionMemoryPromptTemplate.MaxSectionLength` | 2000 | `JCC_PARAM_SESSION_MEMORY_PROMPT_TEMPLATE_MAX_SECTION_LENGTH` | MaxSectionLength（cognition） |
| `SessionMemoryPromptTemplate.MaxTotalSessionMemoryTokens` | 12000 | `JCC_PARAM_SESSION_MEMORY_PROMPT_TEMPLATE_MAX_TOTAL_SESSION_MEMORY_TOKENS` | MaxTotalSessionMemoryTokens（cognition） |
| `SessionStore.MaxRetainedSessions` | 16 | `JCC_PARAM_SESSION_STORE_MAX_RETAINED_SESSIONS` | 保留的会话代次上限（TASK135 B3）— /clear 保守不回收旧桶（在途查询还要写）， 靠这个上限防止长会话内存线性增长；按最近访问淘汰，在途查询每回合 GetLog 都会刷新访问时间。 |
| `SessionToolMap.DurationMs` | 5000 | `JCC_PARAM_SESSION_TOOL_MAP_DURATION_MS` | SessionToolMap Duration（时长；默认 5 秒） |
| `SessionToolMap.GracePeriodMs` | 120000 | `JCC_PARAM_SESSION_TOOL_MAP_GRACE_PERIOD_MS` | SessionToolMap GracePeriod（时长；默认 2 分钟） |
| `SessionToolMap.HardLimitMs` | 1800000 | `JCC_PARAM_SESSION_TOOL_MAP_HARD_LIMIT_MS` | SessionToolMap HardLimit（时长；默认 30 分钟） |
| `SessionToolMap.UndeliveredFallbackMs` | 3600000 | `JCC_PARAM_SESSION_TOOL_MAP_UNDELIVERED_FALLBACK_MS` | SessionToolMap UndeliveredFallback（时长；默认 1 小时） |
| `ShannonEntropyConfig.WindowSize` | 10 | `JCC_PARAM_SHANNON_ENTROPY_CONFIG_WINDOW_SIZE` | Shannon 熵减检测器历史窗口大小 |
| `ShellBuildInterceptMiddleware.DefaultTimeoutMs` | 30000 | `JCC_PARAM_SHELL_BUILD_INTERCEPT_MIDDLEWARE_DEFAULT_TIMEOUT_MS` | ShellBuildInterceptMiddleware DefaultTimeout（时长；默认 30 秒） |
| `ShellBuildInterceptMiddleware.MaxTailLines` | 15 | `JCC_PARAM_SHELL_BUILD_INTERCEPT_MIDDLEWARE_MAX_TAIL_LINES` | 编译输出截断后保留的尾部行数 |
| `ShellExecutionMiddleware.DurationMs` | 1000 | `JCC_PARAM_SHELL_EXECUTION_MIDDLEWARE_DURATION_MS` | ShellExecutionMiddleware Duration（时长；默认 1 秒） |
| `ShellImageOutputDetector.MaxImageFileSizeBytes` | 20971520 | `JCC_PARAM_SHELL_IMAGE_OUTPUT_DETECTOR_MAX_IMAGE_FILE_SIZE_BYTES` | Shell 输出图片自动压缩阈值（字节） |
| `ShellSedInterceptMiddleware.CreatedAtThresholdMs` | 60000 | `JCC_PARAM_SHELL_SED_INTERCEPT_MIDDLEWARE_CREATED_AT_THRESHOLD_MS` | ShellSedInterceptMiddleware CreatedAtThreshold（时长；默认 1 分钟） |
| `ShellSedInterceptMiddleware.SedConfirmationWindowMs` | 60000 | `JCC_PARAM_SHELL_SED_INTERCEPT_MIDDLEWARE_SED_CONFIRMATION_WINDOW_MS` | ShellSedInterceptMiddleware SedConfirmationWindow（时长；默认 1 分钟） |
| `ShellToolHandlers.BackgroundOutput.DefaultOutputTimeoutMs` | 30000 | `JCC_PARAM_SHELL_TOOL_HANDLERS_BACKGROUND_OUTPUT_DEFAULT_OUTPUT_TIMEOUT_MS` | 默认阻塞等待上限（毫秒）— 对齐基准 30000。 |
| `ShellToolHandlers.BackgroundOutput.MaxOutputTimeoutMs` | 600000 | `JCC_PARAM_SHELL_TOOL_HANDLERS_BACKGROUND_OUTPUT_MAX_OUTPUT_TIMEOUT_MS` | 等待上限硬上限（毫秒）— 对齐基准 600000。 |
| `ShellToolHandlers.DefaultTimeoutMs` | 180000 | `JCC_PARAM_SHELL_TOOL_HANDLERS_DEFAULT_TIMEOUT_MS` | Shell 命令默认超时（毫秒） |
| `ShellToolHandlers.MaxManagedTasksListed` | 10 | `JCC_PARAM_SHELL_TOOL_HANDLERS_MAX_MANAGED_TASKS_LISTED` | list 视图里托管任务最多列出的条数 — 宿主持有终态条目，长会话不做上限会淹没'正在跑'的那几条 |
| `ShellToolHandlers.SuspendedThresholdMs` | 60000 | `JCC_PARAM_SHELL_TOOL_HANDLERS_SUSPENDED_THRESHOLD_MS` | ShellToolHandlers SuspendedThreshold（时长；默认 1 分钟） |
| `SkillDiscoveryService.DurationMs` | 500 | `JCC_PARAM_SKILL_DISCOVERY_SERVICE_DURATION_MS` | SkillDiscoveryService Duration（时长；默认 500 毫秒） |
| `SkillSearchService.IndexTtlMs` | 300000 | `JCC_PARAM_SKILL_SEARCH_SERVICE_INDEX_TTL_MS` | SkillSearchService IndexTtl（时长；默认 5 分钟） |
| `SkillService.CacheExpirationMs` | 300000 | `JCC_PARAM_SKILL_SERVICE_CACHE_EXPIRATION_MS` | SkillService CacheExpiration（时长；默认 5 分钟） |
| `SourceFingerprintCache.CacheValidityMs` | 1000 | `JCC_PARAM_SOURCE_FINGERPRINT_CACHE_CACHE_VALIDITY_MS` | SourceFingerprintCache CacheValidity（时长；默认 1 秒） |
| `StreamTokenDetector.DurationMs` | 100 | `JCC_PARAM_STREAM_TOKEN_DETECTOR_DURATION_MS` | StreamTokenDetector Duration（时长；默认 100 毫秒） |
| `SubAgentSearchProvider.DefaultPriority` | 999 | `JCC_PARAM_SUB_AGENT_SEARCH_PROVIDER_DEFAULT_PRIORITY` | SubAgentSearchProvider 默认搜索优先级 |
| `SubAgentSearchProvider.MaxHtmlLength` | 50000 | `JCC_PARAM_SUB_AGENT_SEARCH_PROVIDER_MAX_HTML_LENGTH` | 子智能体搜索抓取 HTML 截断长度 |
| `SubmoduleParallelDownloader.LatencyThresholdMs` | 2000 | `JCC_PARAM_SUBMODULE_PARALLEL_DOWNLOADER_LATENCY_THRESHOLD_MS` | SubmoduleParallelDownloader LatencyThreshold（时长；默认 2 秒） |
| `SubmoduleParallelDownloader.ProbeTimeoutMs` | 3000 | `JCC_PARAM_SUBMODULE_PARALLEL_DOWNLOADER_PROBE_TIMEOUT_MS` | SubmoduleParallelDownloader ProbeTimeout（时长；默认 3 秒） |
| `SystemActuatorBase.SystemActuatorReclaimTimeoutMs` | 300000 | `JCC_PARAM_SYSTEM_ACTUATOR_BASE_SYSTEM_ACTUATOR_RECLAIM_TIMEOUT_MS` | SystemActuatorBase SystemActuatorReclaimTimeout（时长；默认 5 分钟） |
| `SystemActuatorCommandContext.KillThresholdMs` | 300000 | `JCC_PARAM_SYSTEM_ACTUATOR_COMMAND_CONTEXT_KILL_THRESHOLD_MS` | SystemActuatorCommandContext KillThreshold（时长；默认 5 分钟） |
| `SystemActuatorCommandContext.SizeWatchdogIntervalMs` | 5000 | `JCC_PARAM_SYSTEM_ACTUATOR_COMMAND_CONTEXT_SIZE_WATCHDOG_INTERVAL_MS` | SizeWatchdogIntervalMs（cognition） |
| `SystemActuatorCommandContext.TimeoutDurationMs` | 600000 | `JCC_PARAM_SYSTEM_ACTUATOR_COMMAND_CONTEXT_TIMEOUT_DURATION_MS` | SystemActuatorCommandContext TimeoutDuration（时长；默认 10 分钟） |
| `SystemActuatorCommandContext.WaitTimeoutMs` | 10000 | `JCC_PARAM_SYSTEM_ACTUATOR_COMMAND_CONTEXT_WAIT_TIMEOUT_MS` | SystemActuatorCommandContext WaitTimeout（时长；默认 10 秒） |
| `SystemActuatorCommandContext.WarningThresholdMs` | 30000 | `JCC_PARAM_SYSTEM_ACTUATOR_COMMAND_CONTEXT_WARNING_THRESHOLD_MS` | SystemActuatorCommandContext WarningThreshold（时长；默认 30 秒） |
| `SystemActuatorRegistry.DelayMs` | 100 | `JCC_PARAM_SYSTEM_ACTUATOR_REGISTRY_DELAY_MS` | SystemActuatorRegistry Delay（时长；默认 100 毫秒） |
| `TarballDownloader.MaxRetries` | 3 | `JCC_PARAM_TARBALL_DOWNLOADER_MAX_RETRIES` | MaxRetries（cognition） |
| `TavilySearchProvider.DefaultPriority` | 100 | `JCC_PARAM_TAVILY_SEARCH_PROVIDER_DEFAULT_PRIORITY` | TavilySearchProvider 默认搜索优先级 |
| `ToolDurationHistory.MaxSampleMs` | 14400000 | `JCC_PARAM_TOOL_DURATION_HISTORY_MAX_SAMPLE_MS` | 样本上限（毫秒）— 超过 4 小时视为异常样本（进程被外部挂住），不进推荐 |
| `ToolDurationHistory.MaxSamples` | 8 | `JCC_PARAM_TOOL_DURATION_HISTORY_MAX_SAMPLES` | 命令时长历史每个命令保留的样本数 |
| `ToolDurationHistory.MaxSuggestMs` | 1500000 | `JCC_PARAM_TOOL_DURATION_HISTORY_MAX_SUGGEST_MS` | 推荐超时安全上界 — 必须低于 SessionToolMap 硬上限（默认 30 分钟），免得推荐值自己撞到兜底处决 |
| `ToolDurationHistory.MinSampleMs` | 500 | `JCC_PARAM_TOOL_DURATION_HISTORY_MIN_SAMPLE_MS` | 样本下限（毫秒）— 低于此值多半是缓存命中或命令不存在，不进推荐 |
| `ToolTaskToolHandlers.DefaultWaitMilliseconds` | 30000 | `JCC_PARAM_TOOL_TASK_TOOL_HANDLERS_DEFAULT_WAIT_MILLISECONDS` | DefaultWaitMilliseconds（cognition） |
| `TranscriptPersistMiddleware.StreamingFlushChars` | 512 | `JCC_PARAM_TRANSCRIPT_PERSIST_MIDDLEWARE_STREAMING_FLUSH_CHARS` | 流式旁路落盘节流：累积字符阈值（ADR 0166 — 与 200ms 时间阈值先到者触发）。 |
| `UpdateStartupCheck.CheckTimeoutMs` | 15000 | `JCC_PARAM_UPDATE_STARTUP_CHECK_CHECK_TIMEOUT_MS` | 启动更新检查拉取清单的网络预算（毫秒） |
| `UpdateStartupCheck.DownloadTimeoutMs` | 600000 | `JCC_PARAM_UPDATE_STARTUP_CHECK_DOWNLOAD_TIMEOUT_MS` | 启动自动更新下载安装的网络预算（毫秒） |
| `UpdateStartupCheck.NoticeWaitMs` | 500 | `JCC_PARAM_UPDATE_STARTUP_CHECK_NOTICE_WAIT_MS` | 非交互 -p 退出前等待启动更新检查完成以显示提示的上限（毫秒） |
| `VcrOptions.RequestTimeoutMs` | 30000 | `JCC_PARAM_VCR_OPTIONS_REQUEST_TIMEOUT_MS` | VcrOptions RequestTimeout（时长；默认 30 秒） |
| `VisionToolHandlers.CancelAfter1Ms` | 30000 | `JCC_PARAM_VISION_TOOL_HANDLERS_CANCEL_AFTER1_MS` | VisionToolHandlers CancelAfter（时长；默认 30 秒） |
| `VisionToolHandlers.CancelAfterMs` | 30000 | `JCC_PARAM_VISION_TOOL_HANDLERS_CANCEL_AFTER_MS` | VisionToolHandlers CancelAfter（时长；默认 30 秒） |
| `VoiceOptions.MaxRecordingDurationMs` | 300000 | `JCC_PARAM_VOICE_OPTIONS_MAX_RECORDING_DURATION_MS` | VoiceOptions MaxRecordingDuration（时长；默认 5 分钟） |
| `VoiceOptions.SilenceDetectionIntervalMs` | 1000 | `JCC_PARAM_VOICE_OPTIONS_SILENCE_DETECTION_INTERVAL_MS` | VoiceOptions SilenceDetectionInterval（时长；默认 1 秒） |
| `VoiceOptions.SilenceTimeoutMs` | 3000 | `JCC_PARAM_VOICE_OPTIONS_SILENCE_TIMEOUT_MS` | VoiceOptions SilenceTimeout（时长；默认 3 秒） |
| `VoiceService.DelayMs` | 100 | `JCC_PARAM_VOICE_SERVICE_DELAY_MS` | VoiceService Delay（时长；默认 100 毫秒） |
| `WebContentProcessingMiddleware.MaxMarkdownLength` | 100000 | `JCC_PARAM_WEB_CONTENT_PROCESSING_MIDDLEWARE_MAX_MARKDOWN_LENGTH` | Web 内容处理 Markdown 长度上限 |
| `WebDomainGate.CheckTimeoutMs` | 10000 | `JCC_PARAM_WEB_DOMAIN_GATE_CHECK_TIMEOUT_MS` | WebDomainGate CheckTimeout（时长；默认 10 秒） |
| `WebFetchCache.CacheTtlMs` | 900000 | `JCC_PARAM_WEB_FETCH_CACHE_CACHE_TTL_MS` | WebFetchCache CacheTtl（时长；默认 15 分钟） |
| `WebFetchCache.DomainCheckTtlMs` | 300000 | `JCC_PARAM_WEB_FETCH_CACHE_DOMAIN_CHECK_TTL_MS` | WebFetchCache DomainCheckTtl（时长；默认 5 分钟） |
| `WebFetchCache.ExpirationScanFrequency1Ms` | 120000 | `JCC_PARAM_WEB_FETCH_CACHE_EXPIRATION_SCAN_FREQUENCY1_MS` | WebFetchCache ExpirationScanFrequency（时长；默认 2 分钟） |
| `WebFetchCache.ExpirationScanFrequencyMs` | 300000 | `JCC_PARAM_WEB_FETCH_CACHE_EXPIRATION_SCAN_FREQUENCY_MS` | WebFetchCache ExpirationScanFrequency（时长；默认 5 分钟） |
| `WebFetchCache.MaxCacheSizeBytes` | 52428800 | `JCC_PARAM_WEB_FETCH_CACHE_MAX_CACHE_SIZE_BYTES` | WebFetch URL 缓存容量上限（字节） |
| `WebFetchCache.MaxDomainCheckEntries` | 128 | `JCC_PARAM_WEB_FETCH_CACHE_MAX_DOMAIN_CHECK_ENTRIES` | WebFetch 域名预检缓存条目上限 |
| `WebFetchMiddleware.MaxHttpContentLength` | 10485760 | `JCC_PARAM_WEB_FETCH_MIDDLEWARE_MAX_HTTP_CONTENT_LENGTH` | MaxHttpContentLength（cognition） |
| `WebFetchMiddleware.MaxRedirects` | 10 | `JCC_PARAM_WEB_FETCH_MIDDLEWARE_MAX_REDIRECTS` | MaxRedirects（cognition） |
| `WebFetchProvider.MaxAttempts` | 3 | `JCC_PARAM_WEB_FETCH_PROVIDER_MAX_ATTEMPTS` | WebFetchProvider 最大尝试次数（含首次；默认 3） |
| `WebFetchProvider.RequestTimeoutMs` | 30000 | `JCC_PARAM_WEB_FETCH_PROVIDER_REQUEST_TIMEOUT_MS` | WebFetchProvider 单次请求超时（时长；默认 30 秒） |
| `WebFetchProvider.RetryBaseDelayMs` | 500 | `JCC_PARAM_WEB_FETCH_PROVIDER_RETRY_BASE_DELAY_MS` | WebFetchProvider 重试基础退避（时长；默认 500 毫秒） |
| `WebFetchProvider.RetryMaxDelayMs` | 5000 | `JCC_PARAM_WEB_FETCH_PROVIDER_RETRY_MAX_DELAY_MS` | WebFetchProvider 重试最大退避（时长；默认 5 秒） |
| `WebValidationMiddleware.MaxUrlLength` | 2000 | `JCC_PARAM_WEB_VALIDATION_MIDDLEWARE_MAX_URL_LENGTH` | MaxUrlLength（cognition） |
| `Win32DesktopInputService.ClickIntervalMs` | 50 | `JCC_PARAM_WIN32_DESKTOP_INPUT_SERVICE_CLICK_INTERVAL_MS` | ClickIntervalMs（cognition） |
| `Win32DesktopInputService.DragStepCount` | 20 | `JCC_PARAM_WIN32_DESKTOP_INPUT_SERVICE_DRAG_STEP_COUNT` | DragStepCount（cognition） |
| `Win32DesktopInputService.DragStepDelayMs` | 10 | `JCC_PARAM_WIN32_DESKTOP_INPUT_SERVICE_DRAG_STEP_DELAY_MS` | DragStepDelayMs（cognition） |
| `Win32EnvironmentAwarenessService.DelayMs` | 100 | `JCC_PARAM_WIN32_ENVIRONMENT_AWARENESS_SERVICE_DELAY_MS` | Win32EnvironmentAwarenessService Delay（时长；默认 100 毫秒） |
| `Win32WindowShakeService.MaxParentTraversal` | 16 | `JCC_PARAM_WIN32_WINDOW_SHAKE_SERVICE_MAX_PARENT_TRAVERSAL` | MaxParentTraversal（cognition） |
| `Win32WindowShakeService.StepMs` | 80 | `JCC_PARAM_WIN32_WINDOW_SHAKE_SERVICE_STEP_MS` | StepMs（cognition） |
| `WindowShakeCoordinator.ShakeIntervalMs` | 1000 | `JCC_PARAM_WINDOW_SHAKE_COORDINATOR_SHAKE_INTERVAL_MS` | 震动最小间隔（毫秒） — 1 秒去抖。 |
| `WriteNotifyNode.WaitTimeout1Ms` | 5000 | `JCC_PARAM_WRITE_NOTIFY_NODE_WAIT_TIMEOUT1_MS` | WriteNotifyNode WaitTimeout（时长；默认 5 秒） |
| `WriteNotifyNode.WaitTimeoutMs` | 10000 | `JCC_PARAM_WRITE_NOTIFY_NODE_WAIT_TIMEOUT_MS` | WriteNotifyNode WaitTimeout（时长；默认 10 秒） |

### composition（41）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `AgentWaker.WakeCooldownMs` | 500 | `JCC_PARAM_AGENT_WAKER_WAKE_COOLDOWN_MS` | 同类事件冷却窗口（毫秒）— 一次投递窗口内的重复事件直接丢弃 |
| `AuditLogMiddleware.MaxAuditLength` | 200 | `JCC_PARAM_AUDIT_LOG_MIDDLEWARE_MAX_AUDIT_LENGTH` | MaxAuditLength（composition） |
| `AutoDreamStopHook.DurationMs` | 5000 | `JCC_PARAM_AUTO_DREAM_STOP_HOOK_DURATION_MS` | AutoDreamStopHook Duration（时长；默认 5 秒） |
| `AutoDreamStopHook.WaitTimeoutMs` | 5000 | `JCC_PARAM_AUTO_DREAM_STOP_HOOK_WAIT_TIMEOUT_MS` | AutoDreamStopHook WaitTimeout（时长；默认 5 秒） |
| `BackgroundStatusDigestProvider.MaxCommandChars` | 40 | `JCC_PARAM_BACKGROUND_STATUS_DIGEST_PROVIDER_MAX_COMMAND_CHARS` | 单条命令/描述的截断长度 — 一行一条，避免长命令撑爆摘要。 |
| `BackgroundStatusDigestProvider.MaxEntries` | 5 | `JCC_PARAM_BACKGROUND_STATUS_DIGEST_PROVIDER_MAX_ENTRIES` | 摘要最多列出的目标组数 — 注入面是'现状提醒'不是审计视图，超出部分折叠。 |
| `BackgroundStatusDigestProvider.MaxHandlesPerGroup` | 4 | `JCC_PARAM_BACKGROUND_STATUS_DIGEST_PROVIDER_MAX_HANDLES_PER_GROUP` | 同一目标最多列出的句柄数 — 重复发起不该把一行写成句柄墙，其余折叠成计数。 |
| `BehaviorProbe.DefaultRequests` | 60 | `JCC_PARAM_BEHAVIOR_PROBE_DEFAULT_REQUESTS` | 行为探针默认请求数 |
| `BehaviorProbe.DefaultWindowSeconds` | 60 | `JCC_PARAM_BEHAVIOR_PROBE_DEFAULT_WINDOW_SECONDS` | DefaultWindowSeconds（composition） |
| `BridgeMainCommand.TimeoutMs` | 30000 | `JCC_PARAM_BRIDGE_MAIN_COMMAND_TIMEOUT_MS` | BridgeMainCommand Timeout（时长；默认 30 秒） |
| `CommitCommand.CancelAfterMs` | 15000 | `JCC_PARAM_COMMIT_COMMAND_CANCEL_AFTER_MS` | CommitCommand CancelAfter（时长；默认 15 秒） |
| `CommitCommand.ConfirmationWindowMs` | 60000 | `JCC_PARAM_COMMIT_COMMAND_CONFIRMATION_WINDOW_MS` | CommitCommand ConfirmationWindow（时长；默认 1 分钟） |
| `CompactCommand.MaxPtRetries` | 3 | `JCC_PARAM_COMPACT_COMMAND_MAX_PT_RETRIES` | 上下文过长时自动精简后的最大重试次数 |
| `DiffCommand.CancelAfterMs` | 15000 | `JCC_PARAM_DIFF_COMMAND_CANCEL_AFTER_MS` | DiffCommand CancelAfter（时长；默认 15 秒） |
| `DoctorCommand.CancelAfterMs` | 10000 | `JCC_PARAM_DOCTOR_COMMAND_CANCEL_AFTER_MS` | DoctorCommand CancelAfter（时长；默认 10 秒） |
| `DoctorCommand.TimeoutMs` | 5000 | `JCC_PARAM_DOCTOR_COMMAND_TIMEOUT_MS` | DoctorCommand Timeout（时长；默认 5 秒） |
| `ExecuteCommand.MaxOutputDetailChars` | 4000 | `JCC_PARAM_EXECUTE_COMMAND_MAX_OUTPUT_DETAIL_CHARS` | 工具执行结果详情输出截断长度（字符） |
| `HelpCommand.AllPageSize` | 20 | `JCC_PARAM_HELP_COMMAND_ALL_PAGE_SIZE` | 帮助命令 /help all 分页每页命令条数 |
| `HubCredentialProbe.TimeoutMs` | 2000 | `JCC_PARAM_HUB_CREDENTIAL_PROBE_TIMEOUT_MS` | HubCredentialProbe Timeout（时长；默认 2 秒） |
| `InitCommand.TimeoutMs` | 2000 | `JCC_PARAM_INIT_COMMAND_TIMEOUT_MS` | InitCommand Timeout（时长；默认 2 秒） |
| `InsightsCommand.ChunkSize` | 25000 | `JCC_PARAM_INSIGHTS_COMMAND_CHUNK_SIZE` | 洞察命令分析转录文本的分块大小（字符） |
| `MonthlySpendAlerts.FirstMark` | 70 | `JCC_PARAM_MONTHLY_SPEND_ALERTS_FIRST_MARK` | 月度花费首档告警线（占月限额百分比，默认 70；/status 月度花费告警，对齐 Codex 0.178） |
| `MonthlySpendAlerts.SecondMark` | 85 | `JCC_PARAM_MONTHLY_SPEND_ALERTS_SECOND_MARK` | 月度花费第二档告警线（占月限额百分比，默认 85；/status 月度花费告警，对齐 Codex 0.178） |
| `NodeProfileResolver.MaxInheritanceDepth` | 3 | `JCC_PARAM_NODE_PROFILE_RESOLVER_MAX_INHERITANCE_DEPTH` | MaxInheritanceDepth（composition） |
| `PermissionJudgeClient.JudgeTimeoutMs` | 3000 | `JCC_PARAM_PERMISSION_JUDGE_CLIENT_JUDGE_TIMEOUT_MS` | PermissionJudgeClient JudgeTimeout（时长；默认 3 秒） |
| `PickerSearch.Threshold` | 25 | `JCC_PARAM_PICKER_SEARCH_THRESHOLD` | 模型选择器搜索框出现阈值（可选模型数超过该值时 /model 选择器显示搜索框，默认 25，对齐 Claude Code 2.1.334） |
| `ResetConfigCommand.TimeoutMs` | 2000 | `JCC_PARAM_RESET_CONFIG_COMMAND_TIMEOUT_MS` | ResetConfigCommand Timeout（时长；默认 2 秒） |
| `SamplingCommand.MaxTemperature` | 2.0 | `JCC_PARAM_SAMPLING_COMMAND_MAX_TEMPERATURE` | 采样温度参数上限 |
| `SecurityReviewCommand.CancelAfterMs` | 15000 | `JCC_PARAM_SECURITY_REVIEW_COMMAND_CANCEL_AFTER_MS` | SecurityReviewCommand CancelAfter（时长；默认 15 秒） |
| `ShakeMessagePollerHostedService.PollIntervalMs` | 2000 | `JCC_PARAM_SHAKE_MESSAGE_POLLER_HOSTED_SERVICE_POLL_INTERVAL_MS` | ShakeMessagePollerHostedService PollInterval（时长；默认 2 秒） |
| `ToolCapabilityGate.SampleLimit` | 6 | `JCC_PARAM_TOOL_CAPABILITY_GATE_SAMPLE_LIMIT` | 能力门禁诊断展示的被裁工具名样本数 |
| `ToolTaskBudget.AgentMs` | 1800000 | `JCC_PARAM_TOOL_TASK_BUDGET_AGENT_MS` | 后台子代理运行时长预算（默认 30 分钟，活跃时长口径；TASK366） |
| `ToolTaskBudget.BuildMs` | 600000 | `JCC_PARAM_TOOL_TASK_BUDGET_BUILD_MS` | 编译队列运行时长预算（默认 10 分钟，活跃时长口径；TASK366） |
| `ToolTaskBudget.DefaultMs` | 300000 | `JCC_PARAM_TOOL_TASK_BUDGET_DEFAULT_MS` | 托管工具任务运行时长预算（默认 5 分钟，活跃时长口径；TASK366） |
| `ToolTaskBudget.OverrunMemoryMs` | 86400000 | `JCC_PARAM_TOOL_TASK_BUDGET_OVERRUN_MEMORY_MS` | 上次超预算校准预算的有效期（默认 24 小时；过期不再据上次超时抬高预算，TASK367） |
| `ToolTaskBudget.ProcessMs` | 600000 | `JCC_PARAM_TOOL_TASK_BUDGET_PROCESS_MS` | 运行中进程运行时长预算（默认 10 分钟，活跃时长口径；TASK366） |
| `ToolTaskBudget.ShellMs` | 600000 | `JCC_PARAM_TOOL_TASK_BUDGET_SHELL_MS` | shell 后台任务运行时长预算（默认 10 分钟，活跃时长口径；TASK366） |
| `ToolTaskBudget.WarnPercent` | 80 | `JCC_PARAM_TOOL_TASK_BUDGET_WARN_PERCENT` | 后台任务已用预算达到该百分比即注入软提示（默认 80；TASK366） |
| `ToolTimeoutNotifier.InfoThresholdMs` | 60000 | `JCC_PARAM_TOOL_TIMEOUT_NOTIFIER_INFO_THRESHOLD_MS` | ToolTimeoutNotifier InfoThreshold（时长；默认 1 分钟） |
| `ToolTimeoutNotifier.TimeoutMs` | 180000 | `JCC_PARAM_TOOL_TIMEOUT_NOTIFIER_TIMEOUT_MS` | ToolTimeoutNotifier Timeout（时长；默认 3 分钟） |
| `WorktreeCommand.StaleTimeoutMs` | 604800000 | `JCC_PARAM_WORKTREE_COMMAND_STALE_TIMEOUT_MS` | WorktreeCommand StaleTimeout（时长；默认 7 天） |

### guard（72）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `AsyncHookRegistry.TimeoutMs` | 15000 | `JCC_PARAM_ASYNC_HOOK_REGISTRY_TIMEOUT_MS` | AsyncHookRegistry Timeout（时长；默认 15 秒） |
| `ClusterPlanApprovalHookManager.DefaultTimeoutMs` | 60000 | `JCC_PARAM_CLUSTER_PLAN_APPROVAL_HOOK_MANAGER_DEFAULT_TIMEOUT_MS` | ClusterPlanApprovalHookManager DefaultTimeout（时长；默认 1 分钟） |
| `CommandDangerClassifier.MaxIndirectDepth` | 4 | `JCC_PARAM_COMMAND_DANGER_CLASSIFIER_MAX_INDIRECT_DEPTH` | 危险命令分类的间接命令展开最大深度 |
| `CommitAttributionGuard.RegexTimeoutMs` | 500 | `JCC_PARAM_COMMIT_ATTRIBUTION_GUARD_REGEX_TIMEOUT_MS` | CommitAttributionGuard 正则匹配超时（时长；默认 500 毫秒） |
| `CommitConstraintEchoChecker.Duration1Ms` | 500 | `JCC_PARAM_COMMIT_CONSTRAINT_ECHO_CHECKER_DURATION1_MS` | CommitConstraintEchoChecker Duration（时长；默认 500 毫秒） |
| `CommitConstraintEchoChecker.Duration2Ms` | 500 | `JCC_PARAM_COMMIT_CONSTRAINT_ECHO_CHECKER_DURATION2_MS` | CommitConstraintEchoChecker Duration（时长；默认 500 毫秒） |
| `CommitConstraintEchoChecker.DurationMs` | 500 | `JCC_PARAM_COMMIT_CONSTRAINT_ECHO_CHECKER_DURATION_MS` | CommitConstraintEchoChecker Duration（时长；默认 500 毫秒） |
| `ConfigChangeNotifier.DurationMs` | 500 | `JCC_PARAM_CONFIG_CHANGE_NOTIFIER_DURATION_MS` | ConfigChangeNotifier Duration（时长；默认 500 毫秒） |
| `ConfigMigrationRunner.HistoryLimit` | 10 | `JCC_PARAM_CONFIG_MIGRATION_RUNNER_HISTORY_LIMIT` | 版本标记里最多保留的记录条数 —— 只留最近几步，避免文件随时间无限增长。 |
| `ConfigRoot.CacheSlidingExpirationMs` | 1800000 | `JCC_PARAM_CONFIG_ROOT_CACHE_SLIDING_EXPIRATION_MS` | ConfigRoot CacheSlidingExpiration（时长；默认 30 分钟） |
| `DeletionConfirmNode.DefaultBudgetMs` | 1500 | `JCC_PARAM_DELETION_CONFIRM_NODE_DEFAULT_BUDGET_MS` | DefaultBudgetMs（guard） |
| `DeletionConfirmNode.DefaultCautionBytes` | 1048576 | `JCC_PARAM_DELETION_CONFIRM_NODE_DEFAULT_CAUTION_BYTES` | 默认容量软阈：1 MiB（超过即算容量嫌疑）。 |
| `DeletionConfirmNode.DefaultMaxDeleteFiles` | 1000 | `JCC_PARAM_DELETION_CONFIRM_NODE_DEFAULT_MAX_DELETE_FILES` | DefaultMaxDeleteFiles（guard） |
| `DeletionConfirmNode.DefaultMaxFiles` | 200000 | `JCC_PARAM_DELETION_CONFIRM_NODE_DEFAULT_MAX_FILES` | DefaultMaxFiles（guard） |
| `DeletionConfirmNode.DefaultWarnBytes` | 536870912 | `JCC_PARAM_DELETION_CONFIRM_NODE_DEFAULT_WARN_BYTES` | 默认容量硬阈：512 MiB（0.5GB，达到即阻断）。 |
| `DeletionGuardRules.RegexTimeoutMs` | 200 | `JCC_PARAM_DELETION_GUARD_RULES_REGEX_TIMEOUT_MS` | 删除保护 PowerShell 脚本扫描正则超时（毫秒，超时按 fail-closed 阻断） |
| `DockerSandboxProvider.ContainerCreateTimeoutMs` | 30000 | `JCC_PARAM_DOCKER_SANDBOX_PROVIDER_CONTAINER_CREATE_TIMEOUT_MS` | Docker 沙箱创建容器超时（毫秒） |
| `DockerSandboxProvider.ContainerRemoveTimeoutMs` | 10000 | `JCC_PARAM_DOCKER_SANDBOX_PROVIDER_CONTAINER_REMOVE_TIMEOUT_MS` | Docker 沙箱移除容器超时（毫秒） |
| `DockerSandboxProvider.ExecuteTimeoutMs` | 30000 | `JCC_PARAM_DOCKER_SANDBOX_PROVIDER_EXECUTE_TIMEOUT_MS` | Docker 沙箱执行命令默认超时（毫秒） |
| `DurationConfirmGuard.ConfirmAboveSeconds` | 120 | `JCC_PARAM_DURATION_CONFIRM_GUARD_CONFIRM_ABOVE_SECONDS` | 时长参数二阶段确认阈值（秒）：换算后超过此值要求回显确认码（ADR 0216） |
| `FastModeService.DurationMs` | 300000 | `JCC_PARAM_FAST_MODE_SERVICE_DURATION_MS` | FastModeService Duration（时长；默认 5 分钟） |
| `HookConditionEvaluator.RegexMatchTimeoutMs` | 500 | `JCC_PARAM_HOOK_CONDITION_EVALUATOR_REGEX_MATCH_TIMEOUT_MS` | 正则匹配超时（毫秒）— ReDoS 防护:超过此时间则视为恶意正则,抛 RegexMatchTimeoutException 被 MatchesPattern catch 后返回 false |
| `HookEventBroadcaster.DurationMs` | 1000 | `JCC_PARAM_HOOK_EVENT_BROADCASTER_DURATION_MS` | HookEventBroadcaster Duration（时长；默认 1 秒） |
| `HookEventBroadcaster.MaxPendingEvents` | 100 | `JCC_PARAM_HOOK_EVENT_BROADCASTER_MAX_PENDING_EVENTS` | MaxPendingEvents（guard） |
| `InteractiveHandler.AutoApproveConfidenceThreshold` | 0.85 | `JCC_PARAM_INTERACTIVE_HANDLER_AUTO_APPROVE_CONFIDENCE_THRESHOLD` | 分类器自动批准所需的最低置信度 |
| `InteractiveHandler.GracePeriodMs` | 200 | `JCC_PARAM_INTERACTIVE_HANDLER_GRACE_PERIOD_MS` | 权限弹窗交互后的宽限期（毫秒），避免误触 |
| `InteractiveHandler.WaitTimeout1Ms` | 10000 | `JCC_PARAM_INTERACTIVE_HANDLER_WAIT_TIMEOUT1_MS` | InteractiveHandler WaitTimeout（时长；默认 10 秒） |
| `InteractiveHandler.WaitTimeoutMs` | 10000 | `JCC_PARAM_INTERACTIVE_HANDLER_WAIT_TIMEOUT_MS` | InteractiveHandler WaitTimeout（时长；默认 10 秒） |
| `InterruptHookManager.TimeoutMs` | 5000 | `JCC_PARAM_INTERRUPT_HOOK_MANAGER_TIMEOUT_MS` | InterruptHookManager Timeout（时长；默认 5 秒；回合取消后派发 Interrupt hook 的最长等待） |
| `LlmAutoModeClassifier.BudgetEntryLimit` | 1024 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_BUDGET_ENTRY_LIMIT` | LLM 自动模式分类器预算缓存条目上限 |
| `LlmAutoModeClassifier.BudgetTtlMs` | 1800000 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_BUDGET_TTL_MS` | LlmAutoModeClassifier BudgetTtl（时长；默认 30 分钟） |
| `LlmAutoModeClassifier.CacheEntryLimit` | 512 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_CACHE_ENTRY_LIMIT` | LLM 自动模式分类器结果缓存条目上限 |
| `LlmAutoModeClassifier.CacheTtlMs` | 1800000 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_CACHE_TTL_MS` | LlmAutoModeClassifier CacheTtl（时长；默认 30 分钟） |
| `LlmAutoModeClassifier.DefaultMaxCallsPerTask` | 10 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_DEFAULT_MAX_CALLS_PER_TASK` | LLM 自动模式分类器单任务默认最大调用次数 |
| `LlmAutoModeClassifier.DefaultTimeoutMs` | 2500 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_DEFAULT_TIMEOUT_MS` | LLM 自动模式分类器默认超时（毫秒） |
| `LlmAutoModeClassifier.ExpirationScanFrequency1Ms` | 120000 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_EXPIRATION_SCAN_FREQUENCY1_MS` | LlmAutoModeClassifier ExpirationScanFrequency（时长；默认 2 分钟） |
| `LlmAutoModeClassifier.ExpirationScanFrequencyMs` | 120000 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_EXPIRATION_SCAN_FREQUENCY_MS` | LlmAutoModeClassifier ExpirationScanFrequency（时长；默认 2 分钟） |
| `LlmAutoModeClassifier.MaxCacheDirectoryLength` | 2048 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_CACHE_DIRECTORY_LENGTH` | LLM 自动模式分类器缓存目录路径最大长度 |
| `LlmAutoModeClassifier.MaxCacheIdentityLength` | 256 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_CACHE_IDENTITY_LENGTH` | LLM 自动模式分类器缓存身份字段最大长度 |
| `LlmAutoModeClassifier.MaxCacheParameterBytes` | 16384 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_CACHE_PARAMETER_BYTES` | LLM 自动模式分类器缓存参数最大字节数 |
| `LlmAutoModeClassifier.MaxCacheParameters` | 32 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_CACHE_PARAMETERS` | LLM 自动模式分类器缓存参数最多个数 |
| `LlmAutoModeClassifier.MaxCacheReasonLength` | 256 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_CACHE_REASON_LENGTH` | LLM 自动模式分类器缓存理由最大长度 |
| `LlmAutoModeClassifier.MaxOperationFieldLength` | 256 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_OPERATION_FIELD_LENGTH` | LLM 自动模式分类器操作字段最大长度 |
| `LlmAutoModeClassifier.MaxTimeoutMs` | 3000 | `JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_MAX_TIMEOUT_MS` | LLM 自动模式分类器超时上限（毫秒） |
| `MtpPerturbationNode.AnomalyThreshold` | 3 | `JCC_PARAM_MTP_PERTURBATION_NODE_ANOMALY_THRESHOLD` | MTP 扰动防御连续异常触发阈值 |
| `MtpPerturbationNode.LengthDeviationThreshold` | 2 | `JCC_PARAM_MTP_PERTURBATION_NODE_LENGTH_DEVIATION_THRESHOLD` | LengthDeviationThreshold（guard） |
| `MtpPerturbationNode.MaxRecords` | 100 | `JCC_PARAM_MTP_PERTURBATION_NODE_MAX_RECORDS` | MaxRecords（guard） |
| `PermissionExplainerPrompt.ContextMaxChars` | 1000 | `JCC_PARAM_PERMISSION_EXPLAINER_PROMPT_CONTEXT_MAX_CHARS` | 上下文预算 — 基准 extractConversationContext(messages, maxChars = 1000)。 |
| `PermissionExplainerPrompt.ContextMessageCount` | 3 | `JCC_PARAM_PERMISSION_EXPLAINER_PROMPT_CONTEXT_MESSAGE_COUNT` | 取最近几条 assistant 消息 — 基准 slice(-3)。 |
| `PermissionExplainerService.DefaultTimeoutMs` | 20000 | `JCC_PARAM_PERMISSION_EXPLAINER_SERVICE_DEFAULT_TIMEOUT_MS` | PermissionExplainerService DefaultTimeout（时长；默认 20 秒） |
| `PermissionManager.CacheExpirationMs` | 300000 | `JCC_PARAM_PERMISSION_MANAGER_CACHE_EXPIRATION_MS` | PermissionManager CacheExpiration（时长；默认 5 分钟） |
| `PermissionManager.DurationMs` | 1800000 | `JCC_PARAM_PERMISSION_MANAGER_DURATION_MS` | PermissionManager Duration（时长；默认 30 分钟） |
| `PkceGenerator.MaxVerifierLength` | 128 | `JCC_PARAM_PKCE_GENERATOR_MAX_VERIFIER_LENGTH` | MaxVerifierLength（guard） |
| `PkceGenerator.MinVerifierLength` | 43 | `JCC_PARAM_PKCE_GENERATOR_MIN_VERIFIER_LENGTH` | MinVerifierLength（guard） |
| `PlatformGuardRules.MaxMatchedPreviewLength` | 120 | `JCC_PARAM_PLATFORM_GUARD_RULES_MAX_MATCHED_PREVIEW_LENGTH` | 平台护栏诊断消息中命中片段最大展示字符数 |
| `PlatformGuardRules.MaxNestedDepth` | 3 | `JCC_PARAM_PLATFORM_GUARD_RULES_MAX_NESTED_DEPTH` | 平台护栏嵌套解释器命令（cmd /c、powershell -Command、bash -c）最大递归扫描深度 |
| `PlatformGuardRules.RegexTimeoutMs` | 200 | `JCC_PARAM_PLATFORM_GUARD_RULES_REGEX_TIMEOUT_MS` | 平台护栏高危命令/设备正则匹配超时（毫秒，超时按 fail-closed 阻断） |
| `PsAstParser.MaxCacheSize` | 256 | `JCC_PARAM_PS_AST_PARSER_MAX_CACHE_SIZE` | PowerShell AST 解析缓存条目上限 |
| `PsPathValidation.MaxDirsToList` | 5 | `JCC_PARAM_PS_PATH_VALIDATION_MAX_DIRS_TO_LIST` | 错误消息中最多显示的目录数 |
| `RemotePolicy.DefaultThrottleRetryAfterMs` | 60000 | `JCC_PARAM_REMOTE_POLICY_DEFAULT_THROTTLE_RETRY_AFTER_MS` | 远端策略 Throttle 动作缺少 RetryAfter 时的默认等待时长（毫秒） |
| `RemotePolicyOptions.Duration1Ms` | 900000 | `JCC_PARAM_REMOTE_POLICY_OPTIONS_DURATION1_MS` | RemotePolicyOptions Duration（时长；默认 15 分钟） |
| `RemotePolicyOptions.DurationMs` | 600000 | `JCC_PARAM_REMOTE_POLICY_OPTIONS_DURATION_MS` | RemotePolicyOptions Duration（时长；默认 10 分钟） |
| `RemoteSettingsOptions.Duration1Ms` | 1200000 | `JCC_PARAM_REMOTE_SETTINGS_OPTIONS_DURATION1_MS` | RemoteSettingsOptions Duration（时长；默认 20 分钟） |
| `RemoteSettingsOptions.DurationMs` | 900000 | `JCC_PARAM_REMOTE_SETTINGS_OPTIONS_DURATION_MS` | RemoteSettingsOptions Duration（时长；默认 15 分钟） |
| `SandboxIpcClient.CancelAfterMs` | 60000 | `JCC_PARAM_SANDBOX_IPC_CLIENT_CANCEL_AFTER_MS` | SandboxIpcClient CancelAfter（时长；默认 1 分钟） |
| `SandboxTimeoutGuard.AutoStopGraceMs` | 60000 | `JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS` | 沙箱执行超时后等待 AI 决策的宽限期（时长；默认 1 分钟，到期未决策自动终止进程，TASK366） |
| `ServiceRegistration.ExpirationScanFrequencyMs` | 300000 | `JCC_PARAM_SERVICE_REGISTRATION_EXPIRATION_SCAN_FREQUENCY_MS` | ServiceRegistration ExpirationScanFrequency（时长；默认 5 分钟） |
| `SessionHookManager.DefaultFunctionHookTimeoutSeconds` | 5 | `JCC_PARAM_SESSION_HOOK_MANAGER_DEFAULT_FUNCTION_HOOK_TIMEOUT_SECONDS` | 函数钩子默认超时（秒）— 与 TS 端 FunctionHook 默认值对齐 |
| `SubagentStopHookManager.HookTimeoutMs` | 60000 | `JCC_PARAM_SUBAGENT_STOP_HOOK_MANAGER_HOOK_TIMEOUT_MS` | SubagentStopHookManager HookTimeout（时长；默认 1 分钟） |
| `SwarmWorkerHandler.LeaderResponseTimeoutMs` | 30000 | `JCC_PARAM_SWARM_WORKER_HANDLER_LEADER_RESPONSE_TIMEOUT_MS` | SwarmWorkerHandler LeaderResponseTimeout（时长；默认 30 秒） |
| `TokenRefreshScheduler.DurationMs` | 300000 | `JCC_PARAM_TOKEN_REFRESH_SCHEDULER_DURATION_MS` | TokenRefreshScheduler Duration（时长；默认 5 分钟） |
| `VendorConnectionTester.TimeoutMs` | 10000 | `JCC_PARAM_VENDOR_CONNECTION_TESTER_TIMEOUT_MS` | 供应商连接测试单次请求超时（毫秒；超时返回 timeout 分类并提示检查网络或接入点） |

### llm（73）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `AgentActivityHistory.MaxEntries` | 200 | `JCC_PARAM_AGENT_ACTIVITY_HISTORY_MAX_ENTRIES` | MaxEntries（llm） |
| `AgentBase.PauseWaitTimeoutMs` | 5000 | `JCC_PARAM_AGENT_BASE_PAUSE_WAIT_TIMEOUT_MS` | AgentBase PauseWaitTimeout（时长；默认 5 秒） |
| `AgentDiscoveryService.AThresholdMs` | 30000 | `JCC_PARAM_AGENT_DISCOVERY_SERVICE_ATHRESHOLD_MS` | AgentDiscoveryService AThreshold（时长；默认 30 秒） |
| `AgentDiscoveryService.AcquireTimeout1Ms` | 10000 | `JCC_PARAM_AGENT_DISCOVERY_SERVICE_ACQUIRE_TIMEOUT1_MS` | AgentDiscoveryService AcquireTimeout（时长；默认 10 秒） |
| `AgentDiscoveryService.AcquireTimeoutMs` | 10000 | `JCC_PARAM_AGENT_DISCOVERY_SERVICE_ACQUIRE_TIMEOUT_MS` | AgentDiscoveryService AcquireTimeout（时长；默认 10 秒） |
| `AgentDiscoveryService.DurationMs` | 10000 | `JCC_PARAM_AGENT_DISCOVERY_SERVICE_DURATION_MS` | AgentDiscoveryService Duration（时长；默认 10 秒） |
| `AgentMemoryService.MaxEntrypointBytes` | 25000 | `JCC_PARAM_AGENT_MEMORY_SERVICE_MAX_ENTRYPOINT_BYTES` | MEMORY.md 最大字节数 — 对齐 TS MAX_ENTRYPOINT_BYTES |
| `AgentMemoryService.MaxEntrypointLines` | 200 | `JCC_PARAM_AGENT_MEMORY_SERVICE_MAX_ENTRYPOINT_LINES` | 子智能体入口记忆文件最大行数 |
| `AgentServiceImpl.DefaultSubAgentExpiryThresholdMs` | 900000 | `JCC_PARAM_AGENT_SERVICE_IMPL_DEFAULT_SUB_AGENT_EXPIRY_THRESHOLD_MS` | AgentServiceImpl DefaultSubAgentExpiryThreshold（时长；默认 15 分钟） |
| `AgentServiceImpl.MaxSliceMs` | 30000 | `JCC_PARAM_AGENT_SERVICE_IMPL_MAX_SLICE_MS` | AgentServiceImpl MaxSlice（时长；默认 30 秒） |
| `AgentStateMachine.DelayMs` | 100 | `JCC_PARAM_AGENT_STATE_MACHINE_DELAY_MS` | AgentStateMachine Delay（时长；默认 100 毫秒） |
| `AgentWorktreeService.AutoReclaimGraceMs` | 300000 | `JCC_PARAM_AGENT_WORKTREE_SERVICE_AUTO_RECLAIM_GRACE_MS` | AgentWorktreeService 自动回收宽限期（时长；默认 5 分钟；宽限期内新 worktree 不自动清扫，TASK346） |
| `AgentWorktreeService.DelayMs` | 100 | `JCC_PARAM_AGENT_WORKTREE_SERVICE_DELAY_MS` | AgentWorktreeService Delay（时长；默认 100 毫秒） |
| `BuiltInAgentToolHandlers.DefaultOutputTokenBudget` | 50000 | `JCC_PARAM_BUILT_IN_AGENT_TOOL_HANDLERS_DEFAULT_OUTPUT_TOKEN_BUDGET` | DefaultOutputTokenBudget（llm） |
| `ForkSubAgentManagerActor.WaitTimeoutMs` | 10000 | `JCC_PARAM_FORK_SUB_AGENT_MANAGER_ACTOR_WAIT_TIMEOUT_MS` | ForkSubAgentManagerActor WaitTimeout（时长；默认 10 秒） |
| `HubAgentClient.Delay1Ms` | 2000 | `JCC_PARAM_HUB_AGENT_CLIENT_DELAY1_MS` | HubAgentClient Delay（时长；默认 2 秒） |
| `HubAgentClient.Delay2Ms` | 3000 | `JCC_PARAM_HUB_AGENT_CLIENT_DELAY2_MS` | HubAgentClient Delay（时长；默认 3 秒） |
| `HubAgentClient.Delay3Ms` | 2000 | `JCC_PARAM_HUB_AGENT_CLIENT_DELAY3_MS` | HubAgentClient Delay（时长；默认 2 秒） |
| `HubAgentClient.DelayMs` | 3000 | `JCC_PARAM_HUB_AGENT_CLIENT_DELAY_MS` | HubAgentClient Delay（时长；默认 3 秒） |
| `HubAgentClient.HeartbeatIntervalMs` | 30000 | `JCC_PARAM_HUB_AGENT_CLIENT_HEARTBEAT_INTERVAL_MS` | HeartbeatIntervalMs（llm） |
| `HubAgentClient.MaxSseFailures` | 3 | `JCC_PARAM_HUB_AGENT_CLIENT_MAX_SSE_FAILURES` | MaxSseFailures（llm） |
| `HubAgentClient.TimeoutMs` | 5000 | `JCC_PARAM_HUB_AGENT_CLIENT_TIMEOUT_MS` | HubAgentClient Timeout（时长；默认 5 秒） |
| `HubQueryService.MinStreamIdleTimeoutMs` | 1000 | `JCC_PARAM_HUB_QUERY_SERVICE_MIN_STREAM_IDLE_TIMEOUT_MS` | Hub 流式空闲超时下限（毫秒） |
| `MailboxActor.AcquireTimeout1Ms` | 30000 | `JCC_PARAM_MAILBOX_ACTOR_ACQUIRE_TIMEOUT1_MS` | MailboxActor AcquireTimeout（时长；默认 30 秒） |
| `MailboxActor.AcquireTimeoutMs` | 30000 | `JCC_PARAM_MAILBOX_ACTOR_ACQUIRE_TIMEOUT_MS` | MailboxActor AcquireTimeout（时长；默认 30 秒） |
| `MailboxPoller.DurationMs` | 500 | `JCC_PARAM_MAILBOX_POLLER_DURATION_MS` | MailboxPoller Duration（时长；默认 500 毫秒） |
| `ManagedCustomHeaders.TimeoutMs` | 10000 | `JCC_PARAM_MANAGED_CUSTOM_HEADERS_TIMEOUT_MS` | 企业托管 customHeadersHelper 子进程超时（毫秒；默认 10 秒，超时失败降级为不注入额外请求头） |
| `MeetingConfigValidator.DefaultBudgetUsd` | 200 | `JCC_PARAM_MEETING_CONFIG_VALIDATOR_DEFAULT_BUDGET_USD` | 会议总池默认预算（USD）— 与 MeetingBudget.TotalUsd 缺省一致。 |
| `MeetingConfigValidator.DefaultWaterline` | 3 | `JCC_PARAM_MEETING_CONFIG_VALIDATOR_DEFAULT_WATERLINE` | 轮盘水位线默认阈值 — 与 RoundRobinScheduler.DefaultWaterlineThreshold 一致。 |
| `MeetingTurnRunner.CharsPerToken` | 2 | `JCC_PARAM_MEETING_TURN_RUNNER_CHARS_PER_TOKEN` | 字符 → token 的保守折算（中文约 1.5-2 字符/token，取 2 使估值偏高更安全）。 |
| `MeetingTurnRunner.ContextMessageLimit` | 10 | `JCC_PARAM_MEETING_TURN_RUNNER_CONTEXT_MESSAGE_LIMIT` | 提示词里携带的历史发言条数上限。 |
| `MeetingTurnRunner.DefaultCompletionCostPer1K` | 0.03 | `JCC_PARAM_MEETING_TURN_RUNNER_DEFAULT_COMPLETION_COST_PER1_K` | 默认输出单价（USD / 1K token），沿用 ModelPricingTable 默认值。 |
| `MeetingTurnRunner.DefaultOptimisticOutputTokens` | 800 | `JCC_PARAM_MEETING_TURN_RUNNER_DEFAULT_OPTIMISTIC_OUTPUT_TOKENS` | 发言前对输出的乐观 token 估值（预占用）。 |
| `MeetingTurnRunner.DefaultPromptCostPer1K` | 0.01 | `JCC_PARAM_MEETING_TURN_RUNNER_DEFAULT_PROMPT_COST_PER1_K` | 默认输入单价（USD / 1K token），沿用 ModelPricingTable 默认值。 |
| `OpenAIQueryService.MinStreamIdleTimeoutMs` | 1000 | `JCC_PARAM_OPEN_AI_QUERY_SERVICE_MIN_STREAM_IDLE_TIMEOUT_MS` | OpenAI 流式空闲超时下限（毫秒） |
| `PipeQueryService.MinStreamIdleTimeoutMs` | 1000 | `JCC_PARAM_PIPE_QUERY_SERVICE_MIN_STREAM_IDLE_TIMEOUT_MS` | Pipe 流式空闲超时下限（毫秒） |
| `PlanApprovalMessageRouter.WaitTimeoutMs` | 10000 | `JCC_PARAM_PLAN_APPROVAL_MESSAGE_ROUTER_WAIT_TIMEOUT_MS` | PlanApprovalMessageRouter WaitTimeout（时长；默认 10 秒） |
| `PromptBudgetEstimator.CharsPerToken` | 3.5 | `JCC_PARAM_PROMPT_BUDGET_ESTIMATOR_CHARS_PER_TOKEN` | 每个字符对应的 token 数的倒数（保守估算） |
| `QueryServiceBase.TimeoutMs` | 300000 | `JCC_PARAM_QUERY_SERVICE_BASE_TIMEOUT_MS` | QueryServiceBase Timeout（时长；默认 5 分钟） |
| `ReasoningOptions.DagSummarizationThreshold` | 30 | `JCC_PARAM_REASONING_OPTIONS_DAG_SUMMARIZATION_THRESHOLD` | 推理引擎 DAG 摘要触发节点数阈值 |
| `ReasoningOptions.DefaultLlmMaxTokens` | 2000 | `JCC_PARAM_REASONING_OPTIONS_DEFAULT_LLM_MAX_TOKENS` | 推理引擎默认 LLM 响应最大 Token 数 |
| `ReasoningOptions.MaxDepth` | 10 | `JCC_PARAM_REASONING_OPTIONS_MAX_DEPTH` | 推理引擎 DAG 最大深度 |
| `ReasoningOptions.MaxEvidencePerClaim` | 20 | `JCC_PARAM_REASONING_OPTIONS_MAX_EVIDENCE_PER_CLAIM` | 推理引擎单个假定最大证据数 |
| `ReasoningOptions.MaxNodes` | 100 | `JCC_PARAM_REASONING_OPTIONS_MAX_NODES` | 推理引擎 DAG 最大节点数 |
| `ReasoningOptions.MaxPromptTokens` | 4000 | `JCC_PARAM_REASONING_OPTIONS_MAX_PROMPT_TOKENS` | 推理引擎提示词最大 Token 数 |
| `ReasoningOptions.MaxTokens` | 10000 | `JCC_PARAM_REASONING_OPTIONS_MAX_TOKENS` | 推理引擎 Token 预算上限 |
| `ReasoningOptions.RoundOverheadTokens` | 100 | `JCC_PARAM_REASONING_OPTIONS_ROUND_OVERHEAD_TOKENS` | 推理引擎每轮固定 Token 开销估算 |
| `ServiceRegistration.BaseDelayMs` | 1000 | `JCC_PARAM_SERVICE_REGISTRATION_BASE_DELAY_MS` | ServiceRegistration BaseDelay（时长；默认 1 秒） |
| `ServiceRegistration.MaxDelayMs` | 30000 | `JCC_PARAM_SERVICE_REGISTRATION_MAX_DELAY_MS` | ServiceRegistration MaxDelay（时长；默认 30 秒） |
| `ServiceRegistration.OperationTimeoutMs` | 30000 | `JCC_PARAM_SERVICE_REGISTRATION_OPERATION_TIMEOUT_MS` | ServiceRegistration OperationTimeout（时长；默认 30 秒） |
| `SubAgentIdleDetector.Duration1Ms` | 5000 | `JCC_PARAM_SUB_AGENT_IDLE_DETECTOR_DURATION1_MS` | SubAgentIdleDetector Duration（时长；默认 5 秒） |
| `SubAgentIdleDetector.DurationMs` | 30000 | `JCC_PARAM_SUB_AGENT_IDLE_DETECTOR_DURATION_MS` | SubAgentIdleDetector Duration（时长；默认 30 秒） |
| `SubAgentLivenessScanner.DisposeTimeoutMs` | 5000 | `JCC_PARAM_SUB_AGENT_LIVENESS_SCANNER_DISPOSE_TIMEOUT_MS` | SubAgentLivenessScanner DisposeTimeout（时长；默认 5 秒） |
| `SubAgentOutputEnvelope.MaxSummaryChars` | 100 | `JCC_PARAM_SUB_AGENT_OUTPUT_ENVELOPE_MAX_SUMMARY_CHARS` | 子智能体输出概要最大字符数 |
| `SubAgentOutputTruncator.CharsPerToken` | 4 | `JCC_PARAM_SUB_AGENT_OUTPUT_TRUNCATOR_CHARS_PER_TOKEN` | CharsPerToken（llm） |
| `SwarmFormation.CommandChannelCapacity` | 64 | `JCC_PARAM_SWARM_FORMATION_COMMAND_CHANNEL_CAPACITY` | 蜂群命令邮箱容量（DSG080） |
| `SwarmFormation.DeleteGraceMs` | 30000 | `JCC_PARAM_SWARM_FORMATION_DELETE_GRACE_MS` | 蜂群删除宽限毫秒（标记 Deleting 后后台取消与回收 worktree，超时仍归档，DSG080） |
| `SwarmFormation.MaxActiveSwarms` | 8 | `JCC_PARAM_SWARM_FORMATION_MAX_ACTIVE_SWARMS` | 蜂群最大活跃群数（与 PermitPool 取小值为准，DSG080） |
| `SwarmFormation.MaxBeesPerSwarm` | 6 | `JCC_PARAM_SWARM_FORMATION_MAX_BEES_PER_SWARM` | 单蜂群最大蜜蜂节点数（DAG 校验上限，DSG080） |
| `SwarmFormation.MaxDeferredRatio` | 0.5 | `JCC_PARAM_SWARM_FORMATION_MAX_DEFERRED_RATIO` | 蜂群回抛比例阈值（deferred_items / acceptance_items，超阈值收口 Unmet，DSG080） |
| `SwarmFormation.RegexTimeoutMs` | 200 | `JCC_PARAM_SWARM_FORMATION_REGEX_TIMEOUT_MS` | 蜂群路径边界 glob 匹配正则超时毫秒（DSG080） |
| `SwarmFormation.SnapshotKeepRounds` | 4 | `JCC_PARAM_SWARM_FORMATION_SNAPSHOT_KEEP_ROUNDS` | 蜜蜂快照保留轮数（只裁快照体积，不终止执行，DSG080） |
| `SwarmFormation.WaitPollMs` | 100 | `JCC_PARAM_SWARM_FORMATION_WAIT_POLL_MS` | 蜂群 swarm_wait 有界等待轮询间隔毫秒（DSG080） |
| `SwarmPermissionMessageRouter.WaitTimeoutMs` | 10000 | `JCC_PARAM_SWARM_PERMISSION_MESSAGE_ROUTER_WAIT_TIMEOUT_MS` | SwarmPermissionMessageRouter WaitTimeout（时长；默认 10 秒） |
| `TeamManager.AdvanceContextLimit` | 10 | `JCC_PARAM_TEAM_MANAGER_ADVANCE_CONTEXT_LIMIT` | 上下文消息条数上限（避免全量注入）。 |
| `TeamManager.RevokeTimeLimitMs` | 120000 | `JCC_PARAM_TEAM_MANAGER_REVOKE_TIME_LIMIT_MS` | TeamManager RevokeTimeLimit（时长；默认 2 分钟） |
| `TeammateReconnectService.InitialBackoffMs` | 2000 | `JCC_PARAM_TEAMMATE_RECONNECT_SERVICE_INITIAL_BACKOFF_MS` | InitialBackoffMs（llm） |
| `TeammateReconnectService.MaxBackoffMs` | 300000 | `JCC_PARAM_TEAMMATE_RECONNECT_SERVICE_MAX_BACKOFF_MS` | MaxBackoffMs（llm） |
| `TeammateReconnectService.MaxReconnectAttempts` | 5 | `JCC_PARAM_TEAMMATE_RECONNECT_SERVICE_MAX_RECONNECT_ATTEMPTS` | MaxReconnectAttempts（llm） |
| `TmuxPaneBackend.Delay1Ms` | 200 | `JCC_PARAM_TMUX_PANE_BACKEND_DELAY1_MS` | TmuxPaneBackend Delay（时长；默认 200 毫秒） |
| `TmuxPaneBackend.Delay2Ms` | 200 | `JCC_PARAM_TMUX_PANE_BACKEND_DELAY2_MS` | TmuxPaneBackend Delay（时长；默认 200 毫秒） |
| `TmuxPaneBackend.Delay3Ms` | 200 | `JCC_PARAM_TMUX_PANE_BACKEND_DELAY3_MS` | TmuxPaneBackend Delay（时长；默认 200 毫秒） |
| `TmuxPaneBackend.DelayMs` | 200 | `JCC_PARAM_TMUX_PANE_BACKEND_DELAY_MS` | TmuxPaneBackend Delay（时长；默认 200 毫秒） |

### mcp（55）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `BugKeywordAnalyzer.CooldownMs` | 600000 | `JCC_PARAM_BUG_KEYWORD_ANALYZER_COOLDOWN_MS` | BugKeywordAnalyzer Cooldown（时长；默认 10 分钟） |
| `BugKeywordAnalyzer.DurationMs` | 50 | `JCC_PARAM_BUG_KEYWORD_ANALYZER_DURATION_MS` | BugKeywordAnalyzer Duration（时长；默认 50 毫秒） |
| `CodeIndexToolHandlers.AgeThresholdMs` | 3600000 | `JCC_PARAM_CODE_INDEX_TOOL_HANDLERS_AGE_THRESHOLD_MS` | CodeIndexToolHandlers AgeThreshold（时长；默认 1 小时） |
| `CodeIndexToolHandlers.EdgeLimit` | 2 | `JCC_PARAM_CODE_INDEX_TOOL_HANDLERS_EDGE_LIMIT` | explore 图扩展处理的每条 FQN 边数上限 |
| `CodeIndexToolHandlers.FqnLimit` | 5 | `JCC_PARAM_CODE_INDEX_TOOL_HANDLERS_FQN_LIMIT` | explore 图扩展处理的 FQN 数量上限 |
| `CronToolHandlers.MaxTasks` | 50 | `JCC_PARAM_CRON_TOOL_HANDLERS_MAX_TASKS` | 定时任务数量上限 |
| `DeadCodeHintAnalyzer.CooldownMs` | 600000 | `JCC_PARAM_DEAD_CODE_HINT_ANALYZER_COOLDOWN_MS` | DeadCodeHintAnalyzer Cooldown（时长；默认 10 分钟） |
| `DeadCodeHintAnalyzer.DurationMs` | 50 | `JCC_PARAM_DEAD_CODE_HINT_ANALYZER_DURATION_MS` | DeadCodeHintAnalyzer Duration（时长；默认 50 毫秒） |
| `GraphToolHandlers.AgeThresholdMs` | 3600000 | `JCC_PARAM_GRAPH_TOOL_HANDLERS_AGE_THRESHOLD_MS` | GraphToolHandlers AgeThreshold（时长；默认 1 小时） |
| `HttpTransport.PostTimeoutMs` | 60000 | `JCC_PARAM_HTTP_TRANSPORT_POST_TIMEOUT_MS` | PostTimeoutMs（mcp） |
| `LspToolHandlers.BatchSize` | 50 | `JCC_PARAM_LSP_TOOL_HANDLERS_BATCH_SIZE` | LSP 批量请求每批路径数 |
| `LspToolHandlers.MaxCompletionSuggestions` | 20 | `JCC_PARAM_LSP_TOOL_HANDLERS_MAX_COMPLETION_SUGGESTIONS` | LSP 补全建议展示条数上限 |
| `LspToolHandlers.MaxDocumentationChars` | 100 | `JCC_PARAM_LSP_TOOL_HANDLERS_MAX_DOCUMENTATION_CHARS` | LSP 补全文档展示最大字符数 |
| `LspToolHandlers.MaxWorkspaceSymbols` | 30 | `JCC_PARAM_LSP_TOOL_HANDLERS_MAX_WORKSPACE_SYMBOLS` | LSP 工作区符号展示条数上限 |
| `McpHeadersHelper.TimeoutMs` | 10000 | `JCC_PARAM_MCP_HEADERS_HELPER_TIMEOUT_MS` | McpHeadersHelper Timeout（时长；默认 10 秒） |
| `McpHttpServer.DelayMs` | 100 | `JCC_PARAM_MCP_HTTP_SERVER_DELAY_MS` | McpHttpServer Delay（时长；默认 100 毫秒） |
| `McpInitPlugin.LinkedTimeoutMs` | 15000 | `JCC_PARAM_MCP_INIT_PLUGIN_LINKED_TIMEOUT_MS` | McpInitPlugin LinkedTimeout（时长；默认 15 秒） |
| `McpOAuthOptions.AuthorizationTimeoutMs` | 300000 | `JCC_PARAM_MCP_OAUTH_OPTIONS_AUTHORIZATION_TIMEOUT_MS` | McpOAuthOptions AuthorizationTimeout（时长；默认 5 分钟） |
| `McpServer.DelayMs` | 100 | `JCC_PARAM_MCP_SERVER_DELAY_MS` | McpServer Delay（时长；默认 100 毫秒） |
| `McpStdioClient.WaitTimeout1Ms` | 5000 | `JCC_PARAM_MCP_STDIO_CLIENT_WAIT_TIMEOUT1_MS` | McpStdioClient WaitTimeout（时长；默认 5 秒） |
| `McpStdioClient.WaitTimeoutMs` | 5000 | `JCC_PARAM_MCP_STDIO_CLIENT_WAIT_TIMEOUT_MS` | McpStdioClient WaitTimeout（时长；默认 5 秒） |
| `McpTaskFollow.DefaultPollIntervalMs` | 1000 | `JCC_PARAM_MCP_TASK_FOLLOW_DEFAULT_POLL_INTERVAL_MS` | MCP 长时任务缺省轮询间隔（时长；默认 1 秒；任务自带 pollInterval 时以任务为准） |
| `McpTaskFollow.MaxWaitMs` | 600000 | `JCC_PARAM_MCP_TASK_FOLLOW_MAX_WAIT_MS` | MCP 长时任务最长等待（时长；默认 10 分钟；超时返回错误结果） |
| `McpUnicodeSanitizer.MaxIterations` | 10 | `JCC_PARAM_MCP_UNICODE_SANITIZER_MAX_ITERATIONS` | 最大迭代轮次 — 防止恶意构造的深层嵌套 Unicode 字符串导致无限循环 |
| `McpbExtractionMiddleware.MaxFileSizeBytes` | 536870912 | `JCC_PARAM_MCPB_EXTRACTION_MIDDLEWARE_MAX_FILE_SIZE_BYTES` | MaxFileSizeBytes（mcp） |
| `McpbExtractionMiddleware.MaxTotalSizeBytes` | 1073741824 | `JCC_PARAM_MCPB_EXTRACTION_MIDDLEWARE_MAX_TOTAL_SIZE_BYTES` | MaxTotalSizeBytes（mcp） |
| `MultiFieldAnalyzer.CooldownMs` | 600000 | `JCC_PARAM_MULTI_FIELD_ANALYZER_COOLDOWN_MS` | MultiFieldAnalyzer Cooldown（时长；默认 10 分钟） |
| `MultiFieldAnalyzer.DurationMs` | 50 | `JCC_PARAM_MULTI_FIELD_ANALYZER_DURATION_MS` | MultiFieldAnalyzer Duration（时长；默认 50 毫秒） |
| `MultiFieldAnalyzer.FieldThreshold` | 7 | `JCC_PARAM_MULTI_FIELD_ANALYZER_FIELD_THRESHOLD` | 多字段分析器判定字段过多的阈值 |
| `NameNormalizer.DefaultMaxNameLength` | 64 | `JCC_PARAM_NAME_NORMALIZER_DEFAULT_MAX_NAME_LENGTH` | MCP 名称规范化默认最大长度 |
| `RemoteClientManager.InitialBackoffMs` | 2000 | `JCC_PARAM_REMOTE_CLIENT_MANAGER_INITIAL_BACKOFF_MS` | InitialBackoffMs（mcp） |
| `RemoteClientManager.MaxBackoffMs` | 300000 | `JCC_PARAM_REMOTE_CLIENT_MANAGER_MAX_BACKOFF_MS` | MaxBackoffMs（mcp） |
| `RemoteClientManager.MaxReconnectAttempts` | 5 | `JCC_PARAM_REMOTE_CLIENT_MANAGER_MAX_RECONNECT_ATTEMPTS` | 远程 MCP 客户端重连最大尝试次数 |
| `RemoteClientManager.WaitTimeoutMs` | 30000 | `JCC_PARAM_REMOTE_CLIENT_MANAGER_WAIT_TIMEOUT_MS` | RemoteClientManager WaitTimeout（时长；默认 30 秒） |
| `SemanticSearchReranker.CallRelationBonus` | 0.05 | `JCC_PARAM_SEMANTIC_SEARCH_RERANKER_CALL_RELATION_BONUS` | 结果间存在调用关系的图谱加权加分 |
| `SemanticSearchReranker.SameFileBonus` | 0.03 | `JCC_PARAM_SEMANTIC_SEARCH_RERANKER_SAME_FILE_BONUS` | 结果位于同一文件的图谱加权加分 |
| `SemanticSearchReranker.SameNamespaceBonus` | 0.02 | `JCC_PARAM_SEMANTIC_SEARCH_RERANKER_SAME_NAMESPACE_BONUS` | 结果位于同一命名空间的图谱加权加分 |
| `SleepToolHandlers.MaxDurationSeconds` | 1800 | `JCC_PARAM_SLEEP_TOOL_HANDLERS_MAX_DURATION_SECONDS` | sleep 工具 duration_seconds 上限（秒） |
| `SleepToolHandlers.MaxWaitSeconds` | 1800 | `JCC_PARAM_SLEEP_TOOL_HANDLERS_MAX_WAIT_SECONDS` | wait 工具最长等待上限（秒） |
| `StdioTransport.DelayMs` | 100 | `JCC_PARAM_STDIO_TRANSPORT_DELAY_MS` | StdioTransport Delay（时长；默认 100 毫秒） |
| `SympathyAnalyzer.CooldownMs` | 1800000 | `JCC_PARAM_SYMPATHY_ANALYZER_COOLDOWN_MS` | SympathyAnalyzer Cooldown（时长；默认 30 分钟） |
| `SympathyAnalyzer.DurationMs` | 50 | `JCC_PARAM_SYMPATHY_ANALYZER_DURATION_MS` | SympathyAnalyzer Duration（时长；默认 50 毫秒） |
| `ToolExecutionSupervisor.MaxScanChars` | 65536 | `JCC_PARAM_TOOL_EXECUTION_SUPERVISOR_MAX_SCAN_CHARS` | 单次扫描的最大字符数 — 大文件读取/命令输出只扫前 64K，避免事后监督拖慢工具完成。 |
| `ToolHealthMonitor.DurationMs` | 3600000 | `JCC_PARAM_TOOL_HEALTH_MONITOR_DURATION_MS` | ToolHealthMonitor Duration（时长；默认 1 小时） |
| `ToolHealthMonitor.Interval1Ms` | 3600000 | `JCC_PARAM_TOOL_HEALTH_MONITOR_INTERVAL1_MS` | ToolHealthMonitor Interval（时长；默认 1 小时） |
| `ToolHealthMonitor.IntervalMs` | 3600000 | `JCC_PARAM_TOOL_HEALTH_MONITOR_INTERVAL_MS` | ToolHealthMonitor Interval（时长；默认 1 小时） |
| `ToolHypergraphScorer.Duration1Ms` | 3600000 | `JCC_PARAM_TOOL_HYPERGRAPH_SCORER_DURATION1_MS` | ToolHypergraphScorer Duration（时长；默认 1 小时） |
| `ToolHypergraphScorer.Duration2Ms` | 7200000 | `JCC_PARAM_TOOL_HYPERGRAPH_SCORER_DURATION2_MS` | ToolHypergraphScorer Duration（时长；默认 2 小时） |
| `ToolHypergraphScorer.Duration3Ms` | 7200000 | `JCC_PARAM_TOOL_HYPERGRAPH_SCORER_DURATION3_MS` | ToolHypergraphScorer Duration（时长；默认 2 小时） |
| `ToolHypergraphScorer.DurationMs` | 3600000 | `JCC_PARAM_TOOL_HYPERGRAPH_SCORER_DURATION_MS` | ToolHypergraphScorer Duration（时长；默认 1 小时） |
| `ToolPatrolEngine.PerToolTimeoutMs` | 30000 | `JCC_PARAM_TOOL_PATROL_ENGINE_PER_TOOL_TIMEOUT_MS` | 每工具调用超时（30s）— 超过记 [TMO]。 |
| `ToolPatrolService.DurationMs` | 3600000 | `JCC_PARAM_TOOL_PATROL_SERVICE_DURATION_MS` | ToolPatrolService Duration（时长；默认 1 小时） |
| `UrgencyAnalyzer.CooldownMs` | 300000 | `JCC_PARAM_URGENCY_ANALYZER_COOLDOWN_MS` | UrgencyAnalyzer Cooldown（时长；默认 5 分钟） |
| `UrgencyAnalyzer.DurationMs` | 50 | `JCC_PARAM_URGENCY_ANALYZER_DURATION_MS` | UrgencyAnalyzer Duration（时长；默认 50 毫秒） |
| `WebSocketTransport.LinkedTimeoutMs` | 5000 | `JCC_PARAM_WEB_SOCKET_TRANSPORT_LINKED_TIMEOUT_MS` | WebSocketTransport LinkedTimeout（时长；默认 5 秒） |

### native_gui（31）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `DshDirectoryBrowser.DefaultMaxEntries` | 1000 | `JCC_PARAM_DSH_DIRECTORY_BROWSER_DEFAULT_MAX_ENTRIES` | 目录选择单次列表条目上限 |
| `DshFileReferenceService.DefaultCacheTtlMs` | 5000 | `JCC_PARAM_DSH_FILE_REFERENCE_SERVICE_DEFAULT_CACHE_TTL_MS` | DshFileReferenceService DefaultCacheTtl（时长；默认 5 秒） |
| `DshFileReferenceService.DefaultMaxEntries` | 50000 | `JCC_PARAM_DSH_FILE_REFERENCE_SERVICE_DEFAULT_MAX_ENTRIES` | 文件引用索引条目上限 |
| `DshFileReferenceService.DefaultMaxResults` | 20 | `JCC_PARAM_DSH_FILE_REFERENCE_SERVICE_DEFAULT_MAX_RESULTS` | 文件引用补全返回条数上限 |
| `DshModelDiscoveryService.ModelLimit` | 500 | `JCC_PARAM_DSH_MODEL_DISCOVERY_SERVICE_MODEL_LIMIT` | 模型发现条目上限 |
| `DshModelDiscoveryService.RequestTimeoutMs` | 20000 | `JCC_PARAM_DSH_MODEL_DISCOVERY_SERVICE_REQUEST_TIMEOUT_MS` | DshModelDiscoveryService RequestTimeout（时长；默认 20 秒） |
| `DshSessionStore.ReferenceCandidateLimit` | 20 | `JCC_PARAM_DSH_SESSION_STORE_REFERENCE_CANDIDATE_LIMIT` | 会话引用候选条数上限 |
| `DshSmokeRunner.CancelAfter1Ms` | 15000 | `JCC_PARAM_DSH_SMOKE_RUNNER_CANCEL_AFTER1_MS` | DshSmokeRunner CancelAfter（时长；默认 15 秒） |
| `DshSmokeRunner.CancelAfterMs` | 60000 | `JCC_PARAM_DSH_SMOKE_RUNNER_CANCEL_AFTER_MS` | DshSmokeRunner CancelAfter（时长；默认 1 分钟） |
| `DshTerminalService.MaxCols` | 500 | `JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_COLS` | 嵌入式终端最大列数 |
| `DshTerminalService.MaxInputBytes` | 65536 | `JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_INPUT_BYTES` | 嵌入式终端单次输入最大字节数 |
| `DshTerminalService.MaxReplayChars` | 200000 | `JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_REPLAY_CHARS` | 嵌入式终端回放输出最大字符数 |
| `DshTerminalService.MaxRows` | 200 | `JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_ROWS` | 嵌入式终端最大行数 |
| `DshTerminalService.MaxTerminals` | 8 | `JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_TERMINALS` | 嵌入式终端会话最大终端数 |
| `DshTerminalService.Scrollback` | 5000 | `JCC_PARAM_DSH_TERMINAL_SERVICE_SCROLLBACK` | 嵌入式终端回滚缓冲区行数 |
| `DshWebHost.JobPollIntervalMs` | 500 | `JCC_PARAM_DSH_WEB_HOST_JOB_POLL_INTERVAL_MS` | DshWebHost JobPollInterval（时长；默认 500 毫秒） |
| `GuiAppResources.DurationMs` | 160 | `JCC_PARAM_GUI_APP_RESOURCES_DURATION_MS` | GuiAppResources Duration（时长；默认 160 毫秒） |
| `NativeGui.AvaloniaInteractiveService.BackgroundNotificationPollMs` | 100 | `JCC_PARAM_NATIVE_GUI_AVALONIA_INTERACTIVE_SERVICE_BACKGROUND_NOTIFICATION_POLL_MS` | 后台通知轮询间隔（毫秒）— 问答卡片挂起期间检测待处理通知。 |
| `NativeGui.DshMessageFeedbackStore.MaxNoteBytes` | 4096 | `JCC_PARAM_NATIVE_GUI_DSH_MESSAGE_FEEDBACK_STORE_MAX_NOTE_BYTES` | 消息反馈备注 UTF-8 字节上限（DSH note-too-large 阈值）。 |
| `NativeGui.DshSessionStore.DefaultPageSize` | 100 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_DEFAULT_PAGE_SIZE` | 会话列表默认分页大小。 |
| `NativeGui.DshSessionStore.MaxSessions` | 200 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_MAX_SESSIONS` | 一次投影/列表返回的最大会话条数（前端空 cursor 即从头拉取）。 |
| `NativeGui.DshSessionStore.ReferenceScanLimit` | 50 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_REFERENCE_SCAN_LIMIT` | @ 补全扫描的会话上限（按更新时间取最近会话，控制逐条读标题/元信息的 I/O）。 |
| `NativeGui.DshSessionStore.SearchResultLimit` | 20 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_SEARCH_RESULT_LIMIT` | 会话搜索命中上限（DSH session/search 固定 20）。 |
| `NativeGui.DshSessionStore.SnippetLimit` | 240 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_SNIPPET_LIMIT` | 会话搜索片段截断长度。 |
| `NativeGui.DshSessionStore.SnippetPadding` | 80 | `JCC_PARAM_NATIVE_GUI_DSH_SESSION_STORE_SNIPPET_PADDING` | 搜索命中点前保留的上下文字符数。 |
| `NativeGui.DshTurnChangeCollector.BinaryProbeBytes` | 8192 | `JCC_PARAM_NATIVE_GUI_DSH_TURN_CHANGE_COLLECTOR_BINARY_PROBE_BYTES` | 二进制探测窗口字节数（出现 NUL 即视为二进制）。 |
| `NativeGui.DshTurnChangeCollector.OversizedBytes` | 1048576 | `JCC_PARAM_NATIVE_GUI_DSH_TURN_CHANGE_COLLECTOR_OVERSIZED_BYTES` | 超过该大小的文件只报 oversized，不做逐行对比（前端显示\\"过大\\"）。 |
| `NativeGui.DshUserQuestionBroker.BackgroundPollIntervalMs` | 100 | `JCC_PARAM_NATIVE_GUI_DSH_USER_QUESTION_BROKER_BACKGROUND_POLL_INTERVAL_MS` | 后台通知轮询间隔（毫秒）— 与 AvaloniaInteractiveService 的帧拍一致。 |
| `NativeGui.ShakeAnimationHelper.StepMs` | 50 | `JCC_PARAM_NATIVE_GUI_SHAKE_ANIMATION_HELPER_STEP_MS` | 抖动动画每步间隔（毫秒）。 |
| `PermissionPromptBroker.DurationMs` | 300000 | `JCC_PARAM_PERMISSION_PROMPT_BROKER_DURATION_MS` | PermissionPromptBroker Duration（时长；默认 5 分钟） |
| `WebUiWindow.DelayMs` | 5000 | `JCC_PARAM_WEB_UI_WINDOW_DELAY_MS` | WebUiWindow Delay（时长；默认 5 秒） |

### perception（17）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `CSharpSymbolExtractor.ParseTimeoutMs` | 30000 | `JCC_PARAM_CSHARP_SYMBOL_EXTRACTOR_PARSE_TIMEOUT_MS` | CSharpSymbolExtractor ParseTimeout（时长；默认 30 秒） |
| `CodeIndexer.MmapThresholdBytes` | 1048576 | `JCC_PARAM_CODE_INDEXER_MMAP_THRESHOLD_BYTES` | 大文件使用 mmap 零拷贝读取的阈值（字节） |
| `EmbeddingIndex.MaxParentLines` | 2000 | `JCC_PARAM_EMBEDDING_INDEX_MAX_PARENT_LINES` | 嵌入索引父级上下文的最大行数 |
| `EmbeddingModelDownloader.CancelAfterMs` | 3000 | `JCC_PARAM_EMBEDDING_MODEL_DOWNLOADER_CANCEL_AFTER_MS` | EmbeddingModelDownloader CancelAfter（时长；默认 3 秒） |
| `FileWatcherIntegration.DurationMs` | 500 | `JCC_PARAM_FILE_WATCHER_INTEGRATION_DURATION_MS` | FileWatcherIntegration Duration（时长；默认 500 毫秒） |
| `LspClient.WaitTimeoutMs` | 10000 | `JCC_PARAM_LSP_CLIENT_WAIT_TIMEOUT_MS` | LspClient WaitTimeout（时长；默认 10 秒） |
| `LspDiagnosticRegistry.MaxDeliveredFiles` | 500 | `JCC_PARAM_LSP_DIAGNOSTIC_REGISTRY_MAX_DELIVERED_FILES` | MaxDeliveredFiles（perception） |
| `LspDiagnosticRegistry.MaxDiagnosticsPerFile` | 10 | `JCC_PARAM_LSP_DIAGNOSTIC_REGISTRY_MAX_DIAGNOSTICS_PER_FILE` | LSP 诊断登记每文件最多保留条数 |
| `LspDiagnosticRegistry.MaxTotalDiagnostics` | 30 | `JCC_PARAM_LSP_DIAGNOSTIC_REGISTRY_MAX_TOTAL_DIAGNOSTICS` | MaxTotalDiagnostics（perception） |
| `LspIntegration.WaitTimeoutMs` | 10000 | `JCC_PARAM_LSP_INTEGRATION_WAIT_TIMEOUT_MS` | LspIntegration WaitTimeout（时长；默认 10 秒） |
| `LspManager.MaxLspFileSizeBytes` | 10000000 | `JCC_PARAM_LSP_MANAGER_MAX_LSP_FILE_SIZE_BYTES` | MaxLspFileSizeBytes（perception） |
| `LspServerInstance.DefaultMaxRestarts` | 3 | `JCC_PARAM_LSP_SERVER_INSTANCE_DEFAULT_MAX_RESTARTS` | DefaultMaxRestarts（perception） |
| `LspServerInstance.MaxRetriesForTransientErrors` | 3 | `JCC_PARAM_LSP_SERVER_INSTANCE_MAX_RETRIES_FOR_TRANSIENT_ERRORS` | MaxRetriesForTransientErrors（perception） |
| `LspServerInstance.RetryBaseDelayMs` | 500 | `JCC_PARAM_LSP_SERVER_INSTANCE_RETRY_BASE_DELAY_MS` | RetryBaseDelayMs（perception） |
| `LspService.MaxLspFileSizeBytes` | 10000000 | `JCC_PARAM_LSP_SERVICE_MAX_LSP_FILE_SIZE_BYTES` | MaxLspFileSizeBytes（perception） |
| `QuadtreeRenderer.BaseStrokeWidth` | 2.0 | `JCC_PARAM_QUADTREE_RENDERER_BASE_STROKE_WIDTH` | 四叉树渲染基础线宽 |
| `TemporalMetaphorToolHandlers.MaxFrames` | 10 | `JCC_PARAM_TEMPORAL_METAPHOR_TOOL_HANDLERS_MAX_FRAMES` | MaxFrames（perception） |

### plugins（9）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `PluginContext.DurationMs` | 2000 | `JCC_PARAM_PLUGIN_CONTEXT_DURATION_MS` | PluginContext Duration（时长；默认 2 秒） |
| `PluginManager.DelayMs` | 100 | `JCC_PARAM_PLUGIN_MANAGER_DELAY_MS` | PluginManager Delay（时长；默认 100 毫秒） |
| `PluginManager.DurationMs` | 5000 | `JCC_PARAM_PLUGIN_MANAGER_DURATION_MS` | PluginManager Duration（时长；默认 5 秒） |
| `PluginUnloadOptions.CooperativeTimeout1Ms` | 1000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_COOPERATIVE_TIMEOUT1_MS` | PluginUnloadOptions CooperativeTimeout（时长；默认 1 秒） |
| `PluginUnloadOptions.CooperativeTimeout2Ms` | 10000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_COOPERATIVE_TIMEOUT2_MS` | PluginUnloadOptions CooperativeTimeout（时长；默认 10 秒） |
| `PluginUnloadOptions.CooperativeTimeoutMs` | 5000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_COOPERATIVE_TIMEOUT_MS` | PluginUnloadOptions CooperativeTimeout（时长；默认 5 秒） |
| `PluginUnloadOptions.WithTimeout1Ms` | 10000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_WITH_TIMEOUT1_MS` | PluginUnloadOptions WithTimeout（时长；默认 10 秒） |
| `PluginUnloadOptions.WithTimeoutMs` | 1000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_WITH_TIMEOUT_MS` | PluginUnloadOptions WithTimeout（时长；默认 1 秒） |
| `PluginUnloadOptions._cooperativeTimeout3Ms` | 5000 | `JCC_PARAM_PLUGIN_UNLOAD_OPTIONS_COOPERATIVE_TIMEOUT3_MS` | PluginUnloadOptions _cooperativeTimeout（时长；默认 5 秒） |

### services（94）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `AgentHubServer.FirstModelFetchBudgetMs` | 5000 | `JCC_PARAM_AGENT_HUB_SERVER_FIRST_MODEL_FETCH_BUDGET_MS` | AgentHubServer FirstModelFetchBudget（时长；默认 5 秒） |
| `AgentHubServer.Timeout1Ms` | 2000 | `JCC_PARAM_AGENT_HUB_SERVER_TIMEOUT1_MS` | AgentHubServer Timeout（时长；默认 2 秒） |
| `AgentHubServer.Timeout2Ms` | 300000 | `JCC_PARAM_AGENT_HUB_SERVER_TIMEOUT2_MS` | AgentHubServer Timeout（时长；默认 5 分钟） |
| `AgentHubServer.TimeoutMs` | 10000 | `JCC_PARAM_AGENT_HUB_SERVER_TIMEOUT_MS` | AgentHubServer Timeout（时长；默认 10 秒） |
| `AgentRegistry._heartbeatTimeoutMs` | 90000 | `JCC_PARAM_AGENT_REGISTRY_HEARTBEAT_TIMEOUT_MS` | AgentRegistry _heartbeatTimeout（时长；默认 90 秒） |
| `AgentRegistry._scanIntervalMs` | 60000 | `JCC_PARAM_AGENT_REGISTRY_SCAN_INTERVAL_MS` | AgentRegistry _scanInterval（时长；默认 1 分钟） |
| `AutoDreamConfig.MinHours` | 24 | `JCC_PARAM_AUTO_DREAM_CONFIG_MIN_HOURS` | 自动做梦最小间隔小时数 |
| `AutoDreamConfig.MinSessions` | 5 | `JCC_PARAM_AUTO_DREAM_CONFIG_MIN_SESSIONS` | 自动做梦最小会话数量 |
| `AutoDreamConfig.SessionScanIntervalMs` | 600000 | `JCC_PARAM_AUTO_DREAM_CONFIG_SESSION_SCAN_INTERVAL_MS` | 自动做梦会话扫描间隔（毫秒） |
| `BridgeApiOptions.DefaultMaxRetries` | 3 | `JCC_PARAM_BRIDGE_API_OPTIONS_DEFAULT_MAX_RETRIES` | 默认重试次数 |
| `BridgeApiOptions.DefaultOAuthRetryTimeoutMs` | 30000 | `JCC_PARAM_BRIDGE_API_OPTIONS_DEFAULT_OAUTH_RETRY_TIMEOUT_MS` | 默认 OAuth 重试超时（毫秒） |
| `BridgeApiOptions.DefaultRetryBaseDelayMs` | 1000 | `JCC_PARAM_BRIDGE_API_OPTIONS_DEFAULT_RETRY_BASE_DELAY_MS` | 默认重试基础延迟（毫秒） |
| `BridgeApiOptions.DefaultTimeoutSeconds` | 30 | `JCC_PARAM_BRIDGE_API_OPTIONS_DEFAULT_TIMEOUT_SECONDS` | 默认 API 超时（秒） |
| `BridgeBackoffStrategy.DurationMs` | 86400000 | `JCC_PARAM_BRIDGE_BACKOFF_STRATEGY_DURATION_MS` | BridgeBackoffStrategy Duration（时长；默认 1 天） |
| `BridgeClientOptions.DefaultErrorRetryDelayMs` | 1000 | `JCC_PARAM_BRIDGE_CLIENT_OPTIONS_DEFAULT_ERROR_RETRY_DELAY_MS` | 默认错误重试延迟（毫秒） |
| `BridgeClientOptions.DefaultHeartbeatIntervalMs` | 30000 | `JCC_PARAM_BRIDGE_CLIENT_OPTIONS_DEFAULT_HEARTBEAT_INTERVAL_MS` | 默认心跳间隔（毫秒） |
| `BridgeClientOptions.DefaultMessageDeduplicationCapacity` | 1000 | `JCC_PARAM_BRIDGE_CLIENT_OPTIONS_DEFAULT_MESSAGE_DEDUPLICATION_CAPACITY` | 默认消息去重容量 |
| `BridgeClientOptions.DefaultPollingIntervalMs` | 100 | `JCC_PARAM_BRIDGE_CLIENT_OPTIONS_DEFAULT_POLLING_INTERVAL_MS` | 默认轮询间隔（毫秒） |
| `BridgeClientOptions.DefaultRequestTimeoutSeconds` | 30 | `JCC_PARAM_BRIDGE_CLIENT_OPTIONS_DEFAULT_REQUEST_TIMEOUT_SECONDS` | 默认请求超时（秒） |
| `BridgeInit.TitleMaxLen` | 50 | `JCC_PARAM_BRIDGE_INIT_TITLE_MAX_LEN` | TitleMaxLen（services） |
| `BridgeMain.TitleMaxLen` | 80 | `JCC_PARAM_BRIDGE_MAIN_TITLE_MAX_LEN` | Bridge 会话标题最大长度 |
| `BridgePointer.MaxWorktreeFanout` | 50 | `JCC_PARAM_BRIDGE_POINTER_MAX_WORKTREE_FANOUT` | 桥指针 worktree 遍历扇出上限 |
| `BridgePointer.PointerTtlMs` | 14400000 | `JCC_PARAM_BRIDGE_POINTER_POINTER_TTL_MS` | PointerTtlMs（services） |
| `BridgePointerManager.Duration1Ms` | 3600000 | `JCC_PARAM_BRIDGE_POINTER_MANAGER_DURATION1_MS` | BridgePointerManager Duration（时长；默认 1 小时） |
| `BridgePointerManager.DurationMs` | 3600000 | `JCC_PARAM_BRIDGE_POINTER_MANAGER_DURATION_MS` | BridgePointerManager Duration（时长；默认 1 小时） |
| `BridgePollConfig.MinPollIntervalMs` | 100 | `JCC_PARAM_BRIDGE_POLL_CONFIG_MIN_POLL_INTERVAL_MS` | 轮询间隔最小值（毫秒） |
| `BridgePollConfig.MinReclaimMs` | 1 | `JCC_PARAM_BRIDGE_POLL_CONFIG_MIN_RECLAIM_MS` | 回收超时最小值（毫秒）— 对齐 TS 端 .min(1) |
| `BridgePollConfig._cacheRefreshWindowMs` | 300000 | `JCC_PARAM_BRIDGE_POLL_CONFIG_CACHE_REFRESH_WINDOW_MS` | BridgePollConfig _cacheRefreshWindow（时长；默认 5 分钟） |
| `BridgePollIntervalConfig.MultisessionPollIntervalMsAtCapacity` | 600000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_MULTISESSION_POLL_INTERVAL_MS_AT_CAPACITY` | 多会话桥容量满时轮询间隔（毫秒） |
| `BridgePollIntervalConfig.MultisessionPollIntervalMsNotAtCapacity` | 2000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_MULTISESSION_POLL_INTERVAL_MS_NOT_AT_CAPACITY` | 多会话桥非容量时轮询间隔（毫秒） |
| `BridgePollIntervalConfig.MultisessionPollIntervalMsPartialCapacity` | 2000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_MULTISESSION_POLL_INTERVAL_MS_PARTIAL_CAPACITY` | 多会话桥部分容量时轮询间隔（毫秒） |
| `BridgePollIntervalConfig.PollIntervalMsAtCapacity` | 600000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_POLL_INTERVAL_MS_AT_CAPACITY` | 桥轮询容量满时轮询间隔（毫秒） |
| `BridgePollIntervalConfig.PollIntervalMsNotAtCapacity` | 2000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_POLL_INTERVAL_MS_NOT_AT_CAPACITY` | 桥轮询非容量时轮询间隔（毫秒） |
| `BridgePollIntervalConfig.ReclaimOlderThanMs` | 5000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_RECLAIM_OLDER_THAN_MS` | 桥轮询回收超时阈值（毫秒） |
| `BridgePollIntervalConfig.SessionKeepaliveIntervalV2Ms` | 120000 | `JCC_PARAM_BRIDGE_POLL_INTERVAL_CONFIG_SESSION_KEEPALIVE_INTERVAL_V2_MS` | 桥轮询 v2 会话 keepalive 间隔（毫秒） |
| `BridgeRunOrchestrator.Duration1Ms` | 1000 | `JCC_PARAM_BRIDGE_RUN_ORCHESTRATOR_DURATION1_MS` | BridgeRunOrchestrator Duration（时长；默认 1 秒） |
| `BridgeRunOrchestrator.Duration2Ms` | 1000 | `JCC_PARAM_BRIDGE_RUN_ORCHESTRATOR_DURATION2_MS` | BridgeRunOrchestrator Duration（时长；默认 1 秒） |
| `BridgeRunOrchestrator.Duration3Ms` | 1000 | `JCC_PARAM_BRIDGE_RUN_ORCHESTRATOR_DURATION3_MS` | BridgeRunOrchestrator Duration（时长；默认 1 秒） |
| `BridgeRunOrchestrator.DurationMs` | 1000 | `JCC_PARAM_BRIDGE_RUN_ORCHESTRATOR_DURATION_MS` | BridgeRunOrchestrator Duration（时长；默认 1 秒） |
| `BridgeRuntimeGate.LinkedTimeoutMs` | 10000 | `JCC_PARAM_BRIDGE_RUNTIME_GATE_LINKED_TIMEOUT_MS` | BridgeRuntimeGate LinkedTimeout（时长；默认 10 秒） |
| `BridgeRuntimeGate.WaitTimeoutMs` | 30000 | `JCC_PARAM_BRIDGE_RUNTIME_GATE_WAIT_TIMEOUT_MS` | BridgeRuntimeGate WaitTimeout（时长；默认 30 秒） |
| `BridgeServer.CancelAfterMs` | 10000 | `JCC_PARAM_BRIDGE_SERVER_CANCEL_AFTER_MS` | BridgeServer CancelAfter（时长；默认 10 秒） |
| `BridgeServer.WsReadTimeoutMs` | 30000 | `JCC_PARAM_BRIDGE_SERVER_WS_READ_TIMEOUT_MS` | BridgeServer WsReadTimeout（时长；默认 30 秒） |
| `BridgeSessionApi.DefaultTimeoutMs` | 10000 | `JCC_PARAM_BRIDGE_SESSION_API_DEFAULT_TIMEOUT_MS` | DefaultTimeoutMs（services） |
| `BridgeSessionConfiguration.CleanupIntervalMs` | 300000 | `JCC_PARAM_BRIDGE_SESSION_CONFIGURATION_CLEANUP_INTERVAL_MS` | BridgeSessionConfiguration CleanupInterval（时长；默认 5 分钟） |
| `BridgeSessionConfiguration.SessionTimeoutMs` | 1800000 | `JCC_PARAM_BRIDGE_SESSION_CONFIGURATION_SESSION_TIMEOUT_MS` | BridgeSessionConfiguration SessionTimeout（时长；默认 30 分钟） |
| `BridgeSessionMonitor.DurationMs` | 5000 | `JCC_PARAM_BRIDGE_SESSION_MONITOR_DURATION_MS` | BridgeSessionMonitor Duration（时长；默认 5 秒） |
| `BridgeStatusUtil.ShimmerIntervalMs` | 150 | `JCC_PARAM_BRIDGE_STATUS_UTIL_SHIMMER_INTERVAL_MS` | 闪烁动画间隔 (150ms) |
| `BridgeStatusUtil.ToolDisplayExpiryMs` | 30000 | `JCC_PARAM_BRIDGE_STATUS_UTIL_TOOL_DISPLAY_EXPIRY_MS` | 工具活动行显示过期时间 (30s) |
| `BridgeWorkHandler.DelayMs` | 2000 | `JCC_PARAM_BRIDGE_WORK_HANDLER_DELAY_MS` | BridgeWorkHandler Delay（时长；默认 2 秒） |
| `BridgeWorkHandler.HeartbeatIntervalFallbackMs` | 30000 | `JCC_PARAM_BRIDGE_WORK_HANDLER_HEARTBEAT_INTERVAL_FALLBACK_MS` | 桥工作容量节流延迟默认兜底（毫秒） |
| `BridgeWorkHandler.SessionTimeoutFallbackMs` | 86400000 | `JCC_PARAM_BRIDGE_WORK_HANDLER_SESSION_TIMEOUT_FALLBACK_MS` | 桥工作会话超时看门狗默认兜底（毫秒） |
| `BridgeWorkPollLoop.CancelAfterMs` | 100 | `JCC_PARAM_BRIDGE_WORK_POLL_LOOP_CANCEL_AFTER_MS` | BridgeWorkPollLoop CancelAfter（时长；默认 100 毫秒） |
| `BridgeWorkPollLoop.PollErrorGiveUpMs` | 900000 | `JCC_PARAM_BRIDGE_WORK_POLL_LOOP_POLL_ERROR_GIVE_UP_MS` | BridgeWorkPollLoop PollErrorGiveUp（时长；默认 15 分钟） |
| `BridgeWorkPollOptions.AtCapacityPollIntervalMs` | 30000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_AT_CAPACITY_POLL_INTERVAL_MS` | 桥工作轮询容量满时间隔（毫秒） |
| `BridgeWorkPollOptions.ErrorRetryBaseDelayMs` | 2000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_ERROR_RETRY_BASE_DELAY_MS` | 桥工作轮询错误重试基础延迟（毫秒） |
| `BridgeWorkPollOptions.ErrorRetryMaxDelayMs` | 60000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_ERROR_RETRY_MAX_DELAY_MS` | 桥工作轮询错误重试最大延迟（毫秒） |
| `BridgeWorkPollOptions.HeartbeatIntervalMs` | 20000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_HEARTBEAT_INTERVAL_MS` | 桥工作轮询心跳间隔（毫秒） |
| `BridgeWorkPollOptions.IdlePollIntervalMs` | 5000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_IDLE_POLL_INTERVAL_MS` | 桥工作轮询空闲间隔（毫秒） |
| `BridgeWorkPollOptions.MaxEnvironmentRecreations` | 3 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_MAX_ENVIRONMENT_RECREATIONS` | 桥工作轮询最大环境重建次数 |
| `BridgeWorkPollOptions.ReclaimOlderThanMs` | 5000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_RECLAIM_OLDER_THAN_MS` | 桥工作轮询回收超时阈值（毫秒） |
| `BridgeWorkPollOptions.UuidDedupBufferSize` | 2000 | `JCC_PARAM_BRIDGE_WORK_POLL_OPTIONS_UUID_DEDUP_BUFFER_SIZE` | 桥工作轮询 UUID 去重缓冲区大小 |
| `CapacityWake.DefaultCheckIntervalMs` | 5000 | `JCC_PARAM_CAPACITY_WAKE_DEFAULT_CHECK_INTERVAL_MS` | 默认检查间隔（毫秒） |
| `CapacityWake.DefaultMaxInstances` | 5 | `JCC_PARAM_CAPACITY_WAKE_DEFAULT_MAX_INSTANCES` | 默认最大实例数 |
| `CapacityWake.DefaultMinInstances` | 1 | `JCC_PARAM_CAPACITY_WAKE_DEFAULT_MIN_INSTANCES` | 默认最小实例数 |
| `CapacityWake.DefaultScaleDownThresholdPercent` | 20 | `JCC_PARAM_CAPACITY_WAKE_DEFAULT_SCALE_DOWN_THRESHOLD_PERCENT` | 默认缩容阈值百分比 |
| `CapacityWake.DefaultScaleUpThresholdPercent` | 80 | `JCC_PARAM_CAPACITY_WAKE_DEFAULT_SCALE_UP_THRESHOLD_PERCENT` | 默认扩容阈值百分比 |
| `ConsolidationLock.HolderStaleMs` | 3600000 | `JCC_PARAM_CONSOLIDATION_LOCK_HOLDER_STALE_MS` | 持锁超过此时长即视为过期（即使 pid 还活着）— 对齐 TS HOLDER_STALE_MS，防 pid 复用。 |
| `ConsolidationPrompt.MaxEntrypointLines` | 200 | `JCC_PARAM_CONSOLIDATION_PROMPT_MAX_ENTRYPOINT_LINES` | 入口文件最大行数 |
| `JwtUtils.DefaultExpirationSeconds` | 3600 | `JCC_PARAM_JWT_UTILS_DEFAULT_EXPIRATION_SECONDS` | Bridge JWT 默认过期时间（秒） |
| `JwtUtils.RefreshWindowSeconds` | 300 | `JCC_PARAM_JWT_UTILS_REFRESH_WINDOW_SECONDS` | RefreshWindowSeconds（services） |
| `PollConfig.DefaultBackoffMultiplier` | 1.5 | `JCC_PARAM_POLL_CONFIG_DEFAULT_BACKOFF_MULTIPLIER` | 默认退避倍数 |
| `PollConfig.DefaultIntervalMs` | 100 | `JCC_PARAM_POLL_CONFIG_DEFAULT_INTERVAL_MS` | 默认轮询间隔（毫秒） |
| `PollConfig.DefaultJitterPercent` | 0.1 | `JCC_PARAM_POLL_CONFIG_DEFAULT_JITTER_PERCENT` | 默认抖动百分比 |
| `PollConfig.DefaultMaxIntervalMs` | 30000 | `JCC_PARAM_POLL_CONFIG_DEFAULT_MAX_INTERVAL_MS` | 默认最大轮询间隔（毫秒） |
| `PollConfig.DefaultTimeoutMs` | 30000 | `JCC_PARAM_POLL_CONFIG_DEFAULT_TIMEOUT_MS` | 默认超时（毫秒） |
| `SubprocessIoChannels.MaxActivities` | 10 | `JCC_PARAM_SUBPROCESS_IO_CHANNELS_MAX_ACTIVITIES` | MaxActivities（services） |
| `SubprocessIoChannels.MaxStderrLines` | 10 | `JCC_PARAM_SUBPROCESS_IO_CHANNELS_MAX_STDERR_LINES` | MaxStderrLines（services） |
| `UpdateServer.DelayMs` | 100 | `JCC_PARAM_UPDATE_SERVER_DELAY_MS` | UpdateServer Delay（时长；默认 100 毫秒） |
| `V1BridgeHandle.Duration1Ms` | 120000 | `JCC_PARAM_V1_BRIDGE_HANDLE_DURATION1_MS` | V1BridgeHandle Duration（时长；默认 2 分钟） |
| `V1BridgeHandle.Duration2Ms` | 3600000 | `JCC_PARAM_V1_BRIDGE_HANDLE_DURATION2_MS` | V1BridgeHandle Duration（时长；默认 1 小时） |
| `V1BridgeHandle.Duration3Ms` | 3600000 | `JCC_PARAM_V1_BRIDGE_HANDLE_DURATION3_MS` | V1BridgeHandle Duration（时长；默认 1 小时） |
| `V1BridgeHandle.DurationMs` | 120000 | `JCC_PARAM_V1_BRIDGE_HANDLE_DURATION_MS` | V1BridgeHandle Duration（时长；默认 2 分钟） |
| `V2BridgeConfig.ConnectTimeoutMs` | 15000 | `JCC_PARAM_V2_BRIDGE_CONFIG_CONNECT_TIMEOUT_MS` | 桥 v2 连接超时（毫秒） |
| `V2BridgeConfig.HeartbeatIntervalMs` | 20000 | `JCC_PARAM_V2_BRIDGE_CONFIG_HEARTBEAT_INTERVAL_MS` | 桥 v2 心跳间隔（毫秒） |
| `V2BridgeConfig.HttpTimeoutMs` | 10000 | `JCC_PARAM_V2_BRIDGE_CONFIG_HTTP_TIMEOUT_MS` | 桥 v2 HTTP 超时（毫秒） |
| `V2BridgeConfig.InitRetryBaseDelayMs` | 500 | `JCC_PARAM_V2_BRIDGE_CONFIG_INIT_RETRY_BASE_DELAY_MS` | 桥 v2 初始化重试基础延迟（毫秒） |
| `V2BridgeConfig.InitRetryMaxAttempts` | 3 | `JCC_PARAM_V2_BRIDGE_CONFIG_INIT_RETRY_MAX_ATTEMPTS` | 桥 v2 初始化重试最大次数 |
| `V2BridgeConfig.InitRetryMaxDelayMs` | 4000 | `JCC_PARAM_V2_BRIDGE_CONFIG_INIT_RETRY_MAX_DELAY_MS` | 桥 v2 初始化重试最大延迟（毫秒） |
| `V2BridgeConfig.SessionKeepaliveIntervalV2Ms` | 120000 | `JCC_PARAM_V2_BRIDGE_CONFIG_SESSION_KEEPALIVE_INTERVAL_V2_MS` | 桥 v2 keepalive 帧间隔（毫秒） |
| `V2BridgeConfig.TeardownArchiveTimeoutMs` | 1500 | `JCC_PARAM_V2_BRIDGE_CONFIG_TEARDOWN_ARCHIVE_TIMEOUT_MS` | 桥 v2 拆卸归档超时（毫秒） |
| `V2BridgeConfig.TokenRefreshBufferMs` | 300000 | `JCC_PARAM_V2_BRIDGE_CONFIG_TOKEN_REFRESH_BUFFER_MS` | 桥 v2 Token 刷新提前缓冲（毫秒） |
| `V2BridgeConfig.UuidDedupBufferSize` | 2000 | `JCC_PARAM_V2_BRIDGE_CONFIG_UUID_DEDUP_BUFFER_SIZE` | 桥 v2 UUID 去重缓冲区大小 |
| `WorkCcrV2RegisterMiddleware.DelayMs` | 2000 | `JCC_PARAM_WORK_CCR_V2_REGISTER_MIDDLEWARE_DELAY_MS` | WorkCcrV2RegisterMiddleware Delay（时长；默认 2 秒） |

### storage（52）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `ChunkPlanner.AutoChunkTarget` | 524288 | `JCC_PARAM_CHUNK_PLANNER_AUTO_CHUNK_TARGET` | 自动分块目标字节数（默认 512 KiB） |
| `ChunkPlanner.MaxAutoThreads` | 16 | `JCC_PARAM_CHUNK_PLANNER_MAX_AUTO_THREADS` | 自动并发上限:16(再多只是排队,且容易触发服务端二级限速) |
| `ChunkPlanner.MaxChunkSize` | 16777216 | `JCC_PARAM_CHUNK_PLANNER_MAX_CHUNK_SIZE` | 分片下载最大分片大小（字节） |
| `ChunkPlanner.MinAutoThreads` | 2 | `JCC_PARAM_CHUNK_PLANNER_MIN_AUTO_THREADS` | 自动并发下限:2(即使小文件也切两片,单流的上限就是一条 TCP 的窗口) |
| `ChunkPlanner.MinChunkSize` | 1048576 | `JCC_PARAM_CHUNK_PLANNER_MIN_CHUNK_SIZE` | 分片下载最小分片大小（字节） |
| `ConfigPersistentServiceBase.WaitTimeout1Ms` | 10000 | `JCC_PARAM_CONFIG_PERSISTENT_SERVICE_BASE_WAIT_TIMEOUT1_MS` | ConfigPersistentServiceBase WaitTimeout（时长；默认 10 秒） |
| `ConfigPersistentServiceBase.WaitTimeoutMs` | 10000 | `JCC_PARAM_CONFIG_PERSISTENT_SERVICE_BASE_WAIT_TIMEOUT_MS` | ConfigPersistentServiceBase WaitTimeout（时长；默认 10 秒） |
| `DownloadOptions.TimeoutMs` | 100000 | `JCC_PARAM_DOWNLOAD_OPTIONS_TIMEOUT_MS` | DownloadOptions Timeout（时长；默认 100 秒） |
| `FileCronTaskStore.DebounceIntervalMs` | 300 | `JCC_PARAM_FILE_CRON_TASK_STORE_DEBOUNCE_INTERVAL_MS` | FileCronTaskStore DebounceInterval（时长；默认 300 毫秒） |
| `GoalEngine.Runtime.StagnationElapsedThresholdSeconds` | 60 | `JCC_PARAM_GOAL_ENGINE_RUNTIME_STAGNATION_ELAPSED_THRESHOLD_SECONDS` | StagnationElapsedThresholdSeconds（storage） |
| `GoalEngine.Runtime.StagnationMaxTurnsThreshold` | 3 | `JCC_PARAM_GOAL_ENGINE_RUNTIME_STAGNATION_MAX_TURNS_THRESHOLD` | Goal 引擎停滞告警的回合数阈值 |
| `GoalEngine.StagnationCooldownSeconds` | 60 | `JCC_PARAM_GOAL_ENGINE_STAGNATION_COOLDOWN_SECONDS` | StagnationCooldownSeconds（storage） |
| `GoalHeartbeat.DurationMs` | 30000 | `JCC_PARAM_GOAL_HEARTBEAT_DURATION_MS` | GoalHeartbeat Duration（时长；默认 30 秒） |
| `McpMonitorConfig.PollIntervalMs` | 5000 | `JCC_PARAM_MCP_MONITOR_CONFIG_POLL_INTERVAL_MS` | McpMonitorConfig PollInterval（时长；默认 5 秒） |
| `MemoryAgeCalculator.MaxAgeMs` | 31536000000 | `JCC_PARAM_MEMORY_AGE_CALCULATOR_MAX_AGE_MS` | MemoryAgeCalculator MaxAge（时长；默认 365 天） |
| `MemoryFreshness.MinAgeDays` | 1 | `JCC_PARAM_MEMORY_FRESHNESS_MIN_AGE_DAYS` | 记忆时效提示的最小天数门槛（默认 1，即已过天数 > 1 才提示；≤1 天视为新鲜不抖动，ADR 0251） |
| `MemoryManagementToolHandlers.DefaultScanLimit` | 10 | `JCC_PARAM_MEMORY_MANAGEMENT_TOOL_HANDLERS_DEFAULT_SCAN_LIMIT` | 记忆扫描默认返回条数上限 |
| `MemoryManagementToolHandlers.MaxContentPreviewChars` | 100 | `JCC_PARAM_MEMORY_MANAGEMENT_TOOL_HANDLERS_MAX_CONTENT_PREVIEW_CHARS` | 记忆内容预览展示最大字符数 |
| `MemoryManagementToolHandlers.ProcessedIdsDisplayLimit` | 10 | `JCC_PARAM_MEMORY_MANAGEMENT_TOOL_HANDLERS_PROCESSED_IDS_DISPLAY_LIMIT` | 记忆清理已处理 ID 展示条数上限 |
| `MemorySearchHistory.DefaultPastConversationResults` | 10 | `JCC_PARAM_MEMORY_SEARCH_HISTORY_DEFAULT_PAST_CONVERSATION_RESULTS` | 过往对话记忆搜索默认最大结果数 |
| `MemorySearchHistory.DefaultRecentSearches` | 20 | `JCC_PARAM_MEMORY_SEARCH_HISTORY_DEFAULT_RECENT_SEARCHES` | 最近搜索历史默认返回条数 |
| `MemorySearchHistory.MaxHistorySize` | 100 | `JCC_PARAM_MEMORY_SEARCH_HISTORY_MAX_HISTORY_SIZE` | MaxHistorySize（storage） |
| `MemoryStore.WaitTimeout1Ms` | 10000 | `JCC_PARAM_MEMORY_STORE_WAIT_TIMEOUT1_MS` | MemoryStore WaitTimeout（时长；默认 10 秒） |
| `MemoryStore.WaitTimeout2Ms` | 10000 | `JCC_PARAM_MEMORY_STORE_WAIT_TIMEOUT2_MS` | MemoryStore WaitTimeout（时长；默认 10 秒） |
| `MemoryStore.WaitTimeout3Ms` | 10000 | `JCC_PARAM_MEMORY_STORE_WAIT_TIMEOUT3_MS` | MemoryStore WaitTimeout（时长；默认 10 秒） |
| `MemoryStore.WaitTimeout4Ms` | 10000 | `JCC_PARAM_MEMORY_STORE_WAIT_TIMEOUT4_MS` | MemoryStore WaitTimeout（时长；默认 10 秒） |
| `MemoryStore.WaitTimeoutMs` | 10000 | `JCC_PARAM_MEMORY_STORE_WAIT_TIMEOUT_MS` | MemoryStore WaitTimeout（时长；默认 10 秒） |
| `MemoryType.DurationMs` | 2592000000 | `JCC_PARAM_MEMORY_TYPE_DURATION_MS` | MemoryType Duration（时长；默认 30 天） |
| `MemoryType.FeedbackRetentionMs` | 15552000000 | `JCC_PARAM_MEMORY_TYPE_FEEDBACK_RETENTION_MS` | MemoryType FeedbackRetention（时长；默认 180 天） |
| `MemoryType.ProjectRetentionMs` | 7776000000 | `JCC_PARAM_MEMORY_TYPE_PROJECT_RETENTION_MS` | MemoryType ProjectRetention（时长；默认 90 天） |
| `MemoryType.ReferenceRetentionMs` | 2592000000 | `JCC_PARAM_MEMORY_TYPE_REFERENCE_RETENTION_MS` | MemoryType ReferenceRetention（时长；默认 30 天） |
| `MemoryType.UserRetentionMs` | 31536000000 | `JCC_PARAM_MEMORY_TYPE_USER_RETENTION_MS` | MemoryType UserRetention（时长；默认 365 天） |
| `MetaMemory.MaxChars` | 40000 | `JCC_PARAM_META_MEMORY_MAX_CHARS` | 项目常驻元记忆固定字符预算（Unicode 字符；默认 40000，对齐 WorkBuddy 项目记忆索引+标题上限；读侧超限截断、写侧超限拒绝不落盘） |
| `MetaMemory.SoftMaxBytes` | 25600 | `JCC_PARAM_META_MEMORY_SOFT_MAX_BYTES` | 项目记忆索引软提醒字节上限（UTF-8，默认 25600≈25KB；超过时注入附带精简提醒但不阻断写入，ADR 0249） |
| `MetaMemory.SoftMaxLines` | 200 | `JCC_PARAM_META_MEMORY_SOFT_MAX_LINES` | 项目记忆索引软提醒行数（默认 200；超过时注入附带精简提醒但不阻断写入，ADR 0249） |
| `ParallelTaskScheduler.Delay1Ms` | 100 | `JCC_PARAM_PARALLEL_TASK_SCHEDULER_DELAY1_MS` | ParallelTaskScheduler Delay（时长；默认 100 毫秒） |
| `ParallelTaskScheduler.DelayMs` | 100 | `JCC_PARAM_PARALLEL_TASK_SCHEDULER_DELAY_MS` | ParallelTaskScheduler Delay（时长；默认 100 毫秒） |
| `RemoteAgentTask.BackoffBaseMs` | 500 | `JCC_PARAM_REMOTE_AGENT_TASK_BACKOFF_BASE_MS` | 重试退避基础间隔（毫秒，按剩余重试次数线性放大） |
| `ServiceHost.LinkedTimeoutMs` | 30000 | `JCC_PARAM_SERVICE_HOST_LINKED_TIMEOUT_MS` | ServiceHost LinkedTimeout（时长；默认 30 秒） |
| `Store.WaitTimeout1Ms` | 10000 | `JCC_PARAM_STORE_WAIT_TIMEOUT1_MS` | Store WaitTimeout（时长；默认 10 秒） |
| `Store.WaitTimeout2Ms` | 10000 | `JCC_PARAM_STORE_WAIT_TIMEOUT2_MS` | Store WaitTimeout（时长；默认 10 秒） |
| `Store.WaitTimeoutMs` | 10000 | `JCC_PARAM_STORE_WAIT_TIMEOUT_MS` | Store WaitTimeout（时长；默认 10 秒） |
| `SyncEventLog.MaxSyncHistory` | 1000 | `JCC_PARAM_SYNC_EVENT_LOG_MAX_SYNC_HISTORY` | MaxSyncHistory（storage） |
| `TeamMemorySyncOptions.ConflictDetectionWindowMs` | 5000 | `JCC_PARAM_TEAM_MEMORY_SYNC_OPTIONS_CONFLICT_DETECTION_WINDOW_MS` | TeamMemorySyncOptions ConflictDetectionWindow（时长；默认 5 秒） |
| `TeamMemorySyncOptions.SyncIntervalMs` | 30000 | `JCC_PARAM_TEAM_MEMORY_SYNC_OPTIONS_SYNC_INTERVAL_MS` | TeamMemorySyncOptions SyncInterval（时长；默认 30 秒） |
| `TeamMemorySyncService.DebounceInterval1Ms` | 300 | `JCC_PARAM_TEAM_MEMORY_SYNC_SERVICE_DEBOUNCE_INTERVAL1_MS` | TeamMemorySyncService DebounceInterval（时长；默认 300 毫秒） |
| `TeamMemorySyncService.DebounceIntervalMs` | 300 | `JCC_PARAM_TEAM_MEMORY_SYNC_SERVICE_DEBOUNCE_INTERVAL_MS` | TeamMemorySyncService DebounceInterval（时长；默认 300 毫秒） |
| `TeammateLoopRunner.DelayMs` | 1000 | `JCC_PARAM_TEAMMATE_LOOP_RUNNER_DELAY_MS` | TeammateLoopRunner Delay（时长；默认 1 秒） |
| `ThinkingStore.WaitTimeout1Ms` | 10000 | `JCC_PARAM_THINKING_STORE_WAIT_TIMEOUT1_MS` | ThinkingStore WaitTimeout（时长；默认 10 秒） |
| `ThinkingStore.WaitTimeoutMs` | 10000 | `JCC_PARAM_THINKING_STORE_WAIT_TIMEOUT_MS` | ThinkingStore WaitTimeout（时长；默认 10 秒） |
| `TranscriptFileWriter.MaxPastedContentLength` | 1024 | `JCC_PARAM_TRANSCRIPT_FILE_WRITER_MAX_PASTED_CONTENT_LENGTH` | 转录文件中粘贴内容内联的最大长度 |
| `WorkflowTaskExecutor.BackoffBaseMs` | 200 | `JCC_PARAM_WORKFLOW_TASK_EXECUTOR_BACKOFF_BASE_MS` | 任务重试退避基础间隔（毫秒，按尝试次数线性放大） |

### tools（90）

| key | 默认 | env | 说明 |
|---|---|---|---|
| `CacheGitHubApiClient.DetailTtlMs` | 30000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_DETAIL_TTL_MS` | CacheGitHubApiClient DetailTtl（时长；默认 30 秒） |
| `CacheGitHubApiClient.GraphqlTtlMs` | 15000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_GRAPHQL_TTL_MS` | CacheGitHubApiClient GraphqlTtl（时长；默认 15 秒） |
| `CacheGitHubApiClient.ListTtlMs` | 15000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_LIST_TTL_MS` | CacheGitHubApiClient ListTtl（时长；默认 15 秒） |
| `CacheGitHubApiClient.LogTtlMs` | 604800000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_LOG_TTL_MS` | CacheGitHubApiClient LogTtl（时长；默认 7 天） |
| `CacheGitHubApiClient.RunIdReverseLookupTtlMs` | 300000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_RUN_ID_REVERSE_LOOKUP_TTL_MS` | CacheGitHubApiClient RunIdReverseLookupTtl（时长；默认 5 分钟） |
| `CacheGitHubApiClient.SearchTtlMs` | 120000 | `JCC_PARAM_CACHE_GIT_HUB_API_CLIENT_SEARCH_TTL_MS` | CacheGitHubApiClient SearchTtl（时长；默认 2 分钟） |
| `CliNodeLlm.HttpTimeoutMs` | 180000 | `JCC_PARAM_CLI_NODE_LLM_HTTP_TIMEOUT_MS` | CLI 节点二级模型调用 HTTP 超时（毫秒，默认 3 分钟） |
| `CliToolSearch.ResultSummaryLimit` | 180 | `JCC_PARAM_CLI_TOOL_SEARCH_RESULT_SUMMARY_LIMIT` | 工具搜索结果摘要字符上限 |
| `CliToolSearch.TreeSummaryLimit` | 110 | `JCC_PARAM_CLI_TOOL_SEARCH_TREE_SUMMARY_LIMIT` | 工具搜索结果目录树每行摘要字符上限 |
| `FilePatchCommands.MaxDiagnosticDiffs` | 5 | `JCC_PARAM_FILE_PATCH_COMMANDS_MAX_DIAGNOSTIC_DIFFS` | 补丁应用失败时展示的诊断差异数上限 |
| `FilePatchCommands.TruncateAt` | 120 | `JCC_PARAM_FILE_PATCH_COMMANDS_TRUNCATE_AT` | 补丁应用输出行截断长度 |
| `GhCiFailureLogs.MaxBytesPerJob` | 5242880 | `JCC_PARAM_GH_CI_FAILURE_LOGS_MAX_BYTES_PER_JOB` | 单个失败 job 日志落盘最大字节数（超出截断并标注，DSG066 P8） |
| `GhCiFailureLogs.MaxConcurrency` | 4 | `JCC_PARAM_GH_CI_FAILURE_LOGS_MAX_CONCURRENCY` | CI 失败日志并行下载并发数（DSG066 P8） |
| `GhCiFailureLogs.MaxJobs` | 6 | `JCC_PARAM_GH_CI_FAILURE_LOGS_MAX_JOBS` | CI 失败日志自动落盘最多处理的失败 job 数（DSG066 P8） |
| `GhSubCommand.DelayMs` | 2000 | `JCC_PARAM_GH_SUB_COMMAND_DELAY_MS` | GhSubCommand Delay（时长；默认 2 秒） |
| `GitHubApiClient.LatencyCacheTtlMs` | 600000 | `JCC_PARAM_GIT_HUB_API_CLIENT_LATENCY_CACHE_TTL_MS` | 路由实测延迟跨进程缓存有效期（毫秒；默认 10 分钟） |
| `GitHubApiClient.LatencyProbeBudgetMs` | 300 | `JCC_PARAM_GIT_HUB_API_CLIENT_LATENCY_PROBE_BUDGET_MS` | 延迟路由冷启动同步等待上限（毫秒；首个真实请求最多等这么久，超时照常先发业务） |
| `GitHubApiClient.LatencyProbeTimeoutMs` | 1000 | `JCC_PARAM_GIT_HUB_API_CLIENT_LATENCY_PROBE_TIMEOUT_MS` | 单路由延迟探测超时（毫秒；超时记为未知延迟，不写入健康状态） |
| `GitHubApiClient.Max5xxRetries` | 3 | `JCC_PARAM_GIT_HUB_API_CLIENT_MAX5XX_RETRIES` | Max5xxRetries（tools） |
| `GitHubApiClient.MaxRateLimitRetries` | 3 | `JCC_PARAM_GIT_HUB_API_CLIENT_MAX_RATE_LIMIT_RETRIES` | MaxRateLimitRetries（tools） |
| `GitHubApiClient.PortCheckTimeoutMs` | 2000 | `JCC_PARAM_GIT_HUB_API_CLIENT_PORT_CHECK_TIMEOUT_MS` | GitHubApiClient PortCheckTimeout（时长；默认 2 秒） |
| `GitHubApiClient.RetryAfterThresholdMs` | 60000 | `JCC_PARAM_GIT_HUB_API_CLIENT_RETRY_AFTER_THRESHOLD_MS` | GitHubApiClient RetryAfterThreshold（时长；默认 1 分钟） |
| `GitHubApiClient.RouteCooldownBaseMs` | 30000 | `JCC_PARAM_GIT_HUB_API_CLIENT_ROUTE_COOLDOWN_BASE_MS` | 动态路由失败冷却基数（毫秒；指数退避 1→2→4 倍，封顶 RouteCooldownMaxMs） |
| `GitHubApiClient.RouteCooldownMaxMs` | 300000 | `JCC_PARAM_GIT_HUB_API_CLIENT_ROUTE_COOLDOWN_MAX_MS` | 动态路由失败冷却上限（毫秒；默认 5 分钟） |
| `GitHubRunLogFetcher.MaxNonSuccessDisplay` | 25 | `JCC_PARAM_GIT_HUB_RUN_LOG_FETCHER_MAX_NON_SUCCESS_DISPLAY` | 失败 job 最多显示数量（避免触发结果折叠） |
| `GitHubRunLogFetcher.MaxSuccessDisplay` | 5 | `JCC_PARAM_GIT_HUB_RUN_LOG_FETCHER_MAX_SUCCESS_DISPLAY` | 成功 job 最多显示数量（--all 除外） |
| `GitHubRunLogFilterRunner.ContextBefore` | 5 | `JCC_PARAM_GIT_HUB_RUN_LOG_FILTER_RUNNER_CONTEXT_BEFORE` | 错误行前保留的上下文行数 |
| `GitHubRunLogFilterRunner.LineBatchSize` | 256 | `JCC_PARAM_GIT_HUB_RUN_LOG_FILTER_RUNNER_LINE_BATCH_SIZE` | gh 日志过滤流式读取批大小 |
| `GitHubRunLogFilterRunner.RunIdReverseLookupTtlMs` | 300000 | `JCC_PARAM_GIT_HUB_RUN_LOG_FILTER_RUNNER_RUN_ID_REVERSE_LOOKUP_TTL_MS` | GitHubRunLogFilterRunner RunIdReverseLookupTtl（时长；默认 5 分钟） |
| `GitHubRunLogFilterRunner.TailFallback` | 20 | `JCC_PARAM_GIT_HUB_RUN_LOG_FILTER_RUNNER_TAIL_FALLBACK` | 未命中错误时回退 tail 的行数 |
| `GitHubRunPoller.MaxPollIntervalMs` | 60000 | `JCC_PARAM_GIT_HUB_RUN_POLLER_MAX_POLL_INTERVAL_MS` | GitHubRunPoller MaxPollInterval（时长；默认 1 分钟） |
| `GitHubToolHandlers.IntervalMs` | 10000 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_INTERVAL_MS` | GitHubToolHandlers Interval（时长；默认 10 秒） |
| `GitHubToolHandlers.MinPollIntervalSeconds` | 1 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_MIN_POLL_INTERVAL_SECONDS` | gh 等待类工具轮询间隔下限（秒） |
| `GitHubToolHandlers.PrChecksDefaultIntervalSeconds` | 10 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_PR_CHECKS_DEFAULT_INTERVAL_SECONDS` | gh_pr_checks watch 轮询间隔默认值（秒） |
| `GitHubToolHandlers.PrChecksMaxIntervalSeconds` | 300 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_PR_CHECKS_MAX_INTERVAL_SECONDS` | gh_pr_checks watch 轮询间隔上限（秒） |
| `GitHubToolHandlers.RegexTimeoutMs` | 5000 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_REGEX_TIMEOUT_MS` | GitHubToolHandlers RegexTimeout（时长；默认 5 秒） |
| `GitHubToolHandlers.ResolveRetryBaseDelayMs` | 200 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_RESOLVE_RETRY_BASE_DELAY_MS` | 前置解析瞬态重试的退避基数（毫秒），第 n 次重试等待 n×基数 |
| `GitHubToolHandlers.ResolveTransientRetries` | 2 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_RESOLVE_TRANSIENT_RETRIES` | gh run watch/wait 前置解析 run_id 时 StatusCode=0 传输失败的重试次数（0 表示不重试） |
| `GitHubToolHandlers.WaitDefaultPollIntervalSeconds` | 5 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_WAIT_DEFAULT_POLL_INTERVAL_SECONDS` | gh_pr_wait / gh_run_wait 初始轮询间隔默认值（秒） |
| `GitHubToolHandlers.WaitDefaultTimeoutSeconds` | 1800 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_WAIT_DEFAULT_TIMEOUT_SECONDS` | gh_pr_wait / gh_run_wait 默认超时（秒） |
| `GitHubToolHandlers.WaitLogMaxLines` | 200 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_WAIT_LOG_MAX_LINES` | gh 运行等待日志输出最大行数 |
| `GitHubToolHandlers.WaitMaxPollIntervalSeconds` | 60 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_WAIT_MAX_POLL_INTERVAL_SECONDS` | gh_pr_wait / gh_run_wait 轮询间隔上限（秒） |
| `GitHubToolHandlers.WaitMaxTimeoutSeconds` | 7200 | `JCC_PARAM_GIT_HUB_TOOL_HANDLERS_WAIT_MAX_TIMEOUT_SECONDS` | gh_pr_wait / gh_run_wait 超时上限（秒） |
| `LspCommands.MaxLspFileSizeBytes` | 10000000 | `JCC_PARAM_LSP_COMMANDS_MAX_LSP_FILE_SIZE_BYTES` | lsp 打开文件的大小上限（字节） |
| `LspConnection.ShutdownTimeoutMs` | 5000 | `JCC_PARAM_LSP_CONNECTION_SHUTDOWN_TIMEOUT_MS` | code 工具 LSP shutdown/exit 超时（毫秒） |
| `LspConnection.StartupTimeoutFallbackMs` | 30000 | `JCC_PARAM_LSP_CONNECTION_STARTUP_TIMEOUT_FALLBACK_MS` | code 工具 LSP 启动超时未配置时的兜底值（毫秒） |
| `MediaCommands.IdlePollDelayMs` | 150 | `JCC_PARAM_MEDIA_COMMANDS_IDLE_POLL_DELAY_MS` | 等待鼠标空闲的轮询间隔（毫秒） |
| `MediaCommands.InputEnterDelayMs` | 60 | `JCC_PARAM_MEDIA_COMMANDS_INPUT_ENTER_DELAY_MS` | 鼠标按下/抬起的输入间隔（毫秒） |
| `MediaCommands.LaunchDelayMs` | 200 | `JCC_PARAM_MEDIA_COMMANDS_LAUNCH_DELAY_MS` | 启动媒体程序后的等待（毫秒） |
| `MediaCommands.MaxHoldMs` | 60000 | `JCC_PARAM_MEDIA_COMMANDS_MAX_HOLD_MS` | media hold_key 长按最大时长（毫秒，防秒/毫秒误传，TASK343） |
| `MediaCommands.MoveStepDelayMs` | 8 | `JCC_PARAM_MEDIA_COMMANDS_MOVE_STEP_DELAY_MS` | 鼠标移动每一步的间隔（毫秒） |
| `MediaCommands.MoveSteps` | 20 | `JCC_PARAM_MEDIA_COMMANDS_MOVE_STEPS` | 鼠标移动插值步数（越大越平滑） |
| `MediaCommands.OverlayFrameDelayMs` | 50 | `JCC_PARAM_MEDIA_COMMANDS_OVERLAY_FRAME_DELAY_MS` | 叠加层动画帧间隔（毫秒） |
| `MediaStateCommands.ClickDelayMs` | 60 | `JCC_PARAM_MEDIA_STATE_COMMANDS_CLICK_DELAY_MS` | media 单击按下/抬起间隔（毫秒） |
| `MediaStateCommands.HttpTimeoutMs` | 180000 | `JCC_PARAM_MEDIA_STATE_COMMANDS_HTTP_TIMEOUT_MS` | media 状态工具 HTTP 超时（毫秒，默认 3 分钟） |
| `NotebookCommands.PreviewLength` | 80 | `JCC_PARAM_NOTEBOOK_COMMANDS_PREVIEW_LENGTH` | Notebook 命令预览截断长度 |
| `RgEngine.LineParallelThresholdBytes` | 1048576 | `JCC_PARAM_RG_ENGINE_LINE_PARALLEL_THRESHOLD_BYTES` | LineParallelThresholdBytes（tools） |
| `RgEngine.LineParallelThresholdLines` | 1000 | `JCC_PARAM_RG_ENGINE_LINE_PARALLEL_THRESHOLD_LINES` | rg 行匹配启用并行的最小行数阈值 |
| `RgEngine.MaxContentLineLength` | 500 | `JCC_PARAM_RG_ENGINE_MAX_CONTENT_LINE_LENGTH` | MaxContentLineLength（tools） |
| `RgEngine.MmapThresholdBytes` | 65536 | `JCC_PARAM_RG_ENGINE_MMAP_THRESHOLD_BYTES` | rg 启用 mmap 读取的最小文件字节数 |
| `RgStreamRunner.InferredStdinTimeoutMs` | 3000 | `JCC_PARAM_RG_STREAM_RUNNER_INFERRED_STDIN_TIMEOUT_MS` | RgStreamRunner InferredStdinTimeout（时长；默认 3 秒） |
| `RgSubCommand.DefaultTimeoutSeconds` | 30 | `JCC_PARAM_RG_SUB_COMMAND_DEFAULT_TIMEOUT_SECONDS` | DefaultTimeoutSeconds（tools） |
| `RgSubCommand.MaxTimeoutSeconds` | 300 | `JCC_PARAM_RG_SUB_COMMAND_MAX_TIMEOUT_SECONDS` | MaxTimeoutSeconds（tools） |
| `SearchCommands.DefaultHeadLimit` | 250 | `JCC_PARAM_SEARCH_COMMANDS_DEFAULT_HEAD_LIMIT` | search 工具默认返回条数上限 |
| `SearchCommands.MaxOutputChars` | 60000 | `JCC_PARAM_SEARCH_COMMANDS_MAX_OUTPUT_CHARS` | search 工具输出字符上限（防止一次搜索灌满上下文） |
| `SystemCommands.MaxSleepMs` | 86400000 | `JCC_PARAM_SYSTEM_COMMANDS_MAX_SLEEP_MS` | sleep_until 单次等待上限（毫秒，默认 24 小时） |
| `SystemCommands.MaxSleepSeconds` | 1800 | `JCC_PARAM_SYSTEM_COMMANDS_MAX_SLEEP_SECONDS` | sleep 单次等待时长上限（秒） |
| `SystemConfigCommands.HttpTimeoutMs` | 30000 | `JCC_PARAM_SYSTEM_CONFIG_COMMANDS_HTTP_TIMEOUT_MS` | system 工具触发请求 HTTP 超时（毫秒，默认 30 秒） |
| `SystemConfigCommands.ProcessTimeoutMs` | 120000 | `JCC_PARAM_SYSTEM_CONFIG_COMMANDS_PROCESS_TIMEOUT_MS` | system 工具子进程执行超时（毫秒，默认 2 分钟） |
| `ToolExposure.GateWindowSeconds` | 600 | `JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS` | 工具暴露门控默认时间窗口秒数（within_time_window 工具未显式声明 window_seconds 时使用；超时自动收回，ADR 0266） |
| `ToolSkillCommands.ProcessTimeoutMs` | 120000 | `JCC_PARAM_TOOL_SKILL_COMMANDS_PROCESS_TIMEOUT_MS` | 工具/技能子进程执行超时（毫秒，默认 2 分钟） |
| `ToolTaskRetry.BaseDelayMs` | 2000 | `JCC_PARAM_TOOL_TASK_RETRY_BASE_DELAY_MS` | 托管层瞬态重试首次退避（毫秒；指数退避起点，DSG066） |
| `ToolTaskRetry.LedgerMaxEntries` | 256 | `JCC_PARAM_TOOL_TASK_RETRY_LEDGER_MAX_ENTRIES` | 失败台账最大条目数（超出先清过期再淘汰最旧，DSG066 P7） |
| `ToolTaskRetry.LedgerWindowMs` | 600000 | `JCC_PARAM_TOOL_TASK_RETRY_LEDGER_WINDOW_MS` | 失败台账建议的时间窗口（毫秒；窗口内失败才给重试建议，DSG066 P7） |
| `ToolTaskRetry.MaxAttempts` | 3 | `JCC_PARAM_TOOL_TASK_RETRY_MAX_ATTEMPTS` | 托管层瞬态重试最大尝试次数（含首次；DSG066） |
| `ToolTaskRetry.MaxDelayMs` | 30000 | `JCC_PARAM_TOOL_TASK_RETRY_MAX_DELAY_MS` | 托管层瞬态重试退避上限（毫秒；DSG066） |
| `ToolTaskRetry.MaxOverrideAttempts` | 10 | `JCC_PARAM_TOOL_TASK_RETRY_MAX_OVERRIDE_ATTEMPTS` | 协议控制键 _retry_max_attempts 允许设置的最大尝试次数上限（DSG066 工具调用协议 v1） |
| `ToolTaskRetry.TotalBudgetMs` | 300000 | `JCC_PARAM_TOOL_TASK_RETRY_TOTAL_BUDGET_MS` | 单任务瞬态重试总时限（活跃时长，毫秒；DSG066） |
| `ToolTaskToolHandlers.DefaultPumpMilliseconds` | 1000 | `JCC_PARAM_TOOL_TASK_TOOL_HANDLERS_DEFAULT_PUMP_MILLISECONDS` | tool_task_wait 单次泵送窗口（毫秒）；超时只返回进度，不阻塞前台 |
| `ToolTrace.MaxArgsChars` | 1000 | `JCC_PARAM_TOOL_TRACE_MAX_ARGS_CHARS` | 工具执行 trace 的参数预览最大字符数（超出截断并标注，DSG071） |
| `ToolTrace.MaxResultChars` | 2000 | `JCC_PARAM_TOOL_TRACE_MAX_RESULT_CHARS` | 工具执行 trace 的结果预览最大字符数（超出截断并标注，DSG071） |
| `ToolTrace.RetentionDays` | 14 | `JCC_PARAM_TOOL_TRACE_RETENTION_DAYS` | 工具执行 trace JSONL 文件保留天数（按天分文件，惰性清理，DSG071） |
| `ToolTrace.SanitizeMarginChars` | 128 | `JCC_PARAM_TOOL_TRACE_SANITIZE_MARGIN_CHARS` | 工具 trace 预览窗口外多做的脱敏前瞻字符数（DSG071） |
| `ToolTrace.SummaryLimit` | 200 | `JCC_PARAM_TOOL_TRACE_SUMMARY_LIMIT` | jcc trace summary/tail 默认读取的最近记录数（DSG071） |
| `WebCommands.FallbackExcerptChars` | 5000 | `JCC_PARAM_WEB_COMMANDS_FALLBACK_EXCERPT_CHARS` | Web 抓取回退摘要截断字符数 |
| `WebCommands.HttpConnectTimeoutMs` | 20000 | `JCC_PARAM_WEB_COMMANDS_HTTP_CONNECT_TIMEOUT_MS` | web 工具 HTTP 连接超时（毫秒） |
| `WebCommands.HttpPooledConnectionLifetimeMs` | 300000 | `JCC_PARAM_WEB_COMMANDS_HTTP_POOLED_CONNECTION_LIFETIME_MS` | web 工具 HTTP 连接池存活时长（毫秒） |
| `WebCommands.HttpTimeoutMs` | 1800000 | `JCC_PARAM_WEB_COMMANDS_HTTP_TIMEOUT_MS` | web 工具 HTTP 总超时（毫秒，默认 30 分钟） |
| `WebCommands.MaxFetchMarkdownChars` | 100000 | `JCC_PARAM_WEB_COMMANDS_MAX_FETCH_MARKDOWN_CHARS` | Web 抓取 Markdown 最大字符数 |
| `WebCommands.MinChunkBytes` | 1048576 | `JCC_PARAM_WEB_COMMANDS_MIN_CHUNK_BYTES` | web 抓取内容分块的最小块大小（字节） |

## TUI 参数（tui_params.yml）

| key | 类型 | 默认 | 说明 |
|---|---|---|---|
| `AskQuestion.ShowTabs` | int | 1 | 多问题问答对话框是否显示题号标签栏（TASK419，对齐 Kimi Code 多问题 Tab 导航）：1 = 显示已答/当前/待答题目标签并支持 ←/→ 切换，0 = 仅显示当前题（旧形态）。 |
| `AtFileSuggester.IncludeIgnored` | int | 1 | @ 文件补全是否包含被 .gitignore 忽略的文件（TASK416，对齐 Kimi Code 2.6）：1 = 包含但排在未忽略文件之后，0 = 排除（旧语义）。 |
| `AtFileSuggester.IndexTimeToLiveMs` | int | 30000 | 索引存活时长 ms（超时下次建议惰性重建 — 目录变更最迟此时长后可见）。 |
| `AtFileSuggester.MaxIndexedFiles` | int | 50000 | 枚举文件数截断守卫（大仓库防卡死 — 基准 git ls-files 5s 超时的同步等价）。 |
| `AtFileSuggester.MaxSuggestions` | int | 20 | 建议条数上限（基准 typeahead file suggestions 上限 20）。 |
| `AtFileSuggester.PreferExactMatch` | int | 1 | @ 文件补全是否精确匹配优先（TASK416，对齐 Kimi Code 2.10）：1 = 完全相等的文件名/路径 > 前缀 > 包含（同质量未忽略优先、路径短优先），0 = 仅按路径长度排序。 |
| `BackgroundTaskPanel.EvictAfterMs` | int | 5000 | 后台任务面板终态条目驻留时长（毫秒） |
| `BackgroundTaskPanel.MaxVisible` | int | 10 | 最大可见条数（对齐 MaxQueuedInputs=10 / SubagentGroupCoordinator.MaxVisible 先例 — 防 300 规模刷屏）。 |
| `BannerItem.CardBorder` | int | 0 | 启动 banner 圆角欢迎卡片框（TASK418，对齐 Kimi Code 欢迎卡片）：1 = 圆角描边卡片（高度 +2），0 = 现有 3 行字标+信息列。 |
| `BannerItem.InfoIcons` | int | 1 | 启动 banner 信息列前置图标（TASK418）：1 = 图标列，0 = 纯文本。 |
| `CellDiffer.MergeGapThreshold` | int | 8 | 帧差分段合并的最大间隙列数 |
| `CommandGrouping.RecentLimit` | int | 5 | 最近使用组条数上限（基准 top 5 recently used skills）。 |
| `CommandUsageMemory.DefaultCapacity` | int | 32 | 命令使用记忆默认容量 |
| `Composer.FailureHint` | int | 0 | 上一回合失败/中断后空输入框的可行动占位提示（对齐 Claude Code 2.1.326）：1 = 失败回合且输入为空时 placeholder 改为「上次请求失败 — 可直接重试、修改描述后发送，或 /status 查看诊断」；0 = 关闭，占位文案保持既有默认值逐字不变。提交/成功响应/开始输入后恢复默认占位。 |
| `Demo.AutoSwarmDelayMs` | int | 800 | Demo --auto-swarm 首帧渲染完成后到自动键入 swarm 的等待毫秒数 |
| `Dialog.WrapLongText` | int | 1 | 阻塞式对话框/选择器长文本按可用宽度折行（TASK423）：权限/问答/模型/会话/全局搜索的描述句、题干、选项标签与底部提示折行并同步测高；0 = 旧单行右缘裁剪。 |
| `EscapeFlushPolicy.NormalTimeoutMs` | int | 50 | 普通 ESC 前缀超时阈值（ms — 序列后半段通常原子到达，50ms 足够覆盖慢链路分裂）。 |
| `EscapeFlushPolicy.PasteTimeoutMs` | int | 500 | 粘贴前缀超时阈值（ms — 大块粘贴跨包传输，基准 PASTE_TIMEOUT）。 |
| `Footer.Compact` | int | 1 | 页脚收敛（TASK428）：1 = 上下文用量块条/百分比与会话费用合并为同一常驻行；0 = 回退旧布局（费用单独成行）。 |
| `Footer.ContextMeter` | int | 1 | 页脚上下文用量块条 + 百分比常驻显示（TASK418，对齐 Claude Code statusline bar）：1 = 显示，0 = 关闭。 |
| `FuzzyMatcher.BasePerMatchedChar` | int | 16 | 每个匹配字符的基础分。 |
| `FuzzyMatcher.BasenameBonus` | int | 8 | 文件名区匹配奖励（basename 段内每匹配字符）。 |
| `FuzzyMatcher.ConsecutiveBonus` | int | 12 | 连续接续奖励（每对相邻匹配位置）。 |
| `FuzzyMatcher.EmptyQueryScore` | int | 1 | 空查询基础分（全匹配最低分 — 排序退化为路径短优先 + 字母序）。 |
| `FuzzyMatcher.ScoreNoMatch` | int | 0 | 不匹配哨兵分（子序列不满足或空路径非空查询）。 |
| `FuzzyMatcher.ShortPathBonusCap` | int | 96 | 短路径奖励上限（加 max(0, cap - path.Length) — 路径越短加分越高，长路径归零）。 |
| `FuzzyMatcher.WordStartBonus` | int | 28 | 词首匹配奖励（分隔符/点/下划线/连字符/空格后首位或驼峰大写首）。 |
| `GlobalSearchDialog.DefaultVisibleResultCount` | int | 8 | 全局搜索对话框默认可见结果行数 |
| `GlobalSearchDialog.MaxResults` | int | 100 | 全局搜索结果收集上限 |
| `HelpPanel.WrapLongLines` | int | 1 | 帮助面板长键位说明按面板可用宽度折行并派生高度（TASK423）：1 = 折行完整显示；0 = 旧静态单行裁剪。 |
| `History.Capacity` | int | 100 | 历史环形缓冲容量（HistoryRing / HistorySearch 共用） |
| `Inline.BottomAnchor` | int | 1 | inline 短会话底部锚定（TASK428）：1 = 实时帧最小屏高取视口高 −1，输入框贴底；0 = 回退帧高=内容高（短会话悬顶）。 |
| `InputBuffer.UndoCapacity` | int | 100 | undo 快照栈容量（超容量淘汰最旧）。 |
| `InputBuffer.UndoDebounceMs` | long | 1000 | undo 防抖分组窗口（ms — 基准 useInputBuffer debounceMs）。 |
| `Interaction.CopyFeedback` | int | 1 | 选区复制轻提示（TASK427）：1 = 鼠标拖拽选中自动复制或 Ctrl+C 复制选区后在 footer 通知已复制行数/字符数；0 = 静默复制。 |
| `Interaction.CtrlWheelZoom` | int | 1 | Ctrl+鼠标滚轮调整界面密度（TASK426）：1 = 上滚宽松/下滚紧凑，经既有 Spacing 留白栅格统一缩放并提示当前档位；0 = 回退旧行为（当普通滚轮滚动主视图）。 |
| `Interaction.ModeSwitchToast` | int | 1 | 权限模式切换即时轻提示（TASK427）：1 = 模式实际变化时 footer 通知「权限模式 · 名称」（询问/全放行/无人值守用高优先级）；0 = 静默仅更新 footer 模式指示。 |
| `KillRing.MaxSize` | int | 10 | 环容量（基准 KILL_RING_MAX_SIZE）。 |
| `Layout.MaxConversationWidth` | int | 120 | 超宽终端主对话列最大显示列数（TASK419，对齐 Codex tui.max_conversation_width）：终端列数大于该值时主区（消息、输入、页脚、对话框）限制到该宽度并水平居中，0 = 关闭保持全宽。 |
| `Markdown.Strikethrough` | int | 1 | Markdown 删除线 ~~text~~ 投影接通（TASK418）：1 = 接通，0 = 维持忽略。 |
| `Markdown.TaskListCheckboxes` | int | 1 | Markdown 任务列表复选框渲染（TASK418）：1 = ☐/☑/▶ 三态，0 = 普通列表前缀。 |
| `MarkdownMessageItem.BodyIndentCols` | int | 2 | Markdown 消息正文缩进列数 |
| `MarkdownMessageItem.MaxThinkingLines` | int | 200 | Markdown 思考内容最大行数 |
| `Message.UserHoverBackground` | int | 1 | 鼠标悬停用户消息行背景高亮（TASK418，UserMessageBackgroundHover 接线）：1 = 悬停变色，0 = 关闭。 |
| `Message.UserWrapLines` | int | 1 | 用户消息长文本/多行按显示列宽折行（TASK423 窄屏长文本收口）：1 = 保留换行并按主列宽度软折、续行缩进对齐；0 = 旧单行折叠换行+右缘裁剪。 |
| `MessageItems.MaxThinkingLines` | int | 200 | 消息项思考内容最大行数 |
| `MessageRenderer.DiffDimmedBackground` | int | 0 | diff 上下文行弱化底色（TASK418，DiffAddedDimmed/DiffRemovedDimmed 接线）：1 = 弱化底色，0 = 现状。 |
| `MessageRenderer.ToolBlinkIntervalMs` | int | 600 | 工具行状态圆点闪烁方波周期（毫秒） |
| `MessageRenderer.ToolIcons` | int | 0 | 工具调用行按工具类别显示图标前缀（TASK418）：1 = 图标，0 = 现有 ● 圆点。 |
| `ModelPicker.MaxVisible` | int | 10 | 最大可见条数（基准 visibleOptionCount=Math.min(10, n)）。 |
| `Motion.ReducedMotion` | int | 0 | 降低动态总开关（TASK427）：1 = 停止 spinner 帧动画/思考流光/工具状态闪烁/加载点动画，禁用逐字流式预览与输入框边框流光；0 = 保持原有动效。 |
| `PastedContentTracker.DefaultMaxVisibleLines` | int | 2 | 粘贴内容折叠默认可见行数 |
| `PastedContentTracker.PasteThreshold` | int | 800 | 粘贴折叠阈值（基准 PASTE_THRESHOLD = 800）。 |
| `PastedContentTracker.PreviewLength` | int | 1000 | 截断保留预览长度（基准 PREVIEW_LENGTH = 1000 — 前 500 + 后 500）。 |
| `PastedContentTracker.TruncationThreshold` | int | 10000 | 粘贴内容截断阈值（字符） |
| `Picker.FocusRowBackground` | int | 1 | 选择器焦点行整行背景条（TASK418，SelectionBg 色）：1 = 铺整行背景，0 = 仅前景色。 |
| `Picker.MatchBoldHighlight` | int | 1 | 选择器模糊匹配命中字符加粗高亮（TASK418，对齐 Claude Code 2.1.281）：1 = 命中字符加粗，0 = 整行同色。 |
| `PromptInputBox.BorderShimmer` | int | 1 | 输入框忙态边框流光（TASK418，PromptBorder↔PromptBorderShimmer 插值）：1 = 忙时流光，0 = 静态边框。 |
| `PromptInputBox.BorderShimmerPeriodMs` | int | 2000 | 输入框忙态边框流光往返周期（ms）。 |
| `PromptInputBox.ModeLabel` | int | 1 | 输入框模式标签与忙态占位提示（TASK418）：1 = 显示/启用，0 = 旧占位。 |
| `QuickOpenDialog.MaxResults` | int | 20 | 快速打开过滤结果上限 |
| `QuickOpenDialog.MaxVisible` | int | 8 | 可见行数（基准 QuickOpenDialog VISIBLE_RESULTS = 8）。 |
| `RawStdinPump.ChannelCapacity` | int | 256 | 键事件通道容量（键风暴缓冲上限 — FullMode=Wait 下 TryWrite 满返 false 走回退续投 路径，不丢键不阻塞；DropWrite 会静默吞键与本泵\\"满即停\\"语义相反，禁用）。 |
| `RawStdinPump.CommandCapacity` | int | 64 | 解析命令邮箱容量（读线程解码块 + 帧拍冲刷屏障；有界背压防无界增长）。 |
| `ReplNotifications.DefaultTimeoutMs` | long | 8000 | 默认显示时长（基准 DEFAULT_TIMEOUT_MS = 8000ms）。 |
| `ReplNotifications.PreemptHigh` | int | 1 | 通知高优先级抢占（TASK428）：1 = 状态变化类 High 通知立即抢占当前 Medium/Low 通知（原条目回队尾保留）；0 = 回退旧策略（High 入队尾等待当前到期）。 |
| `ReplNotifications.PriorityColor` | int | 1 | 页脚通知按优先级着色/加前缀符号（TASK418）：1 = 分级视觉，0 = 统一 dim。 |
| `ReplShell.BashDirectTimeoutMs` | long | 30000 | Bash 直通命令超时（毫秒） |
| `ReplShell.CtrlCCopySelection` | int | 1 | 存在文本选区时 Ctrl+C 优先复制选中文本并清选区（TASK415，对齐 Kimi Code 2.6 全屏 Ctrl-C 复制选区）：1 = 复制不打断回合，0 = 既有行为（任意键先清选区，ctrl+c 走打断/退出）。 |
| `ReplShell.EscInterruptConfirm` | int | 1 | 忙时按 Esc 是否需要双击确认才打断（1 首按提示再按一次才中断，0 单击即中断） |
| `ReplShell.EscapeDoubleClickWindowMs` | int | 800 | Esc 双击窗口时长（ms — 闲时双击清空输入的判定窗口；基准 useDoublePress DOUBLE_PRESS_TIMEOUT_MS=800）。 |
| `ReplShell.ExitConfirmWindowMs` | int | 800 | ctrl+d/ctrl+c 退出双击确认窗口时长（ms — 基准 useDoublePress DOUBLE_PRESS_TIMEOUT_MS=800 统一； 窗口内二次空输入按下才退出，通知提示与窗口同长自然到期清除）。 |
| `ReplShell.FindCommand` | int | 1 | TUI 本地命令 /find（TASK416，对齐 Kimi Code 2.9 会话内查找）：1 = 输入 /find [关键词] 进入详细转录并打开搜索栏（带关键词时直接跳到首个匹配），0 = 关闭（按普通文本提交给引擎）。 |
| `ReplShell.FollowUpSteer` | int | 0 | 忙时提交行为（TASK415，对齐 Kimi Code 2.7/2.11 Follow-up Steer）：1 = 忙中回车把普通文本注入当前运行回合（下一 step 开头生效、即时回显用户消息），0 = 既有排队等本轮结束语义。斜杠命令与带附件提交恒走排队。 |
| `ReplShell.GlobalSearchDebounceMs` | int | 300 | 原 repl/ReplShell.Dialogs.cs 常量 GlobalSearchDebounceMs |
| `ReplShell.ImageNotFoundNoticeMs` | long | 1000 | 剪贴板未找到图片提示停留时长（毫秒） |
| `ReplShell.MaxQueuedInputs` | int | 10 | 排队输入条数上限（守卫 — 狂敲防队列无限膨胀：满后新输入丢弃带反馈）。 |
| `ReplShell.ReloadTuiCommand` | int | 1 | TUI 本地命令 /reload-tui（TASK416，对齐 Kimi Code 2.12）：1 = 重新加载用户键位配置、清空 @ 文件补全索引并重读主题（含终端深浅色重新探测），0 = 关闭。 |
| `ReplShell.TerminalResumeGapMs` | long | 5000 | stdin 静默 gap 阈值（ms）— 超过即重断言终端模式（bracketed paste 等可能被外部重置）。 |
| `ReplShell.TickMs` | int | 50 | 动画 tick 周期（基准 spinner setInterval 50ms）。 |
| `ReplView.CompactRowsThreshold` | int | 24 | 小终端塌缩阈值（TASK066 F3 — 基准 PromptInputFooter.tsx:110 isShort = rows &lt; 24： 全屏 bottom slot flexShrink=0 每行挤占消息区，行数不足先丢可选行 — footer 附加行 （C# Row2 通知/告警/Token 警告 — 基准塌 StatusLine）+ spinner lastToolInfo 行 （ICompactAware 投影抑制）；工具进度域 rows &lt; N*9+7 塌缩在 Driver 侧既有实现 （ToolFoldingPolicy.ShouldCondense — AgentTool/UI.tsx:469-470 公式）。 rows ≥ 阈值零破坏走原路径。 |
| `ReplView.FoldStep` | int | 50 | 折叠推进步长（基准 MESSAGE_CAP_STEP=50 — 量化推进，减少每帧头部裁剪位移抖动）。 |
| `ReplView.JumpToBottomPill` | int | 1 | 滚离底部时消息区右下渲染可点击回底胶囊（Jump to bottom，对齐 Kimi Code 2.1；TASK428 起默认开启）：1 = 开启胶囊徽标（滚离底部且有可滚动历史时显示，未读数 > 0 追加条数，点击或既有 Ctrl+End 热键回底）；0 = 关闭，保持既有 footer 左侧纯文本 ScrollAwayHint 提示，渲染与行为逐字不变。 |
| `ReplView.ScrollIndicator` | int | 1 | 消息区滚动位置指示器（TASK427）：1 = 右侧留白 gutter 显示细轨 │ 与滑块 ┃（仅内容可滚动且右侧有留白时）；0 = 不显示。 |
| `ReplView.ScrollbarInteractive` | int | 1 | 滚动条交互（TASK428）：1 = 滚动指示器支持轨道点击翻页、滑块拖拽与 hover 高亮（需 ReplView.ScrollIndicator=1）；0 = 仅保留指示器绘制，不注册命中。 |
| `ReplView.VisibleItemLimit` | int | 200 | 渲染项数上限（超出触发头部折叠 — 基准 MAX_MESSAGES_WITHOUT_VIRTUALIZATION=200， 非虚拟化渲染内存守卫；被裁内容已滚入终端 scrollback 可回看）。 |
| `RipgrepSearcher.MaxCountPerFile` | int | 50 | 快速搜索每文件最大命中数 |
| `ScrollBox.DefaultOverscanRows` | int | 80 | 虚拟滚动默认预渲染行数 |
| `SelectionState.MultiClickDistance` | int | 1 | 多击判定距离窗（cell 容差）— 基准 MULTI_CLICK_DISTANCE（App.tsx:93）。 |
| `SelectionState.MultiClickTimeoutMs` | long | 500 | 多击判定时间窗（ms）— 基准 MULTI_CLICK_TIMEOUT_MS（App.tsx:92）。 |
| `SlashSuggester.AliasSubsequenceMinQueryLength` | int | 3 | 别名字序列匹配的最短查询长度 — 1~2 字符的别名字序列几乎命中所有命令 （TASK214 真机：输入 `/he` 由别名带出 /tasks（bashes）、/rewind（checkpoint）等无关项）。 命令名子序列不受此限（名字本身是强相关信号）。 |
| `Spacing.BannerBottomGap` | int | 1 | 启动 banner 底部留白行数（TASK422）：1 = 字标/信息列下方空 1 行再进入对话内容，0 = 旧高度。 |
| `Spacing.BlockGap` | int | 1 | 消息项之间额外空行数（TASK422）：1 = 每两项之间多留 1 行呼吸间距，0 = 旧紧贴节奏。 |
| `Spacing.DialogPaddingX` | int | 1 | 选择器/对话框（QuickOpen/SessionPicker/GlobalSearch/ModelPicker/HelpPanel）内部左右额外 padding 列数（TASK422）。 |
| `Spacing.InputGapY` | int | 1 | 输入框上下各新增的留白行数（TASK422）：上方叠加在既有 1 行间隔之上，下方插在输入框与补全列表/页脚之间；0 = 旧紧贴布局。 |
| `Spacing.InputPaddingX` | int | 1 | 输入框内部左右 padding 列数（TASK422）：提示符/文本距输入框左右缘的留白（圆角档另加边框侧列 1）。 |
| `Spacing.MarkdownBlockGap` | int | 1 | Markdown 顶层块间空行数（TASK422）：默认 1 与既有空 1 行一致，0 = 块间不空行。 |
| `Spacing.PageGutterX` | int | 2 | 主对话列左右留白列数（TASK422 留白/呼吸感专项）：消息/输入框/补全/面板/页脚共用同一主列栅格；0 = 旧全出血布局；窄屏（<60 列）自动退为至多 1 列、<24 列归零。 |
| `Spacing.SuggestionPaddingX` | int | 1 | 补全列表 SuggestionBox 内部左右 padding 列数（TASK422）：图标/名称/描述距列表左右缘的留白。 |
| `Spacing.SuggestionPaddingY` | int | 1 | 补全列表 SuggestionBox 上下 padding 行数（TASK422）：首行之上与末行（或溢出提示）之下各留空行。 |
| `Spinner.GlimmerFastMs` | int | 50 | requesting shimmer 步长 50ms。 |
| `Spinner.GlimmerMargin` | int | 10 | shimmer 窗口左右各延 10 列（进入/退出消息两侧的缓冲）。 |
| `Spinner.GlimmerSlowMs` | int | 200 | 非 requesting shimmer 步长 200ms。 |
| `Spinner.GlimmerTrail` | int | 20 | cycleLength = messageWidth + 20（一个完整往返周期宽度）。 |
| `Spinner.GlyphFrameMs` | int | 120 | glyph 帧周期 120ms（SpinnerAnimationRow: floor(time/120)）。 |
| `Spinner.MaxReasonChars` | int | 80 | 重试提示里追加的失败原因最大字符数（异常原文压单行后截断） |
| `Spinner.StallFadeMs` | double | 2000 | 停滞渐变时长：2s 内 0→1。 |
| `Spinner.StallSmoothRate` | double | 0.1 | 停滞平滑每步逼近比例（diff * 0.1）。 |
| `Spinner.StallSmoothStepMs` | int | 50 | 停滞平滑步长周期（每 50ms 步进一次）。 |
| `Spinner.StallThresholdMs` | double | 3000 | 停滞判定阈值：3s 无新 token。 |
| `SpinnerItem.BtwTipThresholdMs` | long | 30000 | /btw 提示阈值（基准 Spinner.tsx:258 — elapsed &gt; 30_000ms 且未用过 /btw）。 |
| `SpinnerItem.ClearTipThresholdMs` | long | 1800000 | /clear 提示阈值（基准 Spinner.tsx:257 — elapsed &gt; 1_800_000ms）。 |
| `SpinnerItem.ShowTokensAfterMs` | long | 30000 | 30s 后无需 verbose 也显示 timer/tokens（基准 SHOW_TOKENS_AFTER_MS）。 |
| `SpinnerItem.ThinkingAmberAfterMs` | int | 10000 | 思考态耗时达到该值后色阶转琥珀（ms，对齐 Claude Code spinner warms to amber after 10 seconds）。 |
| `SpinnerItem.ThinkingBareWidth` | int | 8 | 裸 \\"thinking\\" 宽度（缩退阈值，基准 THINKING_BARE_WIDTH）。 |
| `SpinnerItem.ThinkingDeepAfterMs` | int | 3000 | 思考态进入「思考更多中」档的时长阈值（ms）。 |
| `SpinnerItem.ThinkingDelayMs` | int | 3000 | 思考 shimmer 延迟（基准 THINKING_DELAY_MS）。 |
| `SpinnerItem.ThinkingGlowPeriodS` | double | 2 | 思考 shimmer 周期秒（基准 THINKING_GLOW_PERIOD_S）。 |
| `SpinnerItem.ThinkingLongAfterMs` | int | 15000 | 思考态进入「仍在思考」档的时长阈值（ms）。 |
| `SpinnerItem.ThinkingPhasePhrases` | int | 1 | 思考态渐进文案（TASK418，对齐 Claude Code still thinking / thinking more）：1 = 按时长换档，0 = 固定「思考中」。 |
| `StatusLine.BranchLookupEnabled` | int | 1 | statusline {branch} 是否启用宿主 git 分支探测（TASK418）：1 = 探测，0 = 不探测（{branch} 为空）。 |
| `SubagentGroup.MaxRecentActivities` | int | 3 | 活动日志环形容量（交互层 Step2 — 基准单代理折叠尾部窗口 3 条语义：最近 3 条 + \\"+N more\\"）。 |
| `SubagentGroup.MaxVisible` | int | 10 | 最大可见条数（对齐模型选择器 visibleOptionCount=Math.min(10, n) 先例；基准组内无截断靠虚拟化，本项目窗口为对等机制）。 |
| `Suggest.TypeIcons` | int | 1 | 斜杠命令/@ 文件补全类型图标列（TASK418，对齐 Claude Code @ autocomplete icons）：1 = 显示图标列，0 = 关闭。 |
| `SuggestionBox.MaxVisibleItems` | int | 6 | 可见条数上限（基准非全屏 maxVisibleItems = min(6, rows-3)，TUI 固定 6）。 |
| `TerminalTitleTracker.FrameIntervalMs` | int | 960 | 帧间隔 ms（基准 REPL.tsx:475 TITLE_ANIMATION_INTERVAL_MS = 960）。 |
| `ThemeSelection.AutoFollowTerminal` | int | 1 | 主题 auto 是否跟随终端深浅色（TASK416，对齐 Kimi Code 2.11）：1 = 启动时经 OSC 11 查询终端背景色并按亮度判定 light/dark（无应答回退按小时），0 = 仅按小时解析（6-18 点 light）。 |
| `ThemeSelection.BackgroundQueryTimeoutMs` | int | 250 | OSC 11 终端背景色查询超时毫秒（超时无应答回退按小时解析）。 |
| `ThinkingLifecycle.DurationDisplayMs` | long | 2000 | 时长展示窗口（基准 setTimeout(clear, 2000)）。 |
| `ThinkingLifecycle.MinThinkingDisplayMs` | long | 2000 | thinking 最短总展示时长（基准 2000ms）。 |
| `TokenUsageTracker.AutoCompactBufferTokens` | long | 13000 | 自动压缩缓冲（基准 AUTOCOMPACT_BUFFER_TOKENS = 13000 — limit 减得自动压缩触发线）。 |
| `TokenUsageTracker.WarningBufferTokens` | long | 20000 | 警告显示缓冲（基准 WARNING_THRESHOLD_BUFFER_TOKENS = 20000 — 触发线再减得显示阈值）。 |
| `ToolErrorJsonText.MaxDetails` | int | 3 | 工具错误 JSON 详情最多展示项数 |
| `ToolFoldingPolicy.EstimatedLinesPerTool` | int | 9 | 单工具渲染行数估值（小终端塌缩估算 — AgentTool/UI.tsx ESTIMATED_LINES_PER_TOOL）。 |
| `ToolFoldingPolicy.GroupConsecutive` | int | 1 | 连续同类工具调用聚合折叠开关（1=聚合，默认；0=逐项不聚合，每个工具调用独立成项 — 对齐 Kimi Code 2.6 /settings 折叠密度 / transcript ungrouped）。 |
| `ToolFoldingPolicy.MaxApiErrorChars` | int | 1000 | API 错误正文显示上限字符（TASK069-E4 — 对齐基准 AssistantTextMessage.tsx:19 MAX_API_ERROR_CHARS=1000：超限截断 + 展开引导，ctrl+o 进 transcript 看全文）。 |
| `ToolFoldingPolicy.MaxErrorRenderLines` | int | 10 | 错误结果块渲染行数上限（FallbackToolUseErrorMessage MAX_RENDERED_LINES=10 — 错误内容整体渲染为红块，超出截断并给展开引导）。 |
| `ToolFoldingPolicy.MaxToolOutputLines` | int | 3 | 工具输出折叠预览行数上限（Bash 结果形态） |
| `ToolFoldingPolicy.MaxWritePreviewLines` | int | 10 | Write 结果预览行数上限（FileWriteTool/UI.tsx MAX_LINES_TO_RENDER）。 |
| `ToolFoldingPolicy.MinHintDisplayMs` | int | 700 | 聚合 hint 最短展示时长 ms（CollapsedReadSearchContent.tsx MIN_HINT_DISPLAY_MS — 防快完成工具一帧闪过）。 |
| `ToolFoldingPolicy.TerminalBufferLines` | int | 7 | 终端缓冲行数（小终端塌缩估算的固定头部余量 — AgentTool/UI.tsx TERMINAL_BUFFER_LINES）。 |
| `ToolStreamingItem.LineCharLimit` | int | 200 | 单行输出字符截断上限（对齐 ToolResultSummaryLimit=200 显示截断先例 — 防单行 dump 刷宽）。 |
| `ToolTitleFormatter.MaxCommandDisplayChars` | int | 160 | 工具标题命令参数最大展示字符数 |
| `ToolTitleFormatter.MaxCommandDisplayLines` | int | 2 | 工具标题命令参数最大展示行数 |
| `TranscriptController.DefaultViewportHeight` | int | 24 | 默认视口行数（宿主设置前的占位 — 常见 24 行终端）。 |
| `TranscriptLines.MaxThinkingLines` | int | 200 | 转录层思考内容最大行数 |
| `Typography.BoldEmphasis` | int | 1 | 粗体强调层（TASK426）：栏目名、工具名、表头、选中项、用户指针等主标签加粗；0 = 不加粗（其余层级保持）。 |
| `Typography.DimSecondary` | int | 1 | 次要信息压暗层（TASK426）：副标题、元数据、说明、页脚提示、表头辅助等 dim；0 = 不压暗。 |
| `Typography.DisplayTitles` | int | 1 | 展示标题强调（TASK426）：1 = Banner 品牌名与 Markdown H1 使用品牌主色 Claude + 粗体；0 = 回退默认前景（不伪造字号）。 |
| `Typography.HeadingScale` | int | 1 | Markdown 标题分级（TASK426）：1 = H1/H2/H3/H4+ 区分品牌色+粗体+下划线 / Suggestion+粗体 / 粗体 / 粗体+暗淡；0 = 回退旧 h1 三修饰、h2+ 仅粗体。 |
| `Typography.Hierarchy` | int | 1 | TUI 排版层级总开关（TASK426）：基于 ANSI 粗体/暗淡/斜体/语义色/下划线建立标题>正文>辅助>提示层次；0 = 全部回退 TASK423 旧样式（不改变文本/宽度）。 |
| `Typography.ItalicAccent` | int | 1 | 斜体辅助层（TASK426）：思考态、引用/注释、占位提示等 italic（可与 dim 叠加）；0 = 不使用斜体。 |
| `UiStateController.NoPromptNoticeMs` | long | 3000 | 未注入提示词时提示停留时长（毫秒） |
| `UserMessageTruncator.HeadChars` | int | 2500 | 用户消息截断保留头部字符数 |
| `UserMessageTruncator.MaxDisplayChars` | int | 10000 | 显示字符上限（基准 MAX_DISPLAY_CHARS）。 |
| `UserMessageTruncator.TailChars` | int | 2500 | 用户消息截断保留尾部字符数 |
| `Vim.CursorShape` | int | 0 | Vim 模式终端光标形状切换开关（0=关闭，默认，零序列发射；1=开启：NORMAL 稳定块状 DECSCUSR 2 q、INSERT 稳定竖线 DECSCUSR 6 q，退出复位 DECSCUSR 0 q — 对齐 Codex 0.180 steady block/bar）。 |
| `WheelSpeedTracker.AccelMax` | double | 6 | 加速度上限 — 基准 WHEEL_ACCEL_MAX（ScrollKeybindingHandler.tsx:49）； 有效 cap = max(本值, base×2)（:262 — 高 base 旋钮时上限随之上抬）。 |
| `WheelSpeedTracker.AccelStep` | double | 0.3 | 窗内乘数步进 — 基准 WHEEL_ACCEL_STEP（ScrollKeybindingHandler.tsx:48）： 浮点累积（非整数计数），返回时 floor。 |
| `WheelSpeedTracker.AccelWindowMs` | long | 40 | 加速度判定窗（ms）— 基准 WHEEL_ACCEL_WINDOW_MS（ScrollKeybindingHandler.tsx:47）： 间隔 ≤ 窗的连续事件 ramp；基准 :259 gap &gt; 窗才重置（gap=40 恰在窗内）。 |
| `WheelSpeedTracker.BounceGapMaxMs` | long | 200 | 弹跳判定窗（ms）— 基准 WHEEL_BOUNCE_GAP_MAX_MS（ScrollKeybindingHandler.tsx:65）： 翻转事件挂起后，翻回原方向事件须在 ≤ 窗内到达才算编码器弹跳（翻转+翻回的 噪声模式）；超窗按真翻转提交重置。磨损/廉价光电编码器快速旋转时发反向 假刻度（实测 28% 事件率 :51-54），模式恒为翻转后翻回。 |
| `Workspace.MaxImageBytes` | int | 8388608 | 工作区图片预览文件大小上限（字节，8 MB） |
| `Workspace.MaxTabs` | int | 8 | 工作区最大标签页数 |
| `Workspace.MaxTextBytes` | int | 1048576 | 工作区文本/代码预览文件大小上限（字节，1 MB） |
| `Workspace.MaxTranscriptActivities` | int | 200 | 子代理转录快照每个代理保留的最大活动条数（裁剪最旧） |
| `Workspace.MinTotalCols` | int | 72 | 工作区分栏最小总列数（低于此宽度不分栏，80 列标准终端可开） |
| `Workspace.PngMaxDimension` | int | 4096 | 工作区 PNG 解码支持的最大宽/高像素 |
| `Workspace.SeparatorWidth` | int | 1 | 工作区与主对话之间分隔列宽度 |
| `Zoom.DensityLevel` | int | 0 | 界面密度基准档位（TASK426，-2..2）：0 = 标准；Ctrl+滚轮在当前基准上会话级步进（不修改本参数/不落盘）。 |
