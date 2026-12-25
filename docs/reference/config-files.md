# 配置文件与目录

> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，**不要手改**；改命令/参数请改源码特性后重新生成。

全部路径的唯一真相在 `AppDataPaths.cs`；文件名由 `SettingsLoader` 的读写点决定。
配置树布局见 ADR 0176，供应商内置预设见 ADR 0197（`resources/guard/vendor_inferences.yml`）。

## 目录树（ADR 0176 树状布局）

```text
~/.jcc/
├── auth.yml
├── settings.yml
├── global.yml
├── project_rules.md
├── scheduled_tasks.json
├── trusted_folders.json
├── session.meta.json
├── connections.yml
├── auth.yml
├── managed/managed-settings.yml
├── providers_llm/<供应商>/config.yml
├── providers_llm/<供应商>/models.yml
├── providers_search/<供应商>/config.yml
```

第一组是 `AppDataPaths.Files` 槽位的默认文件名（按各自属性组合落盘，MCP 相关实际位于 `mcp/` 子目录），第二组是 `SettingsLoader` 里带目录前缀的子文件。

读取顺序：`settings.yml` 本体 → 合并 `providers_llm/<供应商>/config.yml` + `models.yml` → 合并 `current/`。
只有 `SettingsLoader.LoadUserSettingsFromDirAsync` 会合并子文件；`ConfigLoader.LoadSettingsJsonAsync` 只读本体（Hub 曾因误用后者导致供应商目录恒空，TASK185 真机复现）。

## 路径槽位与默认值

| 槽位 | 覆盖用环境变量 | 默认值 |
|---|---|---|
| `<root>` | `JCC_APP_DATA_FOLDER` | `.jcc` |
| `RulesFolderName` | `JCC_RULES_FOLDER_NAME` | `rules` |
| `TeamsFolderName` | `JCC_TEAMS_FOLDER_NAME` | `teams` |
| `TasksFolderName` | `JCC_TASKS_FOLDER_NAME` | `tasks` |
| `WorktreesFolderName` | `JCC_WORKTREES_FOLDER_NAME` | `worktrees` |
| `AgentsFolderName` | `JCC_AGENTS_FOLDER_NAME` | `agents` |
| `SessionsFolderName` | `JCC_SESSIONS_FOLDER_NAME` | `sessions` |
| `CommandsFolderName` | `JCC_COMMANDS_FOLDER_NAME` | `commands` |
| `MailboxFolderName` | `JCC_MAILBOX_FOLDER_NAME` | `mailbox` |
| `FileHistoryFolderName` | `JCC_FILE_HISTORY_FOLDER_NAME` | `file-history` |
| `PlansFolderName` | `JCC_PLANS_FOLDER_NAME` | `plans` |
| `ToolResultsFolderName` | `JCC_TOOL_RESULTS_FOLDER_NAME` | `tool-results` |
| `McpFolderName` | `JCC_MCP_FOLDER_NAME` | `mcp` |
| `AuthFileName` | `JCC_AUTH_FILE_NAME` | `auth.yml` |
| `SettingsFileName` | `JCC_SETTINGS_FILE_NAME` | `settings.yml` |
| `GlobalConfigFileName` | `JCC_GLOBAL_CONFIG_FILE_NAME` | `global.yml` |
| `ProjectRulesFileName` | `JCC_PROJECT_RULES_FILE_NAME` | `project_rules.md` |
| `ScheduledTasksFileName` | `JCC_SCHEDULED_TASKS_FILE_NAME` | `scheduled_tasks.json` |
| `TrustedFoldersFileName` | `JCC_TRUSTED_FOLDERS_FILE_NAME` | `trusted_folders.json` |
| `SessionMetaFileName` | `JCC_SESSION_META_FILE_NAME` | `session.meta.json` |
| `McpConnectionsFileName` | `JCC_MCP_CONNECTIONS_FILE_NAME` | `connections.yml` |
| `McpAuthFileName` | `JCC_MCP_AUTH_FILE_NAME` | `auth.yml` |

## 派生路径（代码内属性 → 组合表达式）

| 属性 | 说明 | 组合 |
|---|---|---|
| `AuthFilePath` | — | `Path.Combine(JccDirectory, Files.AuthFileName)` |
| `SettingsFilePath` | — | `Path.Combine(JccDirectory, Files.SettingsFileName)` |
| `GlobalConfigFilePath` | 获取全局配置文件的完整路径。 | `Path.Combine(JccDirectory, Files.GlobalConfigFileName)` |
| `TrustedFoldersFilePath` | 获取信任目录记录文件的完整路径。 | `Path.Combine(JccDirectory, Files.TrustedFoldersFileName)` |
| `ConfigMigrationsFilePath` | — | `Path.Combine(JccDirectory, "config-migrations.yml")` |
| `TokensDirectory` | — | `Path.Combine(JccDirectory, "tokens")` |
| `ProjectConfigFolderName` | — | `".jcc"` |
| `LocalSettingsRelativePath` | — | `$"{ProjectConfigFolderName}/{LocalSettingsFileName}"` |
| `CommandsDirectory` | 用户级自定义命令目录：<c>~/.jcc/commands/</c>。 | `Path.Combine(JccDirectory, Folders.CommandsFolderName)` |
| `SkillsDirectory` | 用户级技能目录：<c>~/.jcc/skills/</c>。 | `Path.Combine(JccDirectory, "skills")` |
| `WorktreeFolderName` | — | `Folders.WorktreesFolderName` |
| `CronTasksDirectory` | 用户级 cron 定时任务目录: ~/.jcc/cron-tasks/ | `Path.Combine(JccDirectory, "cron-tasks")` |
| `MemdirDirectory` | 用户级记忆存储目录: ~/.jcc/memdir/ | `Path.Combine(JccDirectory, "memdir")` |
| `CostTrackingFilePath` | 用户级成本跟踪文件: ~/.jcc/cost-tracking.json | `Path.Combine(JccDirectory, "cost-tracking.json")` |
| `CostsDirectory` | 用户级成本跟踪目录: ~/.jcc/costs/ | `Path.Combine(JccDirectory, "costs")` |
| `SessionsDirectory` | 用户级会话历史目录: ~/.jcc/sessions/ | `Path.Combine(JccDirectory, Folders.SessionsFolderName)` |
| `FileHistoryDirectory` | 用户级文件编辑历史目录: ~/.jcc/file-history/ | `Path.Combine(JccDirectory, Folders.FileHistoryFolderName)` |
| `PasteCacheDirectory` | 用户级大文本粘贴缓存目录: ~/.jcc/paste-cache/ | `Path.Combine(JccDirectory, "paste-cache")` |
| `ShellSnapshotsDirectory` | 用户级 Shell 快照目录: ~/.jcc/shell-snapshots/ | `Path.Combine(JccDirectory, "shell-snapshots")` |
| `PlansDirectory` | 用户级计划文件目录: ~/.jcc/plans/ | `Path.Combine(JccDirectory, Folders.PlansFolderName)` |
| `TasksDirectory` | 用户级任务存储目录: ~/.jcc/tasks/ | `Path.Combine(JccDirectory, Folders.TasksFolderName)` |
| `TeamsDirectory` | 用户级团队配置目录: ~/.jcc/teams/ | `Path.Combine(JccDirectory, Folders.TeamsFolderName)` |
| `McpDirectory` | 用户级 MCP 配置目录: ~/.jcc/mcp/ | `Path.Combine(JccDirectory, Folders.McpFolderName)` |
| `ToolTemplatesDirectory` | 用户级工具模板目录: ~/.jcc/tool-templates/ | `Path.Combine(JccDirectory, "tool-templates")` |
| `AgentsDirectory` | 用户级 Agent 状态目录: ~/.jcc/agents/ | `Path.Combine(JccDirectory, Folders.AgentsFolderName)` |
| `SourceDirectory` | 用户级源代码克隆目录: ~/.jcc/source/ | `Path.Combine(JccDirectory, "source")` |
| `KeywordSectionsFilePath` | 用户级关键词配置文件: ~/.jcc/keyword-sections.yml | `Path.Combine(JccDirectory, "keyword-sections.yml")` |
| `LspServersFilePath` | 用户级 LSP 服务器配置文件: ~/.jcc/lsp-servers.yml | `Path.Combine(JccDirectory, "lsp-servers.yml")` |
| `OutputStylesDirectory` | 用户级输出风格目录: ~/.jcc/output-styles/（B类 outputStyle 键 — 自定义风格 *.md，对齐 TS） | `Path.Combine(JccDirectory, "output-styles")` |
| `DshSettingsFilePath` | 用户级 DSH 前端设置文件: ~/.jcc/dsh-settings.yml | `Path.Combine(JccDirectory, "dsh-settings.yml")` |
| `GuiPreferencesFilePath` | 用户级 GUI 偏好文件: ~/.jcc/gui-preferences.yml | `Path.Combine(JccDirectory, "gui-preferences.yml")` |
| `OnboardingCompleteFilePath` | 用户级引导完成标记文件: ~/.jcc/onboarding_complete.json | `Path.Combine(JccDirectory, "onboarding_complete.json")` |
| `DshWorkspacesFilePath` | 用户级 DSH 前端工作区注册表: ~/.jcc/dsh-workspaces.json（ADR 0143） | `Path.Combine(JccDirectory, "dsh-workspaces.json")` |
| `UserRuntimeDirectory` | 用户级运行时目录: ~/.jcc/runtime/ — 持久性运行日志、崩溃快照、工具结果溢出等（ADR 0055） | `Path.Combine(JccDirectory, "runtime")` |
| `UserRuntimeErrorLogPath` | 用户级运行时错误日志: ~/.jcc/runtime/jcc_error.log（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "jcc_error.log")` |
| `UserRuntimeAwaitTimeoutLogPath` | 用户级运行时 --await 超时日志: ~/.jcc/runtime/jcc_await_timeout.log（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "jcc_await_timeout.log")` |
| `UserRuntimeCrashDumpsDirectory` | 用户级运行时崩溃快照目录: ~/.jcc/runtime/crash-dumps/（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "crash-dumps")` |
| `UserRuntimeToolResultsDirectory` | 用户级运行时工具结果溢出目录: ~/.jcc/runtime/tool-results/（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "tool-results")` |
| `UserRuntimeJccTuiDiagDirectory` | 用户级运行时 TUI 诊断目录: ~/.jcc/runtime/jcctui_diag/（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "jcctui_diag")` |
| `UserRuntimeClipboardDirectory` | 用户级运行时剪贴板回退目录: ~/.jcc/runtime/clipboard/（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "clipboard")` |
| `UserRuntimeMacrosDirectory` | 用户级运行时宏文件目录: ~/.jcc/runtime/macros/（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "macros")` |
| `UserRuntimePerfLogPath` | 用户级运行时性能埋点日志: ~/.jcc/runtime/perf.log（ADR 0055） | `Path.Combine(UserRuntimeDirectory, "perf.log")` |
| `AnalyticsDirectory` | 用户级遥测分析目录: ~/.jcc/analytics/ — 遥测事件 JSONL 文件（ADR 0055） | `Path.Combine(JccDirectory, "analytics")` |
| `ProjectJccDirectory` | 项目级 .jcc 目录: {cwd}/.jcc/ | `Path.Combine(Environment.CurrentDirectory, ProjectConfigFolderName)` |
| `WorkflowStatesDirectory` | 项目级工作流状态目录: {cwd}/.jcc/workflow-states/ | `Path.Combine(ProjectJccDirectory, "workflow-states")` |
| `RuntimeTasksDirectory` | 项目级运行时任务目录: {cwd}/.jcc/runtime-tasks/ | `Path.Combine(ProjectJccDirectory, "runtime-tasks")` |
| `GoalStateDirectory` | 项目级目标状态目录: {cwd}/.jcc/goal-state/ | `Path.Combine(ProjectJccDirectory, "goal-state")` |
| `SwarmStateDirectory` | 项目级蜂群状态目录: {cwd}/.jcc/swarm-state/ | `Path.Combine(ProjectJccDirectory, "swarm-state")` |
| `DotEnvDirectory` | 项目级 .env 配置目录: {cwd}/.jcc/.env/ | `Path.Combine(ProjectJccDirectory, ".env")` |
| `UpdateContentDirectory` | 项目级更新内容目录: {cwd}/.jcc/UpdateContent/ | `Path.Combine(ProjectJccDirectory, "UpdateContent")` |
| `DumpsDirectory` | 项目级转储目录: {cwd}/.jcc/dumps/ | `Path.Combine(ProjectJccDirectory, "dumps")` |
| `GhCacheDirectory` | — | `Path.Combine(JccDirectory, "gh_cache")` |
| `ReflexionDirectory` | 项目级反思记忆目录: {cwd}/.jcc/reflexion/ | `Path.Combine(ProjectJccDirectory, "reflexion")` |
| `DiagDirectory` | 项目级诊断目录: {cwd}/.jcc/diag/ | `Path.Combine(ProjectJccDirectory, "diag")` |
| `MemoryDirectory` | 项目级团队记忆目录: {cwd}/.jcc/memory/ | `Path.Combine(ProjectJccDirectory, "memory")` |
| `TodoDirectory` | 项目级 TODO 目录: {cwd}/.jcc/todo/ | `Path.Combine(ProjectJccDirectory, "todo")` |
| `ModeDirectory` | 项目级模式目录: {cwd}/.jcc/mode/ | `Path.Combine(ProjectJccDirectory, "mode")` |
| `PermissionDirectory` | 项目级权限规则目录: {cwd}/.jcc/permission/ | `Path.Combine(ProjectJccDirectory, "permission")` |
| `StructuredOutputDirectory` | 项目级结构化输出目录: {cwd}/.jcc/structured-output/ | `Path.Combine(ProjectJccDirectory, "structured-output")` |
| `CodeIndexDirectory` | 项目级代码索引目录: {cwd}/.jcc/code-index/ | `Path.Combine(ProjectJccDirectory, "code-index")` |
| `WorktreesDirectory` | 项目级 worktree 目录: {cwd}/.jcc/worktrees/ | `Path.Combine(ProjectJccDirectory, Folders.WorktreesFolderName)` |
| `RuntimeDirectory` | exe级 native DLL 目录: {AppContext.BaseDirectory}/runtime/ | `Path.Combine(AppContext.BaseDirectory, "runtime")` |

---

生成：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`
