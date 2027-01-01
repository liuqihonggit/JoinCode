# 环境变量全表

> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，**不要手改**；改命令/参数请改源码特性后重新生成。

源码中真实读取的环境变量共 **276** 个（`Environment.GetEnvironmentVariable` 调用点 + `[CliOption(EnvVar=...)]` 映射，含常量间接引用）。文档里出现本表没有的变量即为陈旧声明。

分类/受众/说明来自 [`resources/config/env_catalog.yaml`](../../resources/config/env_catalog.yaml)，读取点由本脚本从源码扫描；新增或删除读取点须同步词典（`Verify-EnvCatalog.py` 门禁）。受众口径：用户可调 / 诊断排障 / 内部集成 / 测试专用。

| 变量 | 分类 | 受众 | 说明 | 读取点 |
|---|---|---|---|---|
| `CLAUDE_CODE_DISABLE_TERMINAL_TITLE` | 界面与终端 | 用户 | 兼容 Claude Code：禁用终端标题更新。 | `modules/apps/native_tui_host/Program.cs` |
| `CLAUDE_CODE_SCROLL_SPEED` | 界面与终端 | 用户 | 兼容 Claude Code：终端滚动速度倍率。 | `modules/apps/native_tui_host/Program.cs` |
| `CLAUDE_CODE_UNATTENDED_RETRY` | 运行时与会话 | 用户 | 兼容 Claude Code：无人值守模式的重试开关。 | `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_ABSOLUTE_TIMEOUT_SECONDS` | 运行时与会话 | 用户 | 单次运行的绝对超时秒数。 | `modules/composition/composition/dependency_injection/core/CoreParts.cs` |
| `JCC_AGENT_CWD` | 运行时与会话 | 内部 | Shell 工具注入子进程的有效会话工作目录，供动态 CLI 定位会话级 spool。 | `modules/apps/cli/core/commands/core/DynamicToolCliCommand.cs` |
| `JCC_AGENT_ROLE` | 运行时与会话 | 内部 | 当前会话的代理角色标识（主代理/子代理等）。 | `modules/apps/engine/adapters/SessionController.Processing.cs`, `modules/cognition/brain_context_services/chat/core/TranscriptPersistMiddleware.cs` |
| `JCC_ALLOW_DIRECT_FALLBACK` | 运行时与会话 | 内部 | 允许引擎在装配失败时走直接回退路径。 | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs` |
| `JCC_ALLOW_NESTED_LAUNCH` | 运行时与会话 | 内部 | 允许在已有 JCC 进程内再次启动（嵌套启动）。 | `modules/apps/cli/core/commands/core/Program.cs` |
| `JCC_ALLOW_UNSANDBOXED` | 沙箱与安全 | 用户 | 允许 Shell 工具在未沙箱模式下执行。 | `modules/cognition/hands_shell/shell/handlers/tool_handlers/ShellToolBase.cs` |
| `JCC_ANN_TYPE` | 代码索引与感知 | 内部 | 代码索引使用的近似最近邻检索类型。 | `modules/perception/code_index/indexing/CodeIndexHyperParams.cs` |
| `JCC_API_BASE_URL` | 模型与供应商 | 用户 | LLM API 基础地址覆盖。 | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_API_TIMEOUT_MS` | 模型与供应商 | 用户 | 单次 LLM API 请求超时毫秒数。 | `modules/apps/engine/adapters/SessionController.Processing.cs` |
| `JCC_API_VERSION` | 模型与供应商 | 用户 | LLM API 版本号。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_APP_DATA_FOLDER` | 路径与文件 | 用户 | JCC 应用数据根目录覆盖（默认 ~/.jcc）。 | `modules/services/bridge/core/runtime/ConcurrentSession.cs`, `modules/services/bridge/core/services/BridgePointer.cs`, `modules/tools/cli_nodes/groups/tools/private/ToolSkillCommands.cs` 等 4 处 |
| `JCC_ASSISTANT_MODE` | 运行时与会话 | 用户 | 助手模式（默认/规划等交互模式）。 | `modules/apps/engine/services/user_experience/AssistantModeService.cs`, `modules/composition/composition_tests/commands/AssistantCommandTest.cs` |
| `JCC_AUTO_MODE_GATE_ENABLED` | 安全与权限 | 用户 | 自动模式下启用规划审批门禁。 | `modules/cognition/brain_planning/planning/planning2/PlanModeManager.Steps.cs` |
| `JCC_BACKGROUND_DRAIN_MS` | 运行时与会话 | 用户 | 非交互模式退出前等待后台任务排空的毫秒数。 | `modules/apps/cli/entry/runners/NonInteractiveModeRunner.cs` |
| `JCC_BASH_AST_ESCALATE` | 沙箱与安全 | 诊断 | Bash AST 风险升级开关（诊断/验证用）。 | `modules/guard/guard_security/services/bash_validation/BashAstRiskEscalator.cs`, `modules/guard/guard_security_tests/defense/BashAstEscalationTests.cs` |
| `JCC_BRIDGE_MIN_VERSION` | 桥接与传输 | 内部 | 桥接协议最低版本要求。 | `modules/services/bridge_config/V2BridgeConfig.cs` |
| `JCC_BRIDGE_MODE` | 桥接与传输 | 内部 | 桥接运行模式选择。 | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_BRIDGE_SESSION_INGRESS_URL` | 桥接与传输 | 用户 | 桥接会话入口地址。 | `modules/services/bridge/session/main/core/BridgeMain.Helpers.cs`, `modules/services/bridge/session/main/core/BridgeRunOrchestrator.cs`, `modules/services/bridge/transport/shared/BridgeInit.cs` |
| `JCC_BRIDGE_USE_CCR_V2` | 桥接与传输 | 内部 | 桥接注册走 CCR v2 扩散层。 | `modules/services/bridge/core/runtime/BridgeRuntimeGate.cs`, `modules/services/bridge/session/main/pipeline/middleware/WorkCcrV2RegisterMiddleware.cs` |
| `JCC_BRIEF` | 测试与故障注入 | 测试 | Brief 命令测试用环境变量开关。 | `modules/composition/composition_tests/commands/BriefCommandTest.cs` |
| `JCC_BROWSER_AUTOMATION` | 工具与外围 | 用户 | 启用浏览器自动化能力装配。 | `modules/composition/composition/dependency_injection/core/ServiceRegistration.CoreServices.cs` |
| `JCC_CAPABILITIES_DIR` | 路径与文件 | 用户 | 能力清单外部目录覆盖。 | `modules/apps/engine/app/modules/CapabilityManifest.cs` |
| `JCC_CLARIFICATION_ARCHITECTURE_ADVICE` | 运行时与会话 | 用户 | 澄清追加调研现状/架构建议/用法倒推验收/回答自明四段（默认启用；挂在 JCC_UNIFIED_CLARIFICATION 下，关闭保持 TASK368 契约不变，TASK369）。 | `modules/composition/composition_tests/ai/ClarificationPromptBuilderTests.cs` |
| `JCC_CLARIFICATION_PATH_DIAGRAM` | 运行时与会话 | 用户 | 澄清总结附实现路径图（默认启用；挂在 UnifiedClarification 下，关闭只保留统一澄清问答不出图，TASK368）。 | `modules/composition/composition_tests/ai/ClarificationPromptBuilderTests.cs` |
| `JCC_CLI_AUDIT_LOG` | 测试与故障注入 | 测试 | CLI 授权审计日志测试用路径。 | `modules/abstractions/abstractions_primitives_tools_tests/CliAuthorizationBrokerTests.cs` |
| `JCC_CLI_AUTH_PIPE` | 认证与权限 | 内部 | CLI 宿主授权管道标识。 | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliBaseToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliHostToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolAuthorizationClient.cs` 等 8 处 |
| `JCC_CLI_AUTH_TOKEN` | 认证与权限 | 内部 | CLI 宿主授权令牌（敏感，勿记录）。 | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliBaseToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliHostToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolAuthorizationClient.cs` 等 5 处 |
| `JCC_CLI_TOOLS_DIR` | 路径与文件 | 用户 | CLI 工具可执行文件目录。 | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/CliGroupLocator.cs`, `modules/apps/cli/core/commands/core/CliToolCommand.cs` |
| `JCC_CLI_TUNING_PARAMS` | 模型与供应商 | 用户 | CLI 模型参数总开关（默认关闭；开启后 --effort / --verbosity / --reasoning-summary 生效）。 | `modules/composition/composition_tests/dependency_injection/CliModelParamsTests.cs` |
| `JCC_CLI_TUNING_SUMMARY` | 模型与供应商 | 用户 | CLI 模型参数-推理摘要子开关（默认启用；挂在 JCC_CLI_TUNING_PARAMS 下，开启时 --reasoning-summary 生效）。 | `modules/composition/composition_tests/dependency_injection/CliModelParamsTests.cs` |
| `JCC_CLOCK_MODE` | 运行时与会话 | 诊断 | 时钟服务模式（真实/可替换时钟）。 | `modules/abstractions/infrastructure/time/ClockServiceFactory.cs` |
| `JCC_CLUSTER_MAX_CONCURRENCY` | 运行时与会话 | 用户 | 集群/子任务最大并发数。 | `modules/abstractions/abstractions_primitives_models/src/models_agent/agent/cluster/ClusterExecutionOptions.cs` |
| `JCC_CLUSTER_TIMEOUT_SECONDS` | 运行时与会话 | 用户 | 集群执行超时秒数。 | `modules/abstractions/abstractions_primitives_models/src/models_agent/agent/cluster/ClusterExecutionOptions.cs` |
| `JCC_CMD_PATH` | 工具与外围 | 用户 | Windows cmd 可执行文件路径覆盖。 | `modules/cognition/hands_shell/system_actuator/instances/CmdSystemActuator.cs` |
| `JCC_CODE_EXECUTION_MAX_MEMORY` | 沙箱与安全 | 用户 | 代码执行沙箱最大内存限制。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_CODE_EXECUTION_TIMEOUT` | 沙箱与安全 | 用户 | 代码执行超时限制（秒）。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_COMPOSER_UNDO_ATTACHMENTS` | 工具与外围 | 用户 | 输入区撤销重做-附件恢复子开关（默认启用；挂在 JCC_COMPOSER_UNDO_REDO 下，开启时撤销/重做同步恢复图片附件列表与编号）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_COMPOSER_UNDO_REDO` | 工具与外围 | 用户 | 提示词输入区撤销重做总开关（默认关闭；开启后非 Vim 输入区 Ctrl+Shift+Z 重做，撤销/重做可恢复大段粘贴登记与图片附件，对齐 Codex 0.171）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_CONFIG_LIST_FOLD` | 工具与外围 | 用户 | /config list「已知配置项」分组折叠密度（默认关闭；开启后按键前缀分组汇总、默认只列已设置键，/config list all 展开完整清单）。 | `modules/composition/composition_tests/config_fold/ConfigListFoldCommandTests.cs` |
| `JCC_CONFIG_LIST_FOLD_HINT` | 工具与外围 | 用户 | /config list 分组折叠视图「查看完整清单: /config list all」提示行子开关（挂在 JCC_CONFIG_LIST_FOLD 下，默认启用；关闭时分组视图不输出该提示行）。 | `modules/composition/composition_tests/config_fold/ConfigListFoldCommandTests.cs` |
| `JCC_CONSOLE_MODE` | 界面与终端 | 诊断 | 控制台输出实现选择（诊断用）。 | `modules/abstractions/infrastructure/io/console/ConsoleOutputFactory.cs` |
| `JCC_COORDINATOR_MODE` | 运行时与会话 | 内部 | 协调器模式开关（多代理编排）。 | `modules/cognition/prompts/core/SystemPromptProviderOptions.cs`, `modules/llm/agents_services_support/AgentRoleProfileRegistry.cs` |
| `JCC_CUSTOM_MODEL_OPTION` | 模型与供应商 | 用户 | 自定义模型选项标识（模型目录覆盖）。 | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_CUSTOM_MODEL_OPTION_DESCRIPTION` | 模型与供应商 | 用户 | 自定义模型选项说明文字。 | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_CUSTOM_MODEL_OPTION_NAME` | 模型与供应商 | 用户 | 自定义模型选项显示名。 | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_CUSTOM_VENDOR` | 模型与供应商 | 用户 | 自定义供应商总开关（默认启用；关闭隐藏 TUI/GUI 的自定义供应商入口与命令）。 | `modules/composition/composition_tests/commands_wave123/VendorCommandTest.cs` |
| `JCC_CUSTOM_VENDOR_TEST` | 模型与供应商 | 用户 | 自定义供应商连接测试子开关（默认启用；挂在 JCC_CUSTOM_VENDOR 下，关闭后保存可用但不发起探测）。 | `modules/composition/composition_tests/commands_wave123/VendorCommandTest.cs` |
| `JCC_DEBUGLOG` | 遥测与诊断 | 诊断 | 启用调试日志输出。 | `modules/apps/cli/core/services/CliArg.cs` |
| `JCC_DEBUG_TIMING` | 遥测与诊断 | 诊断 | 输出阶段耗时统计（PerfTimer）。 | `modules/abstractions/abstractions_utils/core/misc/PerfTimer.cs` |
| `JCC_DIAG_TARGET` | 遥测与诊断 | 诊断 | 诊断日志目标通道选择。 | `modules/abstractions/abstractions_utils/diagnostics/Diag.cs` |
| `JCC_DISABLE_RETRY` | 运行时与会话 | 用户 | 关闭请求/操作自动重试。 | `modules/cognition/brain_other_tests/query/core/QueryEngineTests.cs`, `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ExecutionSettings.cs`, `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_DISABLE_STREAMING_FALLBACK` | 模型与供应商 | 诊断 | 关闭流式失败后的非流式回退。 | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs`, `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_DI_TRACE` | 遥测与诊断 | 诊断 | 启用依赖注入解析追踪。 | `modules/abstractions/abstractions_utils/diagnostics/Diag.cs` |
| `JCC_DOCTOR_VERBOSE` | 遥测与诊断 | 诊断 | 让 /doctor 输出包含参数 key 与来源等详细信息。 | `modules/composition/slash/guard/config/DoctorCommand.cs` |
| `JCC_DTOT_DIR` | 推理与 D-ToT | 用户 | D-ToT 外部状态机/策略目录覆盖（同名覆盖内嵌 yml）。 | `modules/cognition/brain_query/query2/dtot/DToTGraphLoader.cs` |
| `JCC_DTOT_STATE_DIR` | 推理与 D-ToT | 用户 | D-ToT 状态快照目录覆盖（默认会话目录下 dtot/）。 | `modules/cognition/brain_query/query2/dtot/DToTStateStore.cs` |
| `JCC_DUMP_MESSAGES` | 遥测与诊断 | 诊断 | 转储中间消息供排障。 | `modules/cognition/brain_context_services/chat/core/MessageDumpMiddleware.cs`, `modules/cognition/brain_context_services/context/ChatFileContextService.cs`, `modules/cognition/brain_context_tests/context/ChatFileContextServiceDumpTests.cs` |
| `JCC_EAGER_TOOL_REGISTRATION` | 工具与外围 | 内部 | 启动时预注册 MCP/工具，而非延迟注册。 | `modules/composition/composition/dependency_injection/infrastructure/McpParts.cs` |
| `JCC_EFFORT_LEVEL` | 模型与供应商 | 用户 | 推理努力级别（low/medium/high/max/xhigh/auto/unset），可由 --effort 注入。 | `modules/abstractions/abstractions_primitives_configuration/src/llm/CliModelParamEnv.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/composition/slash/ai/model/EffortCommand.cs` |
| `JCC_EMBEDDING_BACKEND` | 代码索引与感知 | 用户 | 代码索引嵌入后端选择。 | `modules/perception/code_index/indexing/CodeIndexHyperParams.cs` |
| `JCC_ENABLE_OAUTH` | 认证与权限 | 用户 | 启用 OAuth 认证流程。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_ENABLE_STREAM_WATCHDOG` | 模型与供应商 | 诊断 | 启用流式响应空闲看门狗。 | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_ENDPOINT` | 模型与供应商 | 用户 | LLM 服务端点地址。 | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs`, `modules/cognition/hands/network/RemoteTriggerService.cs`, `modules/composition/composition_tests/commands_wave123/VendorCommandTest.cs` 等 8 处 |
| `JCC_ENTRYPOINT` | 桥接与传输 | 内部 | 桥接会话入口类型标识。 | `modules/services/bridge/core/runtime/ConcurrentSession.cs` |
| `JCC_EVAL_BUILDER` | 工具与外围 | 用户 | 审查评测构建总开关（默认关闭；开启后 /eval-builder 在历史 PR 上对比 REVIEW.md 改动前后的 /review 结果，对齐 Claude Code 2.1.347）。 | `modules/composition/composition_tests/review/EvalBuilderCommandTest.cs` |
| `JCC_EVAL_BUILDER_BASELINE` | 工具与外围 | 用户 | 审查评测-基线 REVIEW.md 子开关（默认启用；挂在 JCC_EVAL_BUILDER 下，关闭时 /eval-builder 不把仓库根 REVIEW.md 注入提示词）。 | `modules/composition/composition_tests/review/EvalBuilderCommandTest.cs` |
| `JCC_EVAL_BUILDER_HISTORY` | 工具与外围 | 用户 | 审查评测-历史 PR 采样子开关（默认启用；挂在 JCC_EVAL_BUILDER 下，关闭时 /eval-builder 不调用 gh 采样历史 PR）。 | `modules/composition/composition_tests/review/EvalBuilderCommandTest.cs` |
| `JCC_EXEC_PATH` | 桥接与传输 | 用户 | 桥接命令使用的 JCC 可执行文件路径。 | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_EXPERIENCE_ADOPT` | 运行时与会话 | 内部 | 启动期采纳的经验 cue（经验库实验）。 | `modules/composition/composition/improvement/ImprovementStore.cs` |
| `JCC_FAULT_AT` | 测试与故障注入 | 测试 | 故障注入点名称（测试专用）。 | `modules/abstractions/abstractions_primitives_attributes/src/parts/FaultInjection.cs` |
| `JCC_FILE_SYSTEM_MODE` | 路径与文件 | 诊断 | 文件系统服务实现模式（诊断用）。 | `modules/abstractions/infrastructure/io/file_system/FileSystemFactory.cs` |
| `JCC_FORCE_TERMINAL` | 界面与终端 | 诊断 | 强制按终端环境处理（测试/诊断）。 | `modules/abstractions/infrastructure/utils/services/TestEnvironmentDetector.cs` |
| `JCC_FORCE_TTY` | 界面与终端 | 诊断 | 强制启用 TTY 交互路径。 | `modules/apps/native_tui_host/Program.cs` |
| `JCC_GH_DEBUG` | 工具与外围 | 诊断 | GitHub CLI 桥接调试输出。 | `modules/tools/gh/GhHost.cs` |
| `JCC_GH_NO_RANGE` | 工具与外围 | 诊断 | 禁用 gh 日志 Range 分段请求。 | `modules/tools/gh/GhHost.cs` |
| `JCC_GH_PROGRESS` | 工具与外围 | 用户 | gh 长任务进度输出开关。 | `modules/tools/gh/GhSubCommand.cs` |
| `JCC_GITEA_API_BASE` | 工具与外围 | 用户 | Gitea API 基础地址覆盖。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GITHUB_API_BASE` | 工具与外围 | 用户 | GitHub API 基础地址覆盖。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GITHUB_API_FALLBACK_URLS` | 工具与外围 | 用户 | GitHub API 备用地址列表（逗号分隔）。 | `modules/tools/github_client/GitHubApiClient.Routing.cs` |
| `JCC_GITHUB_API_URL` | 工具与外围 | 用户 | GitHub API 请求地址覆盖。 | `modules/tools/github_client/GitHubApiClient.cs` |
| `JCC_GITHUB_HOST` | 工具与外围 | 用户 | GitHub 主机名覆盖（企业实例）。 | `modules/tools/github_client/GitHubApiClient.Transfers.cs` |
| `JCC_GITHUB_TOKEN` | 工具与外围 | 用户 | GitHub 访问令牌（敏感，勿记录）。 | `modules/tools/github_client/GitHubApiClient.Auth.cs`, `modules/tools/legacy_process_tool_handlers/src/cognition/hands_core/tool_handlers/dev_tools/handlers/GitToolHandlers.cs` |
| `JCC_GITHUB_UPLOADS_URL` | 工具与外围 | 用户 | GitHub 上传接口地址覆盖。 | `modules/tools/github_client/GitHubApiClient.Transfers.cs` |
| `JCC_GITLAB_API_BASE` | 工具与外围 | 用户 | GitLab API 基础地址覆盖。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GIT_BASH_PATH` | 工具与外围 | 用户 | Git Bash 可执行文件路径覆盖。 | `modules/cognition/hands_shell/system_actuator/instances/BashSystemActuator.cs` |
| `JCC_HOOK_FAILURE_BLOCK` | 工具与外围 | 用户 | 钩子失败阻断总开关（默认关闭；开启后声明了 onFailure: block 的钩子执行失败时升格为阻断，拒绝本次工具执行，对齐 Codex 0.173 / Claude Code 2.1.317）。 | `modules/guard/guard_hooks_tests/execution/core/HookFailureBlockingTests.cs` |
| `JCC_HOOK_FAILURE_BLOCK_DETAIL` | 工具与外围 | 用户 | 钩子失败阻断-详情子开关（默认启用；挂在 JCC_HOOK_FAILURE_BLOCK 下，开启时阻断消息带钩子显示名与原始失败原因，关闭时用固定短文案）。 | `modules/guard/guard_hooks_tests/execution/core/HookFailureBlockingTests.cs` |
| `JCC_HTTP_MODE` | 网络与传输 | 诊断 | HTTP 客户端实现模式（诊断/测试）。 | `modules/abstractions/infrastructure_http/HttpClientProviderFactory.cs`, `modules/mcp/mcp_tests/auth/McpAuthFallbackTests.cs` |
| `JCC_IMPROVEMENT_FILE` | 路径与文件 | 用户 | 经验库 JSONL 文件路径覆盖。 | `modules/apps/cli/core/commands/core/ExperienceCommand.cs`, `modules/composition/composition/improvement/ImprovementStore.cs` |
| `JCC_INTERRUPT_HOOK` | 运行时与会话 | 用户 | 回合中断 Hook 总开关（默认关闭；开启后回合被取消时派发 Interrupt hook 事件，对齐 Claude Code 2.1.335）。 | `modules/guard/guard_hooks_tests/lifecycle/InterruptHookManagerTests.cs` |
| `JCC_INTERRUPT_HOOK_REASON` | 运行时与会话 | 用户 | 回合中断 Hook-来源子开关（默认启用；挂在 JCC_INTERRUPT_HOOK 下，关闭时载荷只含 sessionId 不带 source/reason）。 | `modules/guard/guard_hooks_tests/lifecycle/InterruptHookManagerTests.cs` |
| `JCC_LANGUAGE` | 界面与终端 | 用户 | 界面语言（zh/en）。 | `modules/abstractions/abstractions_utils/core/misc/LocalLanguageDetector.cs`, `modules/perception/vision_tests/tool_handlers/LocalLanguageDetectorTests.cs` |
| `JCC_LOGIN_GUIDE` | 界面与终端 | 用户 | 人性化登录引导总开关（默认启用；关闭回退原 /login 与无引导面板）。 | `modules/composition/composition_tests/commands_wave123/LoginCommandTest.cs` |
| `JCC_LOG_LEVEL` | 遥测与诊断 | 用户 | 日志级别（如 debug/info/warn/error）。 | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs` |
| `JCC_LSP_REQUEST_TIMEOUT_SECONDS` | 工具与外围 | 用户 | LSP 请求超时秒数。 | `modules/tools/cli_nodes/groups/code/private/LspConnection.cs` |
| `JCC_MANAGED_CUSTOM_HEADERS` | 运行时与会话 | 用户 | 企业托管设置-动态请求头子开关（默认启用；挂在 JCC_MANAGED_POLICY_SETTINGS 下，开启时每请求执行 customHeadersHelper 注入 HTTP 请求头）。 | `modules/composition/composition_tests/ux/ManagedPolicyFeatureFlagsTest.cs`, `modules/guard/guard_config_tests/configuration/core/ConfigLoaderTests.cs` |
| `JCC_MANAGED_LOCKED_EFFORT` | 运行时与会话 | 用户 | 企业托管设置-锁定推理力度子开关（默认启用；挂在 JCC_MANAGED_POLICY_SETTINGS 下，开启时 lockedEffortLevel 锁定 /effort 与自动化覆盖）。 | `modules/composition/composition_tests/ux/ManagedPolicyFeatureFlagsTest.cs`, `modules/guard/guard_config_tests/configuration/core/ConfigLoaderTests.cs` |
| `JCC_MANAGED_POLICY_SETTINGS` | 运行时与会话 | 用户 | 企业托管设置总开关（默认关闭；开启后读取 managed-settings 的 customHeadersHelper 与 lockedEffortLevel 策略，对齐 Claude Code 2.1.340/2.1.341）。 | `modules/composition/composition_tests/ux/ManagedPolicyFeatureFlagsTest.cs`, `modules/guard/guard_config_tests/configuration/core/ConfigLoaderTests.cs` |
| `JCC_MAX_OUTPUT_CHARS` | 运行时与会话 | 用户 | 单次文本输出字符上限（内容替换阈值）。 | `modules/abstractions/abstractions_primitives_models/src/models_chat/chat/ContentReplacementConstants.cs`, `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` |
| `JCC_MCP_ADD_WEB` | 工具与外围 | 用户 | MCP add --web 总开关（默认关闭；开启后 /mcp add <name> <url> --web 按远端 web 连接器添加，对齐 Claude Code 2.1.335）。 | `modules/composition/composition_tests/commands_wave123/McpCommandTest.cs` |
| `JCC_MCP_ADD_WEB_AUTO` | 工具与外围 | 用户 | MCP add --web 自动 http 传输子开关（默认启用；挂在 JCC_MCP_ADD_WEB 下，关闭时不自动补 -t http）。 | `modules/composition/composition_tests/commands_wave123/McpCommandTest.cs` |
| `JCC_MCP_ADD_WEB_CHECK` | 工具与外围 | 用户 | MCP add --web 地址校验子开关（默认启用；挂在 JCC_MCP_ADD_WEB 下，关闭时不校验地址与 stdio 冲突）。 | `modules/composition/composition_tests/commands_wave123/McpCommandTest.cs` |
| `JCC_MCP_EVENTS` | 工具与外围 | 用户 | MCP 事件订阅总开关（默认关闭；开启后 /mcp events 可列事件与订阅 webhook，MCP Events 扩展 SEP-3415，对齐 Claude Code 2.1.349）。 | `modules/composition/composition_tests/commands_wave123/McpCommandTest.cs`, `modules/mcp/mcp_tests/core/pure/McpEventsAuthTests.cs` |
| `JCC_MCP_EVENTS_SUBSCRIBE` | 工具与外围 | 用户 | MCP 事件订阅-订阅子开关（默认启用；挂在 JCC_MCP_EVENTS 下，关闭时 /mcp events 只能列事件定义不能发起订阅）。 | `modules/composition/composition_tests/commands_wave123/McpCommandTest.cs`, `modules/mcp/mcp_tests/core/pure/McpEventsAuthTests.cs` |
| `JCC_MCP_REGISTRY_URL` | 工具与外围 | 用户 | MCP 注册表地址。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_MCP_SERVER_SKILLS` | 工具与外围 | 用户 | MCP 服务器技能总开关（默认关闭；开启后 /skills 列出 MCP 服务器经 skills/list 发布的技能，名称 server:skill，对齐 Claude Code 2.1.332）。 | `modules/composition/composition_tests/commands/SkillsCommandTest.cs`, `modules/mcp/mcp_tests/core/pure/McpServerSkillsTests.cs` |
| `JCC_MCP_SERVER_SKILLS_READ` | 工具与外围 | 用户 | MCP 服务器技能-读取子开关（默认启用；挂在 JCC_MCP_SERVER_SKILLS 下，开启时读取 skill://…/SKILL.md 并校验 sha256 摘要，关闭时只按 skills/list 展示名称与描述）。 | `modules/composition/composition_tests/commands/SkillsCommandTest.cs`, `modules/mcp/mcp_tests/core/pure/McpServerSkillsTests.cs` |
| `JCC_MCP_SIGN_IN_PROMPT` | 工具与外围 | 用户 | MCP 工具调用认证提示总开关（默认关闭；开启后 tools/call 返回认证挑战时给出可操作的登录提示，对齐 Claude Code 2.1.349）。 | `modules/mcp/mcp_tests/core/pure/McpEventsAuthTests.cs` |
| `JCC_MCP_SIGN_IN_PROMPT_HINT` | 工具与外围 | 用户 | MCP 工具调用认证提示-文案子开关（默认启用；挂在 JCC_MCP_SIGN_IN_PROMPT 下，关闭时认证挑战按普通错误结果返回）。 | `modules/mcp/mcp_tests/core/pure/McpEventsAuthTests.cs` |
| `JCC_MCP_TASKS` | 工具与外围 | 用户 | MCP 长时任务总开关（默认关闭；开启后 initialize 声明 tasks 能力，tools/call 返回任务时轮询 tasks/get → tasks/result，对齐 Claude Code MCP tasks）。 | `modules/mcp/mcp_tests/core/pure/McpTaskFollowTests.cs` |
| `JCC_MCP_TASKS_CAPABILITY` | 工具与外围 | 用户 | MCP 长时任务-能力声明子开关（默认启用；挂在 JCC_MCP_TASKS 下，关闭时 initialize 不声明 tasks 能力）。 | `modules/mcp/mcp_tests/core/pure/McpTaskFollowTests.cs` |
| `JCC_MCP_TASKS_FOLLOW` | 工具与外围 | 用户 | MCP 长时任务-跟随轮询子开关（默认启用；挂在 JCC_MCP_TASKS 下，关闭时任务型 tools/call 结果按普通工具结果反序列化）。 | `modules/mcp/mcp_tests/core/pure/McpTaskFollowTests.cs` |
| `JCC_MEETING_CONFIG` | 路径与文件 | 用户 | meeting.json 路径覆盖；未设置时加载器明确报错。 | `modules/llm/agents_configuration/MeetingConfigLoader.cs` |
| `JCC_MEMORY_INDEX_CAP_PANEL` | 工具与外围 | 用户 | 项目记忆索引加载上限-/status 行子开关（默认启用；挂在 JCC_MEMORY_INDEX_CAP_WARNING 下，开启后 /status 概览追加记忆索引超限行）。 | `modules/composition/composition_tests/commands_wave123/StatusCommandTest.cs` |
| `JCC_MEMORY_INDEX_CAP_WARNING` | 工具与外围 | 用户 | 项目记忆索引加载上限告警总开关（默认关闭；开启后 .jcc/memory/MEMORY.md 超 200 行 / 25KB 时启动告警并记诊断，对齐 Claude Code 2.1.354）。 | `modules/composition/composition_tests/commands_wave123/StatusCommandTest.cs` |
| `JCC_MEMORY_WIRING` | 工具与外围 | 用户 | 记忆模块接线修复总开关（默认开启；关闭回退各接入点修复前语义，见 ADR 0248）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_MEMORY_WIRING_DREAM_PERSIST` | 工具与外围 | 用户 | Dream 整合结果落盘到规范元记忆（默认开启；关闭只记录 DreamTurn 不落盘）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_MEMORY_WIRING_EXTRACT_META` | 工具与外围 | 用户 | ExtractMemories 合并写入规范元记忆 .jcc/MEMORY.md（默认开启；关闭回退 .jcc/memory 主题文件模式）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_MEMORY_WIRING_MEMORY_COMMAND` | 工具与外围 | 用户 | /memory 与 MemoryPaths 统一到 memdir 实际目录并展示元记忆（默认开启；关闭回退旧目录展示）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_MEMORY_WIRING_POST_SAMPLING` | 工具与外围 | 用户 | Post-sampling 记忆回调从 DI 自动注册（默认开启；关闭不自动注册）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_MEMORY_WIRING_REMEMBER_SKILL` | 工具与外围 | 用户 | remember 技能改用记忆写入口（主题模式 memory_topic_write，扁平模式 memory_meta_write；默认开启；关闭回退旧技能定义）。 | `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` |
| `JCC_META_MEMORY` | 工具与外围 | 用户 | 项目常驻元记忆固定字符预算闭环总开关（默认开启；关闭回退既有 memory 段与文件工具语义，见 ADR 0247）。 | `modules/cognition/brain_prompts_tests/MemoryPromptGuidanceTests.cs` |
| `JCC_META_MEMORY_TOPIC_LAYERS` | 工具与外围 | 用户 | 项目记忆索引+主题分层开关（默认开启；每回合注入 .jcc/memory/MEMORY.md 索引，正文主题按需读取；关闭回退扁平 .jcc/MEMORY.md 全文模式，见 ADR 0249）。 | `modules/cognition/brain_context_tests/compact/core/ExtractMemoriesCallbackTests.cs`, `modules/cognition/brain_prompts_tests/MemoryPromptGuidanceTests.cs`, `modules/cognition/hands_skills_tests/MemoryWiringFlagsTests.cs` 等 5 处 |
| `JCC_MODEL_ID` | 模型与供应商 | 用户 | 当前使用的模型 ID。 | `modules/apps/cli/adapters/CliEventConsumer.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/apps/cli/core/services/CliSession.cs` 等 7 处 |
| `JCC_MONTHLY_SPEND` | 工具与外围 | 用户 | 月度花费读总开关（默认关闭；开启后 /status 概览显示当月花费与月限额使用率，对齐 Codex 0.178）。 | `modules/composition/composition_tests/commands_selector/MonthlySpendReportTests.cs`, `modules/composition/composition_tests/commands_wave123/StatusCommandTest.cs` |
| `JCC_MONTHLY_SPEND_ALERTS` | 工具与外围 | 用户 | 月度花费警告子开关（默认启用；挂在 JCC_MONTHLY_SPEND 下，开启时当月花费达到月限额 70% / 85% 时输出告警行）。 | `modules/composition/composition_tests/commands_wave123/StatusCommandTest.cs` |
| `JCC_NODE_PROFILE` | 运行时与会话 | 用户 | 节点管道 Profile（base/headless/sdk/ci）。 | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs`, `modules/apps/cli/core/commands/core/CliProfileGate.cs`, `modules/apps/cli/core/services/CliArg.cs` |
| `JCC_NON_STREAMING_TIMEOUT_MS` | 模型与供应商 | 用户 | 非流式回退请求超时毫秒数。 | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_NO_MOUSE_TRACKING` | 界面与终端 | 用户 | 禁用 TUI 鼠标追踪。 | `modules/apps/native_tui_host/Program.cs` |
| `JCC_NO_SYNTAX_HIGHLIGHT` | 界面与终端 | 用户 | 设置后 TUI 关闭代码语法高亮。 | `modules/apps/native_tui_host/Program.cs` |
| `JCC_ONNX_MAX_SEQ_LEN` | 代码索引与感知 | 用户 | ONNX 嵌入模型最大序列长度。 | `modules/composition/slash/guard/config/DoctorCommand.cs` |
| `JCC_ORGANIZATION_ID` | 认证与权限 | 用户 | 组织 ID（企业/计费认证）。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_OUTPUT_FORMAT` | 运行时与会话 | 用户 | CLI 输出格式（如 text/json）。 | `modules/apps/cli/core/commands/core/FlatSubCommandRouter.cs`, `modules/tools/gh/GhHelpers.cs`, `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` 等 4 处 |
| `JCC_PAGE_SIZE` | 工具与外围 | 用户 | gh 分页抓取每页数量。 | `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` |
| `JCC_PARAM_AGENT_WORKTREE_SERVICE_AUTO_RECLAIM_GRACE_MS` | 工具与外围 | 用户 | 子代理临时 worktree 自动清扫宽限期（毫秒，默认 300000）。 | `modules/llm/agents_tests/agents/worktree/WorktreeStaleCleanupTests.cs` |
| `JCC_PARAM_META_MEMORY_MAX_CHARS` | 工具与外围 | 用户 | 项目常驻元记忆固定字符预算（Unicode 字符，默认 40000；读侧超限截断、写侧超限拒绝）。 | `modules/cognition/brain_prompts_tests/MemoryPromptGuidanceTests.cs`, `modules/storage/vault_memdir_tests/services/MemoryTopicServiceTests.cs` |
| `JCC_PARAM_META_MEMORY_SOFT_MAX_BYTES` | 工具与外围 | 用户 | 项目记忆索引软提醒 UTF-8 字节上限（默认 25600≈25KB；超过时注入附带精简提醒，不阻断写入）。 | `modules/cognition/brain_prompts_tests/MemoryPromptGuidanceTests.cs` |
| `JCC_PARAM_META_MEMORY_SOFT_MAX_LINES` | 工具与外围 | 用户 | 项目记忆索引软提醒行数（默认 200；超过时注入附带精简提醒，不阻断写入）。 | `modules/cognition/brain_prompts_tests/MemoryPromptGuidanceTests.cs` |
| `JCC_PARAM_SANDBOX_TIMEOUT_GUARD_AUTO_STOP_GRACE_MS` | 沙箱与安全 | 用户 | 沙箱执行超时后等待 AI 决策的宽限期（毫秒，默认 60000；负值/超限回退默认值）。 | `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxIpcTimeoutTests.cs`, `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxTimeoutAutoStopTests.cs` |
| `JCC_PERCEPTION_DAEMON_URL` | 代码索引与感知 | 内部 | 感知独立进程（jccperception）端点覆盖；用于测试或手工启动的 daemon。 | `modules/apps/cli/core/commands/core/PerceptionDaemonCliClient.cs`, `modules/cognition/brain_query/query2/token_budget/perception/core/PerceptionDaemonLauncher.cs`, `modules/plugins/plugins_infrastructure/builtin/telemetry/HeartbeatWatchdogPlugin.cs` |
| `JCC_PERMISSION_AUDIT_PATH` | 路径与文件 | 用户 | 权限审计日志输出路径。 | `modules/guard/guard_security/services/classifiers/LlmAutoModeClassifier.cs` |
| `JCC_PERMISSION_MODE` | 安全与权限 | 用户 | 权限审批模式设置。 | `modules/apps/cli/adapters/CliEventConsumer.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/guard/guard_permission/tool_handlers/core/PermissionChecker.cs` |
| `JCC_PICKER_SEARCH` | 工具与外围 | 用户 | 模型选择器搜索框总开关（默认关闭；开启后 /model 交互选择器在可选模型数超过阈值（默认 25）时显示搜索框，按关键字实时过滤模型，对齐 Claude Code 2.1.334）。 | `modules/composition/composition_tests/ux/ModelPickerSearchTest.cs` |
| `JCC_PICKER_SEARCH_HINT` | 工具与外围 | 用户 | 模型选择器搜索框-提示子开关（默认启用；挂在 JCC_PICKER_SEARCH 下，开启时搜索行显示匹配计数并在无匹配时给出提示，关闭时只显示搜索行与过滤结果）。 | `modules/composition/composition_tests/ux/ModelPickerSearchTest.cs` |
| `JCC_PLUGINS_FILE` | 路径与文件 | 用户 | 插件清单文件路径覆盖。 | `modules/apps/engine/app/modules/PluginManifest.cs` |
| `JCC_PLUGIN_GIT_INSTALL` | 工具与外围 | 用户 | 插件 git 安装总开关（默认关闭；开启后 /plugin install 支持 git 地址 / owner/repo 简写 / URL 克隆进 ~/.jcc/plugins，对齐 Claude Code 2.1.337）。 | `modules/composition/composition_tests/commands_wave123/PluginCommandTest.cs` |
| `JCC_PLUGIN_GIT_INSTALL_CLONE` | 工具与外围 | 用户 | 插件 git 安装-克隆子开关（默认启用；挂在 JCC_PLUGIN_GIT_INSTALL 下，关闭时 git 来源按本地路径处理）。 | `modules/composition/composition_tests/commands_wave123/PluginCommandTest.cs` |
| `JCC_PLUGIN_GIT_INSTALL_MANIFEST` | 工具与外围 | 用户 | 插件 git 安装-plugin.yaml 检查子开关（默认启用；挂在 JCC_PLUGIN_GIT_INSTALL 下，关闭时克隆后不检查 plugin.yaml）。 | `modules/composition/composition_tests/commands_wave123/PluginCommandTest.cs` |
| `JCC_PLUGIN_MANIFEST_TOOLS` | 工具与外围 | 用户 | 插件清单工具总开关（默认关闭；开启后 /plugin validate、optional-dependencies 检查与 plugins.redirects 重定向生效，对齐 Claude Code 2.1.331~352）。 | `modules/composition/composition_tests/plugin/PluginCommandManifestTests.cs` |
| `JCC_PLUGIN_OPTIONAL_DEPS` | 工具与外围 | 用户 | 插件可选依赖检查子开关（默认启用；挂在 JCC_PLUGIN_MANIFEST_TOOLS 下，关闭时校验跳过 optional-dependencies）。 | `modules/composition/composition_tests/plugin/PluginCommandManifestTests.cs` |
| `JCC_PLUGIN_REDIRECTS` | 工具与外围 | 用户 | 插件重定向子开关（默认启用；挂在 JCC_PLUGIN_MANIFEST_TOOLS 下，关闭时 plugins.redirects 不生效）。 | `modules/composition/composition_tests/plugin/PluginCommandManifestTests.cs` |
| `JCC_PLUGIN_VALIDATE` | 工具与外围 | 用户 | 插件清单校验子开关（默认启用；挂在 JCC_PLUGIN_MANIFEST_TOOLS 下，关闭时 /plugin validate 不执行）。 | `modules/composition/composition_tests/plugin/PluginCommandManifestTests.cs` |
| `JCC_POWERSHELL_PATH` | 工具与外围 | 用户 | PowerShell 可执行文件路径覆盖。 | `modules/cognition/hands_shell/system_actuator/instances/PowerShellSystemActuator.cs` |
| `JCC_PRE_SKILL_INLINE_HOOK` | 工具与外围 | 用户 | 技能内联 Shell 命令 Hook 总开关（默认关闭；开启后技能 / 命令加载时派发 PreSkillShellCommand hook 判定内联命令，对齐 Claude Code 2.1.332）。 | `modules/composition/composition_tests/custom_chat_hooks/CustomChatCommandHookTest.cs`, `modules/guard/guard_hooks_tests/lifecycle/PreSkillShellCommandHookManagerTests.cs` |
| `JCC_PRE_SKILL_INLINE_HOOK_STRIP` | 工具与外围 | 用户 | 技能内联 Shell 命令 Hook-剥离子开关（默认启用；挂在 JCC_PRE_SKILL_INLINE_HOOK 下，关闭时 hook 拒绝只记消息不从正文剥离命令）。 | `modules/composition/composition_tests/custom_chat_hooks/CustomChatCommandHookTest.cs`, `modules/guard/guard_hooks_tests/lifecycle/PreSkillShellCommandHookManagerTests.cs` |
| `JCC_PROBE` | 运行时与会话 | 诊断 | 启动期行为门禁探针（JCC_PROBE=1 时启用）。 | `modules/composition/pipelines/registration/DataDrivenPipelineComposition.Registration.cs` |
| `JCC_PROCESS_MODE` | 运行时与会话 | 诊断 | 进程服务实现模式（诊断用）。 | `modules/abstractions/infrastructure/io/process/ProcessServiceFactory.cs` |
| `JCC_PROFILE` | 运行时与会话 | 用户 | 运行 profile 选择。 | `modules/guard/guard_configuration/core/mapping/EnvOverrideApplier.cs` |
| `JCC_PROFILE_DIR` | 路径与文件 | 用户 | 外部 profile 目录 — 同名覆盖内嵌 profile，改配置不必重编译。 | `modules/composition/composition/node_registry/profile/NodeProfileLoader.cs` |
| `JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD` | 用户工程防污染 | 用户 | commit/PR AI 署名守卫（默认启用；挂在 JCC_PROJECT_FOOTPRINT_GUARD 下，开启后拒绝/剥离 AI 署名行）。 | `modules/mcp/mcp_tool_dispatch_tests/middleware/GitCommitAttributionGuardMiddlewareTest.cs`, `modules/tools/gh_tests/handlers/GitHubToolHandlersPrAttributionGuardTests.cs` |
| `JCC_PROJECT_FOOTPRINT_COMMIT_CONSTRAINT_HIDING` | 用户工程防污染 | 用户 | git_commit 约束回显拦截（默认启用；挂在 JCC_PROJECT_FOOTPRINT_GUARD 下，开启后拒绝把元指令/规则约束写进 commit 消息，FIX021）。 | `modules/mcp/mcp_tool_dispatch_tests/middleware/GitCommitConstraintHidingMiddlewareTest.cs` |
| `JCC_PROJECT_FOOTPRINT_GUARD` | 用户工程防污染 | 用户 | 用户工程防污染总开关（默认启用；关闭后四个子开关全部回退旧行为，ADR 0258）。 | `modules/mcp/mcp_tool_dispatch_tests/middleware/GitCommitAttributionGuardMiddlewareTest.cs`, `modules/mcp/mcp_tool_dispatch_tests/middleware/GitCommitConstraintHidingMiddlewareTest.cs` |
| `JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS` | 用户工程防污染 | 用户 | worktree hooksPath 收敛（默认启用；挂在 JCC_PROJECT_FOOTPRINT_GUARD 下，开启后不改写用户仓库共享 core.hooksPath）。 | `modules/llm/agents_tests/agents/worktree/WorktreeConfigMiddlewareHooksPathTests.cs` |
| `JCC_PROMPT_DIR` | 路径与文件 | 用户 | 外部提示词目录 — 同名覆盖内嵌提示词 yml。 | `modules/abstractions/abstractions_primitives_utils/src/prompts/BotPromptCatalog.cs`, `modules/abstractions/abstractions_primitives_utils/src/prompts/PromptResourceLoader.cs` |
| `JCC_PROTOCOL` | 模型与供应商 | 用户 | LLM 供应商协议/接口类型。 | `modules/guard/guard/configuration/services/ProviderSwitchService.cs`, `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_PYTHON_PATH` | 工具与外围 | 用户 | Python 可执行文件路径覆盖。 | `modules/cognition/hands_shell/system_actuator/instances/PythonSystemActuator.cs` |
| `JCC_REASONING_SUMMARY` | 模型与供应商 | 用户 | 推理摘要详略（auto/concise/detailed/none），可由 --reasoning-summary 注入。 | `modules/abstractions/abstractions_primitives_configuration/src/llm/CliModelParamEnv.cs`, `modules/apps/cli/core/services/CliArg.cs` |
| `JCC_REMOTE_MEMORY_DIR` | 路径与文件 | 用户 | 远程记忆目录。 | `modules/llm/agents_services_support/AgentMemoryService.cs` |
| `JCC_REMOTE_POLICY_ENDPOINT` | 安全与权限 | 用户 | 远端策略服务地址。 | `modules/apps/cli/app/builder/ApplicationBuilder.cs` |
| `JCC_REMOTE_POLICY_KEY` | 安全与权限 | 用户 | 远端策略服务访问密钥（敏感，勿记录）。 | `modules/apps/cli/app/builder/ApplicationBuilder.cs` |
| `JCC_REMOTE_TRIGGER_TOKEN` | 安全与权限 | 用户 | 远程触发令牌（敏感，勿记录）。 | `modules/tools/cli_nodes/groups/system/private/SystemConfigCommands.cs` |
| `JCC_REPO_NAME` | 工具与外围 | 内部 | 仓库名覆盖（GitHub 端点解析）。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_REPO_OWNER` | 工具与外围 | 内部 | 仓库所有者覆盖（GitHub 端点解析）。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_RESILIENCE_ENABLED` | 桥接与传输 | 用户 | 启用传输弹性（重试/降级）机制。 | `modules/llm/core/dependency_injection/ServiceRegistration.cs`, `modules/services/bridge/session/core/BridgeSubprocessManager.cs` |
| `JCC_RESILIENCE_WS_READ_TIMEOUT_MS` | 桥接与传输 | 用户 | 桥接 WebSocket 读取超时毫秒数。 | `modules/services/bridge/server/BridgeServer.cs` |
| `JCC_RESUME_TIMEOUT_SECONDS` | 运行时与会话 | 用户 | 恢复会话超时秒数。 | `modules/composition/composition/dependency_injection/core/CoreParts.cs` |
| `JCC_REVIEW_COMMENT_POST` | 工具与外围 | 用户 | PR 评论子开关（默认启用；挂在 JCC_REVIEW_STACK_COMMENT 下，关闭时 /review --comment 不往 PR 发评论）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REVIEW_MD_BASE` | 工具与外围 | 用户 | REVIEW.md 仓库根规则子开关（默认启用；挂在 JCC_REVIEW_MD_INSTRUCTIONS 下，关闭时 /review 不读取仓库根 REVIEW.md）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REVIEW_MD_INSTRUCTIONS` | 工具与外围 | 用户 | REVIEW.md 审查规则文件总开关（默认关闭；开启后 /review 把仓库根与变更文件祖先目录的 REVIEW.md 注入审查提示词，关闭时提示词逐字不变；对齐 Claude Code 2.1.333/2.1.334）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REVIEW_MD_NESTED` | 工具与外围 | 用户 | REVIEW.md 目录级规则子开关（默认启用；挂在 JCC_REVIEW_MD_INSTRUCTIONS 下，关闭时 /review 不读取变更文件祖先目录的 REVIEW.md）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REVIEW_STACK_CHAIN` | 工具与外围 | 用户 | 分支栈审查子开关（默认启用；挂在 JCC_REVIEW_STACK_COMMENT 下，关闭时 /review --stack 不解析分支栈）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REVIEW_STACK_COMMENT` | 工具与外围 | 用户 | 分支栈审查与 PR 评论总开关（默认关闭；开启后 /review 支持 --stack 分支栈逐层审查与 --comment 发 PR 评论，对齐 Claude Code 2.1.352）。 | `modules/composition/composition_tests/commands/ReviewCommandTest.cs` |
| `JCC_REWIND_SUMMARIZE` | 工具与外围 | 用户 | 概括到此总开关（默认关闭；开启后 /rewind summarize <n> 把前 n 条消息概括为摘要并原样保留其后的消息，对齐 Claude Code /rewind 的 Summarize up to here）。 | `modules/composition/composition_tests/ux/RewindCommandTest.cs` |
| `JCC_REWIND_SUMMARIZE_REPORT` | 工具与外围 | 用户 | 概括到此-回执子开关（默认启用；挂在 JCC_REWIND_SUMMARIZE 下，开启时回执输出概括条数与保留条数，关闭时只输出简短提示）。 | `modules/composition/composition_tests/ux/RewindCommandTest.cs` |
| `JCC_RG_EXE` | 工具与外围 | 用户 | ripgrep 可执行文件路径覆盖。 | `modules/tools/cli_nodes/groups/search/private/SearchCommands.cs` |
| `JCC_ROUND_GATE` | 运行时与会话 | 用户 | 轮次闸门模式（on/off/auto）。 | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_ROUND_GATE_MAX_REJECT` | 运行时与会话 | 用户 | 轮次闸门最大拒绝次数。 | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_ROUND_GATE_STRICT` | 运行时与会话 | 用户 | 轮次闸门严格模式开关。 | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_SANDBOX_ASK_CONFIRM` | 工具与外围 | 用户 | 沙箱细粒度配置-询问确认子开关（默认启用；挂在 JCC_SANDBOX_FINE_CONFIG 下，开启时引用 sandbox.filesystem.ask 路径的沙箱内命令取消自动免确认并转用户确认提示）。 | `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxAutoAllowMiddlewareTest.cs` |
| `JCC_SANDBOX_ENABLED` | 沙箱与安全 | 用户 | 启用 Shell 工具沙箱。 | `modules/cognition/hands_shell/shell/handlers/tool_handlers/ShellToolBase.cs` |
| `JCC_SANDBOX_FINE_CONFIG` | 工具与外围 | 用户 | 沙箱细粒度配置总开关（默认关闭；开启后消费 sandbox.filesystem.ask / sandbox.network.allowLocalPorts / sandbox.allowNewRepositories，对齐 Claude Code 2.1.346 / 2.1.352 / 2.1.354）。 | `modules/cognition/hands_shell_tests/core/ShellSandboxPolicyTest.cs`, `modules/composition/composition_tests/commands/SandboxToggleCommandTest.cs`, `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxAutoAllowMiddlewareTest.cs` |
| `JCC_SANDBOX_MODE` | 沙箱与安全 | 用户 | 沙箱实现模式选择。 | `modules/guard/guard_sandbox/core/SandboxProviderBase.cs`, `modules/guard/guard_sandbox/core/SandboxProviderFallback.cs` |
| `JCC_SANDBOX_TIMEOUT_AUTO_STOP` | 沙箱与安全 | 用户 | 沙箱超时后宽限期到期无人决策时自动终止执行（默认启用；挂在 SandboxTimeoutGuard 下）。 | `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxIpcTimeoutTests.cs`, `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxTimeoutAutoStopTests.cs` |
| `JCC_SANDBOX_TIMEOUT_GUARD` | 沙箱与安全 | 用户 | 沙箱执行超时兜底防护总开关（默认启用；关闭回退超时只告知不兜底语义）。 | `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxIpcTimeoutTests.cs`, `modules/guard/guard_security_tests/permission/sandbox_auto_allow/SandboxTimeoutAutoStopTests.cs` |
| `JCC_SERVICES_DIR` | 路径与文件 | 用户 | 外部服务零件清单目录 — 同名 YAML 覆盖内嵌版本。 | `modules/composition/composition/dependency_injection/core/ServicePartsLoader.cs` |
| `JCC_SESSION_ID` | 运行时与会话 | 内部 | Shell 工具注入子进程的当前会话标识，供动态 CLI 投递到对应会话队列。 | `modules/apps/cli/core/commands/core/CliToolCommand.cs`, `modules/apps/cli/core/commands/core/DynamicToolCliCommand.cs` |
| `JCC_SESSION_KIND` | 桥接与传输 | 内部 | 并发会话类型标识。 | `modules/services/bridge/core/runtime/ConcurrentSession.cs` |
| `JCC_SETTINGS_FILE_NAME` | 路径与文件 | 用户 | 设置文件名覆盖。 | `modules/tools/cli_nodes/shared/CliNodeLlmConfigResolver.cs` |
| `JCC_SHELL_PREFIX` | 工具与外围 | 用户 | Shell 命令前缀覆盖。 | `modules/cognition/hands_shell/system_actuator/instances/BashSystemActuator.cs` |
| `JCC_SKILL_CATALOG` | 工具与外围 | 用户 | 技能目录统一化总开关（默认启用；关闭回退旧 /skills 行为、不加载内置技能文件与用户技能目录，TASK383）。 | `modules/composition/composition_tests/commands/SkillsCommandTest.cs` |
| `JCC_SKILL_CATALOG_SUGGESTIONS` | 工具与外围 | 用户 | 技能名相近建议子开关（默认启用；挂在 JCC_SKILL_CATALOG 下，关闭时未知技能只报错不给建议，TASK383）。 | `modules/composition/composition_tests/commands/SkillsCommandTest.cs` |
| `JCC_SKILL_LISTING_PAGING` | 工具与外围 | 用户 | 技能列表分页与搜索子开关（默认启用；挂在 JCC_SKILL_CATALOG 下，开启后 /skills、选择器、--tags 与 skill_list 支持分页/搜索/截断显示与疑似重复标签提示，关闭回退 TASK384 全量输出行为，ADR 0264）。 | `modules/cognition/brain_prompts_tests/SkillListingGuidanceTests.cs`, `modules/composition/composition_tests/commands/SkillsCommandTest.cs` |
| `JCC_SKILL_TAG_DISCOVERY` | 工具与外围 | 用户 | 技能标签发现子开关（默认启用；挂在 JCC_SKILL_CATALOG 下，开启后 /skills 支持 --tags 词表、--tag 筛选与按标签查找提示，关闭时回退 TASK383 行为，ADR 0263）。 | `modules/cognition/brain_prompts_tests/SkillListingGuidanceTests.cs`, `modules/composition/composition_tests/commands/SkillsCommandTest.cs` |
| `JCC_SKIP_CODE_INDEX` | 代码索引与感知 | 用户 | 启动时跳过代码索引构建。 | `modules/apps/cli/entry/startup/core/SessionInitStep.cs` |
| `JCC_SKIP_MODEL_FETCH` | 模型与供应商 | 用户 | 跳过启动时模型列表拉取（1/true/yes）。 | `modules/apps/engine/app/builder/EngineSessionFactory.cs` |
| `JCC_SLASH_ARG_COMPLETION` | 工具与外围 | 用户 | 斜杠命令参数补全总开关（默认关闭；开启后 TUI 斜杠命令支持别名解析、二级/多 token 参数与动态值域补全，对齐 Claude Code 2.1.335 / Codex 0.172）。 | `modules/composition/composition_tests/ux/SlashArgFeatureFlagsTest.cs` |
| `JCC_SLASH_ARG_ENTER_TYPED` | 工具与外围 | 用户 | 斜杠命令参数补全-回车按原文执行子开关（默认启用；挂在 JCC_SLASH_ARG_COMPLETION 下，开启时参数建议激活下 Enter 提交输入原文，仅方向键选中某行后 Enter 才接受该行）。 | `modules/composition/composition_tests/ux/SlashArgFeatureFlagsTest.cs` |
| `JCC_SNAPSHOT_UPDATE` | 测试与故障注入 | 测试 | 重建系统提示词黄金快照（测试专用）。 | `modules/cognition/brain_prompts_tests/SystemPromptSectionSnapshotTests.cs` |
| `JCC_STATE_FILE_PATH` | 路径与文件 | 用户 | 状态文件路径覆盖。 | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_STREAM_IDLE_TIMEOUT_MS` | 模型与供应商 | 用户 | 流式响应空闲超时毫秒数。 | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_SUBAGENT_MODEL` | 模型与供应商 | 用户 | 子代理使用的模型覆盖。 | `modules/cognition/prompts/core/SystemPromptProviderOptions.cs`, `modules/llm/agents_spawn/unified/ContextSetupMiddleware.cs` |
| `JCC_SUBPROCESS_ENV_SCRUB` | 沙箱与安全 | 用户 | 清理子进程环境变量（敏感信息隔离）。 | `modules/cognition/hands_shell/shell/services/SubprocessEnvCleaner.cs` |
| `JCC_SWARM_FORMATION` | 工具与外围 | 用户 | 蜂群编队总开关（默认关闭；开启后主代理可用 7 个 swarm_* 控制工具，关闭时工具 fail-closed）。 | `modules/cognition/hands_tool_handlers_tests/defense/SwarmBoundaryGuardTests.cs`, `modules/guard/guard_hooks_tests/execution/interception/SwarmBeeBuildGuardTests.cs`, `modules/llm/agents_tests/agents/core/context_setup/SwarmFormationGuardMiddlewareTests.cs` 等 4 处 |
| `JCC_SWARM_FORMATION_BEE_BUILD_DENY` | 工具与外围 | 用户 | 蜜蜂禁编译守卫（默认启用；挂在 SwarmFormation 下，关闭回退旧行为且保留编译队列兜底）。 | `modules/guard/guard_hooks_tests/execution/interception/SwarmBeeBuildGuardTests.cs` |
| `JCC_SWARM_FORMATION_ROLE_ISOLATION` | 工具与外围 | 用户 | 蜂群工具与角色隔离守卫（默认启用；挂在 SwarmFormation 下，关闭回退旧行为）。 | `modules/mcp/mcp_tool_dispatch_tests/handlers/SwarmToolHandlersTests.cs` |
| `JCC_TASKS_OVERVIEW_CRON` | 工具与外围 | 用户 | 会话任务总览-定时子开关（默认启用；挂在 JCC_TASKS_OVERVIEW_UNIFIED 下，开启后 /tasks list 列出 Cron 任务并允许 /tasks kill 删除）。 | `modules/composition/composition_tests/tasks/TasksCommandTest.cs` |
| `JCC_TASKS_OVERVIEW_FORK` | 工具与外围 | 用户 | 会话任务总览-分支子开关（默认启用；挂在 JCC_TASKS_OVERVIEW_UNIFIED 下，开启后 /tasks list 列出当前会话的 /fork 分支）。 | `modules/composition/composition_tests/tasks/TasksCommandTest.cs` |
| `JCC_TASKS_OVERVIEW_GOAL` | 工具与外围 | 用户 | 会话任务总览-目标子开关（默认启用；挂在 JCC_TASKS_OVERVIEW_UNIFIED 下，开启后 /tasks list 列出活跃 /goal 目标并允许 /tasks kill 暂停）。 | `modules/composition/composition_tests/tasks/TasksCommandTest.cs` |
| `JCC_TASKS_OVERVIEW_UNIFIED` | 工具与外围 | 用户 | 会话任务总览总开关（默认关闭；开启后 /tasks list 汇总会话目标、定时任务与对话分支，关闭时列表与旧版逐字一致；对齐 Claude Code 2.1.329）。 | `modules/composition/composition_tests/tasks/TasksCommandTest.cs` |
| `JCC_TEAM_ROUND_ROBIN` | 测试与故障注入 | 测试 | 团队轮转调度测试开关。 | `modules/llm/agents_tests/agents/coordinator/agent_tests/MeetingAssemblerTests.cs` |
| `JCC_TEAM_WATERLINE` | 运行时与会话 | 用户 | 团队并发水位/阈值配置。 | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_TELEMETRY_ENABLED` | 遥测与诊断 | 用户 | 启用遥测采集。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_EXPORT` | 遥测与诊断 | 用户 | 遥测导出目标/开关。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_METRICS` | 遥测与诊断 | 用户 | 启用指标（metrics）遥测。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_OTLP_ENDPOINT` | 遥测与诊断 | 用户 | OTLP 遥测端点（如 http://localhost:4317，JCC_TELEMETRY_EXPORT=Otlp 时生效）。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs`, `modules/services/perception_daemon/PerceptionDaemonOptions.cs` |
| `JCC_TELEMETRY_OTLP_PROTOCOL` | 遥测与诊断 | 用户 | OTLP 传输协议（grpc/http，默认 grpc）。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_TRACING` | 遥测与诊断 | 用户 | 启用链路追踪（tracing）。 | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TOOL_CATALOG_SUGGESTIONS` | 工具与外围 | 用户 | 工具目录相近名建议子开关（默认启用；挂在 JCC_TOOL_CATALOG_UNIFIED 下，开启后未知工具/错分组给出「你是不是想用」相近建议，关闭只报错不给建议，ADR 0265）。 | `modules/abstractions/abstractions_primitives_tools_tests/ToolCatalogFeatureFlagTests.cs` |
| `JCC_TOOL_CATALOG_UNIFIED` | 工具与外围 | 用户 | 工具目录统一入口总开关（默认启用；开启后基础工具 read/write/edit/bash 与 CLI 节点共用 jcc tool call/find/help，未知工具/错分组报错首行错误后给相近建议与正确写法；关闭回退旧行为，ADR 0265）。 | `modules/abstractions/abstractions_primitives_tools_tests/ToolCatalogFeatureFlagTests.cs` |
| `JCC_TOOL_EXE_DIR` | 路径与文件 | 用户 | 独立工具可执行文件目录。 | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/CliGroupLocator.cs`, `modules/apps/cli/core/commands/core/CliToolCommand.cs` |
| `JCC_TOOL_SELFTEST` | 工具与外围 | 诊断 | 工具自检模式开关。 | `modules/composition/composition/dependency_injection/infrastructure/McpParts.cs` |
| `JCC_TRANSPORT_CB_COOLDOWN_MS` | 桥接与传输 | 用户 | 传输熔断冷却毫秒数。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CB_THRESHOLD` | 桥接与传输 | 用户 | 传输熔断触发阈值。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CHAIN_TIMEOUT_MS` | 桥接与传输 | 用户 | 传输链总超时毫秒数。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CIRCUIT_BREAKER` | 桥接与传输 | 用户 | 启用传输熔断器。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CONNECT_TIMEOUT_MS` | 桥接与传输 | 用户 | 传输连接超时毫秒数。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs`, `modules/mcp/mcp_tests/core/a_to_t/TransportFallbackConfigTests.cs` |
| `JCC_TRANSPORT_FALLBACK` | 桥接与传输 | 用户 | 启用传输回退链。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs`, `modules/mcp/mcp_tests/core/a_to_t/TransportFallbackConfigTests.cs` |
| `JCC_TRANSPORT_HEALTH_CHECK` | 桥接与传输 | 用户 | 启用传输健康检查。 | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRUSTED_DEVICE_TOKEN` | 测试与故障注入 | 测试 | 可信设备令牌测试用值。 | `modules/services/bridge_tests/bridge/core/bridge/BridgeDeviceTokenServiceTests.cs` |
| `JCC_TUI_FOCUS` | 工具与外围 | 用户 | TUI 专注模式总开关（默认关闭；开启后 Ctrl+X o 隐藏后台任务/帮助/排队/建议/消息操作条等辅助面板聚焦对话并保留输入草稿，对齐 Codex 0.179）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_FOCUS_HIDE_PANELS` | 工具与外围 | 用户 | TUI 专注模式-隐藏辅助面板子开关（默认启用；挂在 JCC_TUI_FOCUS 下，关闭时只切换专注状态不改变布局）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_PERMISSION_PROBE` | 界面与终端 | 诊断 | 权限确认对话框真机诊断探针（仅交互 TUI，不调 LLM）。 | `modules/apps/native_tui_host/TuiPermissionProbe.cs` |
| `JCC_TUI_TAB_STATUS` | 界面与终端 | 用户 | TUI 标签页状态显示开关。 | `modules/apps/native_tui_host/Program.cs` |
| `JCC_TUI_TRANSCRIPT_SELECT` | 工具与外围 | 用户 | TUI transcript 选择模式总开关（默认关闭；开启后 Ctrl+X [ 进入 transcript 选择模式，支持 Vim 风格移动、v/V 选区与 yank，对齐 Codex 0.179）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_TRANSCRIPT_YANK` | 工具与外围 | 用户 | TUI transcript 选择模式-复制子开关（默认启用；挂在 JCC_TUI_TRANSCRIPT_SELECT 下，开启时 y/Y 把选中的 transcript 文本写入剪贴板）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_WORKSPACE` | 工具与外围 | 用户 | TUI 多栏工作区总开关（默认关闭；开启后 Ctrl+X w 或 /workspace 打开右侧工作区，支持文档/代码/图片预览与子代理转录并排，对齐 Codex 0.171）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_WORKSPACE_PREVIEW` | 工具与外围 | 用户 | TUI 多栏工作区-文件预览子开关（默认启用；挂在 JCC_TUI_WORKSPACE 下，开启时 /workspace <path> 预览文档、代码与 PNG 图片）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_TUI_WORKSPACE_SUBAGENT` | 工具与外围 | 用户 | TUI 多栏工作区-子代理转录子开关（默认启用；挂在 JCC_TUI_WORKSPACE 下，开启时工作区显示子代理面板与活动转录）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_UNIFIED_CLARIFICATION` | 运行时与会话 | 用户 | 统一澄清模块总开关（默认启用；开启后 /ask 与 /goal 共用同一份澄清契约，关闭回退两侧旧提示词，TASK368）。 | `modules/composition/composition_tests/ai/ClarificationPromptBuilderTests.cs` |
| `JCC_UNIFIED_CONFIG_CENTER` | 界面与终端 | 用户 | 通用用户配置中心总开关（默认启用；开启后 TUI /config guide 与 GUI config/* 共用 L1 目录读写 settings.yml 公开键，关闭隐藏入口，ADR 0262）。 | `modules/composition/composition_tests/commands_wave123/ConfigCommandTest.cs` |
| `JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT` | 界面与终端 | 用户 | 通用用户配置中心打开配置文件子开关（默认启用；挂在 JCC_UNIFIED_CONFIG_CENTER 下，关闭后只展示 settings.yml 路径不调系统默认程序，ADR 0262）。 | `modules/composition/composition_tests/commands_wave123/ConfigCommandTest.cs` |
| `JCC_UPDATE_CHANNEL` | 更新与分发 | 用户 | 更新通道（如 stable/beta）。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs`, `modules/guard/guard_configuration/core/mapping/UpdateSourceConfigResolver.cs` |
| `JCC_UPDATE_MANIFEST_URL` | 更新与分发 | 用户 | 更新清单地址覆盖。 | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs`, `modules/guard/guard_configuration/core/mapping/UpdateSourceConfigResolver.cs` |
| `JCC_UPDATE_SOURCE_TYPE` | 更新与分发 | 用户 | 更新来源类型选择。 | `modules/guard/guard_configuration/core/mapping/UpdateSourceConfigResolver.cs` |
| `JCC_USER_PROMPT_SUBMIT_ATTACHMENTS` | 工具与外围 | 用户 | UserPromptSubmit Hook-附件子开关（默认启用；挂在 JCC_USER_PROMPT_SUBMIT_CONTEXT 下，开启时载荷带 attachments 数组）。 | `modules/guard/guard_hooks_tests/lifecycle/UserPromptSubmitContextFieldsTests.cs` |
| `JCC_USER_PROMPT_SUBMIT_CONTEXT` | 工具与外围 | 用户 | UserPromptSubmit Hook 上下文总开关（默认关闭；开启后载荷附 attachments / model / context_window，对齐 Claude Code 2.1.348 / 2.1.345）。 | `modules/guard/guard_hooks_tests/lifecycle/UserPromptSubmitContextFieldsTests.cs` |
| `JCC_USER_PROMPT_SUBMIT_RUNTIME` | 工具与外围 | 用户 | UserPromptSubmit Hook-运行上下文子开关（默认启用；挂在 JCC_USER_PROMPT_SUBMIT_CONTEXT 下，开启时载荷带 model 与 context_window）。 | `modules/guard/guard_hooks_tests/lifecycle/UserPromptSubmitContextFieldsTests.cs` |
| `JCC_USER_TYPE` | 安全与权限 | 用户 | 用户类型（影响 Shell 工具授权策略）。 | `modules/abstractions/infrastructure/shell/ShellToolGateService.cs` |
| `JCC_USE_POWERSHELL_TOOL` | 工具与外围 | 用户 | 在 Windows 上优先使用 PowerShell 工具执行 Shell。 | `modules/abstractions/infrastructure/shell/ShellToolGateService.cs` |
| `JCC_UTC_DAILY_LOG_ANCHOR` | 工具与外围 | 用户 | 每日日志时间锚定 UTC 子开关（默认启用；挂在 JCC_UTC_DATE_LEDGER 下，单次取时钟并标注 UTC 标题，关闭回退双读时钟与无标记标题，ADR 0268）。 | `modules/storage/vault_memdir_tests/services/AssistantDailyLogServiceTests.cs` |
| `JCC_UTC_DATE_LEDGER` | 工具与外围 | 用户 | UTC 日历口径总开关（默认启用；关闭回退改造前的本地日期与双读时钟口径，ADR 0268）。 | `modules/cognition/brain_prompts_tests/EnvironmentSectionTests.cs` |
| `JCC_UTC_DATE_LINE_DUAL` | 工具与外围 | 用户 | 环境节日期行 UTC 与本地日期双标注子开关（默认启用；挂在 JCC_UTC_DATE_LEDGER 下，关闭回退只输出本地日期，ADR 0268）。 | `modules/cognition/brain_prompts_tests/EnvironmentSectionTests.cs` |
| `JCC_UTC_FRESHNESS_CALENDAR_DAYS` | 工具与外围 | 用户 | 记忆时效天数按 UTC 日历日差子开关（默认启用；挂在 JCC_UTC_DATE_LEDGER 下，关闭回退按经过 24 小时向下取整，ADR 0268）。 | `modules/storage/vault_memdir_tests/services/MemoryFreshnessCalendarDaysTests.cs` |
| `JCC_VENDOR` | 模型与供应商 | 用户 | LLM 供应商名称。 | `modules/apps/cli/core/output/SdkModelSwitchApplier.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/apps/cli/core/services/CliSession.cs` 等 9 处 |
| `JCC_VERBOSITY` | 模型与供应商 | 用户 | 回复详略程度（low/medium/high），可由 --verbosity 注入。 | `modules/abstractions/abstractions_primitives_configuration/src/llm/CliModelParamEnv.cs`, `modules/apps/cli/core/services/CliArg.cs` |
| `JCC_VIM_EXTRA_BINDINGS` | 工具与外围 | 用户 | Vim 输入模式扩展键总开关（默认关闭；开启后 NORMAL 模式支持 X 删除前字符、S 替换整行进入插入，对齐 Codex 0.177）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_VIM_REDO_KEY` | 工具与外围 | 用户 | Vim 扩展键-重做子开关（默认启用；挂在 JCC_VIM_EXTRA_BINDINGS 下，开启时 NORMAL 模式 Ctrl+R 触发重做）。 | `modules/composition/composition_tests/ux/TuiEditingFeatureFlagsTest.cs` |
| `JCC_WEB_SEARCH_ALLOW_PUBLIC_FALLBACK` | 工具与外围 | 用户 | 网页搜索允许回退到公共检索实现。 | `modules/cognition/hands_web/web/search_providers/providers/subagent/SubAgentSearchProvider.cs` |
| `JCC_WORKFLOW_RESUME` | 工具与外围 | 用户 | 工作流断点恢复总开关（默认关闭；开启后 /workflows resume 按快照跳过已完成步骤、从失败或被中止的步骤继续，对齐 Claude Code 2.1.345）。 | `modules/composition/composition_tests/commands/WorkflowsCommandTest.cs` |
| `JCC_WORKFLOW_RESUME_REPORT` | 工具与外围 | 用户 | 工作流断点恢复-报告子开关（默认启用；挂在 JCC_WORKFLOW_RESUME 下，开启时恢复前输出已完成步数与下一步，关闭时不输出直接续跑）。 | `modules/composition/composition_tests/commands/WorkflowsCommandTest.cs` |
| `JCC_WORKTREE_AUTO_RECLAIM` | 工具与外围 | 用户 | 子代理 worktree 自动回收总开关（默认开启）。 | `modules/llm/agents_tests/agents/worktree/WorktreeStaleCleanupTests.cs` |
| `JCC_WORKTREE_RECLAIM_ON_COMPLETE` | 工具与外围 | 用户 | 子代理任务自然结束后自动回收无变更 worktree（默认开启）。 | `modules/llm/agents_tests/agents/coordinator/misc/WorktreeReclaimOnCompleteTests.cs` |
| `JCC_WORKTREE_RECLAIM_ON_STARTUP` | 工具与外围 | 用户 | 会话启动清扫残留临时 worktree（默认开启）。 | `modules/llm/agents_tests/agents/worktree/WorktreeStaleCleanupTests.cs` |

---

生成：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`
