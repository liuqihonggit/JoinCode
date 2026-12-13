# 环境变量全表

> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，**不要手改**；改命令/参数请改源码特性后重新生成。

源码中真实读取的环境变量共 **164** 个（`Environment.GetEnvironmentVariable` 调用点 + `[CliOption(EnvVar=...)]` 映射，含常量间接引用）。文档里出现本表没有的变量即为陈旧声明。

| 变量 | 读取点 |
|---|---|
| `CLAUDE_CODE_DISABLE_TERMINAL_TITLE` | `modules/apps/native_tui_host/Program.cs` |
| `CLAUDE_CODE_SCROLL_SPEED` | `modules/apps/native_tui_host/Program.cs` |
| `CLAUDE_CODE_UNATTENDED_RETRY` | `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_ABSOLUTE_TIMEOUT_SECONDS` | `modules/composition/composition/dependency_injection/core/CoreParts.cs` |
| `JCC_AGENT_ROLE` | `modules/apps/engine/adapters/SessionController.Processing.cs`, `modules/cognition/brain_context_services/chat/core/TranscriptPersistMiddleware.cs` |
| `JCC_ALLOW_DIRECT_FALLBACK` | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs` |
| `JCC_ALLOW_NESTED_LAUNCH` | `modules/apps/cli/core/commands/core/Program.cs` |
| `JCC_ALLOW_UNSANDBOXED` | `modules/cognition/hands_shell/shell/handlers/tool_handlers/ShellToolBase.cs` |
| `JCC_ANN_TYPE` | `modules/perception/code_index/indexing/CodeIndexHyperParams.cs` |
| `JCC_API_BASE_URL` | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_API_TIMEOUT_MS` | `modules/apps/engine/adapters/SessionController.Processing.cs` |
| `JCC_API_VERSION` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_APP_DATA_FOLDER` | `modules/services/bridge/core/runtime/ConcurrentSession.cs`, `modules/services/bridge/core/services/BridgePointer.cs`, `modules/tools/cli_nodes/groups/web/private/WebLlm.cs` |
| `JCC_ASSISTANT_MODE` | `modules/apps/engine/services/user_experience/AssistantModeService.cs`, `modules/composition/composition_tests/commands/AssistantCommandTest.cs` |
| `JCC_AUTO_MODE_GATE_ENABLED` | `modules/cognition/brain_planning/planning/planning2/PlanModeManager.Steps.cs` |
| `JCC_BACKGROUND_DRAIN_MS` | `modules/apps/cli/entry/runners/NonInteractiveModeRunner.cs` |
| `JCC_BASH_AST_ESCALATE` | `modules/guard/guard_security/services/bash_validation/BashAstRiskEscalator.cs`, `modules/guard/guard_security_tests/defense/BashAstEscalationTests.cs` |
| `JCC_BG_WAIT_TARGET` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_BRIDGE_MIN_VERSION` | `modules/services/bridge_config/V2BridgeConfig.cs` |
| `JCC_BRIDGE_MODE` | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_BRIDGE_SESSION_INGRESS_URL` | `modules/services/bridge/session/main/core/BridgeMain.Helpers.cs`, `modules/services/bridge/session/main/core/BridgeRunOrchestrator.cs`, `modules/services/bridge/transport/shared/BridgeInit.cs` |
| `JCC_BRIDGE_USE_CCR_V2` | `modules/services/bridge/core/runtime/BridgeRuntimeGate.cs`, `modules/services/bridge/session/main/pipeline/middleware/WorkCcrV2RegisterMiddleware.cs` |
| `JCC_BRIEF` | `modules/composition/composition_tests/commands/BriefCommandTest.cs` |
| `JCC_BROWSER_AUTOMATION` | `modules/composition/composition/dependency_injection/core/ServiceRegistration.CoreServices.cs` |
| `JCC_BUILD_SINGLE_ENTRY` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_CAPABILITIES_DIR` | `modules/apps/engine/app/modules/CapabilityManifest.cs` |
| `JCC_CLI_AUDIT_LOG` | `modules/abstractions/abstractions_primitives_tools_tests/CliAuthorizationBrokerTests.cs` |
| `JCC_CLI_AUTH_PIPE` | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliBaseToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliHostToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolAuthorizationClient.cs` 等 8 处 |
| `JCC_CLI_AUTH_TOKEN` | `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliBaseToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliHostToolAuthorization.cs`, `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolAuthorizationClient.cs` 等 5 处 |
| `JCC_CLI_TOOLS_DIR` | `modules/apps/cli/core/commands/core/CliToolCommand.cs` |
| `JCC_CLOCK_MODE` | `modules/abstractions/infrastructure/time/ClockServiceFactory.cs` |
| `JCC_CLUSTER_DECOMPOSITION_OVERRIDE` | `modules/storage/clock/goal/core/goal_evaluator/DecomposabilityAnalyzer.cs` |
| `JCC_CLUSTER_MAX_CONCURRENCY` | `modules/abstractions/abstractions_primitives_models/src/models_agent/agent/cluster/ClusterExecutionOptions.cs` |
| `JCC_CLUSTER_TIMEOUT_SECONDS` | `modules/abstractions/abstractions_primitives_models/src/models_agent/agent/cluster/ClusterExecutionOptions.cs` |
| `JCC_CMD_PATH` | `modules/cognition/hands_shell/system_actuator/instances/CmdSystemActuator.cs` |
| `JCC_CODE_EXECUTION_MAX_MEMORY` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_CODE_EXECUTION_TIMEOUT` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_CONSOLE_MODE` | `modules/abstractions/infrastructure/io/console/ConsoleOutputFactory.cs` |
| `JCC_COORDINATOR_MODE` | `modules/cognition/prompts/core/SystemPromptProviderOptions.cs`, `modules/llm/agents_services_support/AgentRoleProfileRegistry.cs` |
| `JCC_CUSTOM_MODEL_OPTION` | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_CUSTOM_MODEL_OPTION_DESCRIPTION` | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_CUSTOM_MODEL_OPTION_NAME` | `modules/abstractions/abstractions_configuration/llm/ModelCatalog.cs` |
| `JCC_DEBUGLOG` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs`, `modules/abstractions/abstractions_utils/diagnostics/Diag.cs`, `modules/apps/cli/core/commands/core/Program.Diagnostics.cs` 等 6 处 |
| `JCC_DEBUG_TIMING` | `modules/abstractions/abstractions_utils/core/misc/PerfTimer.cs` |
| `JCC_DELETION_CAUTION_BYTES` | `modules/guard/guard_hooks/execution/interception/defense/DeletionConfirmNode.cs` |
| `JCC_DELETION_CONFIRM` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_DELETION_SCAN_BUDGET_MS` | `modules/guard/guard_hooks/execution/interception/defense/DeletionConfirmNode.cs` |
| `JCC_DELETION_SCAN_MAX_FILES` | `modules/guard/guard_hooks/execution/interception/defense/DeletionConfirmNode.cs` |
| `JCC_DIAG_TARGET` | `modules/abstractions/abstractions_utils/diagnostics/Diag.cs` |
| `JCC_DISABLE_RETRY` | `modules/cognition/brain_other_tests/query/core/QueryEngineTests.cs`, `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ExecutionSettings.cs`, `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_DISABLE_STREAMING_FALLBACK` | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs`, `modules/llm/core/dependency_injection/ServiceRegistration.cs` |
| `JCC_DI_TRACE` | `modules/abstractions/abstractions_utils/diagnostics/Diag.cs` |
| `JCC_DTOT` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_DTOT_DIR` | `modules/cognition/brain_query/query2/dtot/DToTGraphLoader.cs`, `modules/storage/clock/goal/core/goal_graph/DToTPolicyProvider.cs` |
| `JCC_DTOT_STATE_DIR` | `modules/cognition/brain_query/query2/dtot/DToTStateStore.cs` |
| `JCC_DUMP_MESSAGES` | `modules/cognition/brain_context_services/chat/core/MessageDumpMiddleware.cs`, `modules/cognition/brain_context_services/context/ChatFileContextService.cs`, `modules/cognition/brain_context_tests/context/ChatFileContextServiceDumpTests.cs` |
| `JCC_EAGER_TOOL_REGISTRATION` | `modules/composition/composition/dependency_injection/infrastructure/McpParts.cs` |
| `JCC_EFFORT_LEVEL` | `modules/composition/slash/ai/model/EffortCommand.cs` |
| `JCC_EMBEDDING_BACKEND` | `modules/perception/code_index/indexing/CodeIndexHyperParams.cs` |
| `JCC_ENABLE_OAUTH` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_ENABLE_STREAM_WATCHDOG` | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_ENDPOINT` | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs`, `modules/cognition/hands/network/RemoteTriggerService.cs`, `modules/composition/composition_tests/commands_wave123/VendorCommandTest.cs` 等 9 处 |
| `JCC_ENTRYPOINT` | `modules/services/bridge/core/runtime/ConcurrentSession.cs` |
| `JCC_EXEC_PATH` | `modules/composition/slash/transport/BridgeMainCommand.cs` |
| `JCC_EXPERIENCE_ADOPT` | `modules/composition/composition/improvement/ImprovementStore.cs` |
| `JCC_FAULT_AT` | `modules/abstractions/abstractions_primitives_attributes/src/parts/FaultInjection.cs` |
| `JCC_FILE_SYSTEM_MODE` | `modules/abstractions/infrastructure/io/file_system/FileSystemFactory.cs` |
| `JCC_FORCE_TERMINAL` | `modules/abstractions/infrastructure/utils/services/TestEnvironmentDetector.cs` |
| `JCC_FORCE_TTY` | `modules/apps/native_tui_host/Program.cs` |
| `JCC_GH_DEBUG` | `modules/tools/gh/GhHost.cs` |
| `JCC_GH_LOG_SHARDS` | `modules/tools/github_client/GitHubApiClient.LogStreams.cs` |
| `JCC_GH_MAX_CONCURRENCY` | `modules/tools/gh/log_fetcher/GitHubRunLogFilterRunner.cs` |
| `JCC_GH_NO_RANGE` | `modules/tools/gh/GhHost.cs` |
| `JCC_GH_PROGRESS` | `modules/tools/gh/GhSubCommand.cs` |
| `JCC_GITEA_API_BASE` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GITHUB_API_BASE` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GITHUB_API_FALLBACK_URLS` | `modules/tools/github_client/GitHubApiClient.PortCheck.cs` |
| `JCC_GITHUB_API_URL` | `modules/tools/github_client/GitHubApiClient.cs` |
| `JCC_GITHUB_HOST` | `modules/tools/github_client/GitHubApiClient.Transfers.cs` |
| `JCC_GITHUB_TOKEN` | `modules/cognition/hands_core/tool_handlers/dev_tools/handlers/GitToolHandlers.cs`, `modules/tools/github_client/GitHubApiClient.Auth.cs` |
| `JCC_GITHUB_UPLOADS_URL` | `modules/tools/github_client/GitHubApiClient.Transfers.cs` |
| `JCC_GITLAB_API_BASE` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_GIT_BASH_PATH` | `modules/cognition/hands_shell/system_actuator/instances/BashSystemActuator.cs` |
| `JCC_HTTP_MODE` | `modules/abstractions/infrastructure_http/HttpClientProviderFactory.cs`, `modules/mcp/mcp_tests/auth/McpAuthFallbackTests.cs` |
| `JCC_IMPROVEMENT_FILE` | `modules/apps/cli/core/commands/core/ExperienceCommand.cs`, `modules/composition/composition/improvement/ImprovementStore.cs` |
| `JCC_LANGUAGE` | `modules/abstractions/abstractions_utils/core/misc/LocalLanguageDetector.cs`, `modules/perception/vision_tests/tool_handlers/LocalLanguageDetectorTests.cs` |
| `JCC_LOG_LEVEL` | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs` |
| `JCC_LSP_REQUEST_TIMEOUT_SECONDS` | `modules/tools/cli_nodes/groups/code/private/LspConnection.cs` |
| `JCC_MAX_OUTPUT_CHARS` | `modules/abstractions/abstractions_primitives_models/src/models_chat/chat/ContentReplacementConstants.cs`, `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` |
| `JCC_MCP_REGISTRY_URL` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_MEETING_CONFIG` | `modules/llm/agents_configuration/MeetingConfigLoader.cs` |
| `JCC_MODEL_ID` | `modules/apps/cli/adapters/CliEventConsumer.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/apps/cli/core/services/CliSession.cs` 等 8 处 |
| `JCC_NODE_PROFILE` | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs`, `modules/apps/cli/core/commands/core/CliProfileGate.cs`, `modules/apps/cli/core/services/CliArg.cs` |
| `JCC_NON_STREAMING_TIMEOUT_MS` | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_NOTIFY_COMPACT` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_NO_MOUSE_TRACKING` | `modules/apps/native_tui_host/Program.cs` |
| `JCC_ONNX_MAX_SEQ_LEN` | `modules/composition/slash/guard/config/DoctorCommand.cs` |
| `JCC_ORGANIZATION_ID` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_OUTPUT_FORMAT` | `modules/apps/cli/core/commands/core/FlatSubCommandRouter.cs`, `modules/tools/gh/GhHelpers.cs`, `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` 等 4 处 |
| `JCC_PAGE_SIZE` | `modules/tools/gh/handlers/GitHubToolHandlers.Formatting.cs` |
| `JCC_PERMISSION_AUDIT_PATH` | `modules/guard/guard_security/services/classifiers/LlmAutoModeClassifier.cs` |
| `JCC_PERMISSION_MODE` | `modules/apps/cli/adapters/CliEventConsumer.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/guard/guard_permission/tool_handlers/core/PermissionChecker.cs` |
| `JCC_PLUGINS_FILE` | `modules/apps/engine/app/modules/PluginManifest.cs` |
| `JCC_POWERSHELL_PATH` | `modules/cognition/hands_shell/system_actuator/instances/PowerShellSystemActuator.cs` |
| `JCC_PROBE` | `modules/composition/pipelines/registration/DataDrivenPipelineComposition.Registration.cs` |
| `JCC_PROCESS_MODE` | `modules/abstractions/infrastructure/io/process/ProcessServiceFactory.cs` |
| `JCC_PROFILE` | `modules/guard/guard_configuration/core/mapping/EnvOverrideApplier.cs` |
| `JCC_PROFILE_DIR` | `modules/composition/composition/node_registry/profile/NodeProfileLoader.cs` |
| `JCC_PROMPT_DIR` | `modules/abstractions/abstractions_primitives_utils/src/prompts/PromptResourceLoader.cs` |
| `JCC_PROTOCOL` | `modules/guard/guard/configuration/services/ProviderSwitchService.cs`, `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_PYTHON_PATH` | `modules/cognition/hands_shell/system_actuator/instances/PythonSystemActuator.cs` |
| `JCC_REMOTE_MEMORY_DIR` | `modules/llm/agents_services_support/AgentMemoryService.cs` |
| `JCC_REMOTE_POLICY_ENDPOINT` | `modules/apps/cli/app/builder/ApplicationBuilder.cs` |
| `JCC_REMOTE_POLICY_KEY` | `modules/apps/cli/app/builder/ApplicationBuilder.cs` |
| `JCC_REMOTE_TRIGGER_TOKEN` | `modules/tools/cli_nodes/groups/system/private/SystemConfigCommands.cs` |
| `JCC_REPO_CASE_AUDIT` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_REPO_NAME` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_REPO_OWNER` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs` |
| `JCC_RESILIENCE_ENABLED` | `modules/llm/core/dependency_injection/ServiceRegistration.cs`, `modules/services/bridge/session/core/BridgeSubprocessManager.cs` |
| `JCC_RESILIENCE_WS_READ_TIMEOUT_MS` | `modules/services/bridge/server/BridgeServer.cs` |
| `JCC_RESUME_TIMEOUT_SECONDS` | `modules/composition/composition/dependency_injection/core/CoreParts.cs` |
| `JCC_RG_EXE` | `modules/tools/cli_nodes/groups/search/private/SearchCommands.cs` |
| `JCC_ROUND_GATE` | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_ROUND_GATE_MAX_REJECT` | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_ROUND_GATE_STRICT` | `modules/abstractions/abstractions_utils/core/misc/RoundGatePolicy.cs` |
| `JCC_RUN_LOG_FETCHER` | `modules/tools/gh/log_fetcher/GitHubRunLogFilterRunner.cs` |
| `JCC_SANDBOX_ENABLED` | `modules/cognition/hands_shell/shell/handlers/tool_handlers/ShellToolBase.cs` |
| `JCC_SANDBOX_MODE` | `modules/guard/guard_sandbox/core/SandboxLifecycleActor.cs`, `modules/guard/guard_sandbox/core/SandboxManager.cs`, `modules/guard/guard_sandbox/core/SandboxProviderBase.cs` |
| `JCC_SERVICES_DIR` | `modules/composition/composition/dependency_injection/core/ServicePartsLoader.cs` |
| `JCC_SESSION_KIND` | `modules/services/bridge/core/runtime/ConcurrentSession.cs` |
| `JCC_SETTINGS_FILE_NAME` | `modules/tools/cli_nodes/groups/web/private/WebLlm.cs` |
| `JCC_SHELL_PREFIX` | `modules/cognition/hands_shell/system_actuator/instances/BashSystemActuator.cs` |
| `JCC_SKIP_CODE_INDEX` | `modules/apps/cli/entry/startup/core/SessionInitStep.cs` |
| `JCC_SKIP_MODEL_FETCH` | `modules/apps/engine/app/builder/EngineSessionFactory.cs` |
| `JCC_SNAPSHOT_UPDATE` | `modules/cognition/brain_prompts_tests/SystemPromptSectionSnapshotTests.cs` |
| `JCC_STATE_FILE_PATH` | `modules/guard/guard_configuration/core/mapping/SettingsMapper.cs` |
| `JCC_STREAM_IDLE_TIMEOUT_MS` | `modules/llm/core/adapters/llm/fallback/StreamingFallbackConfig.cs` |
| `JCC_SUBAGENT_MODEL` | `modules/cognition/prompts/core/SystemPromptProviderOptions.cs`, `modules/llm/agents_spawn/unified/ContextSetupMiddleware.cs` |
| `JCC_SUBPROCESS_ENV_SCRUB` | `modules/cognition/hands_shell/shell/services/SubprocessEnvCleaner.cs` |
| `JCC_TEAM_ROUND_ROBIN` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs`, `modules/llm/agents_tests/agents/coordinator/agent_tests/MeetingAssemblerTests.cs` |
| `JCC_TEAM_WATERLINE` | `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` |
| `JCC_TELEMETRY_ENABLED` | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_EXPORT` | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_METRICS` | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TELEMETRY_TRACING` | `modules/abstractions/abstractions_models/models/models_telemetry/telemetry/TelemetryConfig.cs` |
| `JCC_TOOL_EXE_DIR` | `modules/apps/cli/core/commands/core/CliToolCommand.cs` |
| `JCC_TOOL_SELFTEST` | `modules/composition/composition/dependency_injection/infrastructure/McpParts.cs` |
| `JCC_TRANSPORT_CB_COOLDOWN_MS` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CB_THRESHOLD` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CHAIN_TIMEOUT_MS` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CIRCUIT_BREAKER` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRANSPORT_CONNECT_TIMEOUT_MS` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs`, `modules/mcp/mcp_tests/core/a_to_t/TransportFallbackConfigTests.cs` |
| `JCC_TRANSPORT_FALLBACK` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs`, `modules/mcp/mcp_tests/core/a_to_t/TransportFallbackConfigTests.cs` |
| `JCC_TRANSPORT_HEALTH_CHECK` | `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` |
| `JCC_TRUSTED_DEVICE_TOKEN` | `modules/services/bridge_tests/bridge/core/bridge/BridgeDeviceTokenServiceTests.cs` |
| `JCC_TUI_PERMISSION_PROBE` | `modules/apps/native_tui_host/TuiPermissionProbe.cs` |
| `JCC_TUI_TAB_STATUS` | `modules/apps/native_tui_host/Program.cs` |
| `JCC_UPDATE_CHANNEL` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs`, `modules/cognition/hands/integration/core/UpgradeService.cs` |
| `JCC_UPDATE_MANIFEST_URL` | `modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs`, `modules/cognition/hands/integration/core/UpgradeService.cs` |
| `JCC_UPDATE_SOURCE_TYPE` | `modules/cognition/hands/integration/core/UpgradeService.cs` |
| `JCC_USER_TYPE` | `modules/abstractions/infrastructure/shell/ShellToolGateService.cs` |
| `JCC_USE_POWERSHELL_TOOL` | `modules/abstractions/infrastructure/shell/ShellToolGateService.cs` |
| `JCC_VENDOR` | `modules/apps/cli/core/output/SdkModelSwitchApplier.cs`, `modules/apps/cli/core/services/CliArg.cs`, `modules/apps/cli/core/services/CliSession.cs` 等 11 处 |
| `JCC_WEB_SEARCH_ALLOW_PUBLIC_FALLBACK` | `modules/cognition/hands_web/web/search_providers/providers/subagent/SubAgentSearchProvider.cs` |

---

生成：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`
