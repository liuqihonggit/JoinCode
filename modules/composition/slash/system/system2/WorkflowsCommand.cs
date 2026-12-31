namespace JoinCode.ChatCommands;

/// <summary>
/// /workflows 命令 — 管理工作流
/// 通过 IPluginManager 与 IWorkflowTaskExecutor 执行 list、run、status 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Workflows, Description = "管理工作流", Usage = "/workflows [list|run|resume|status] [name]", Category = ChatCommandCategory.System, ArgumentHint = "[list|run|resume|status]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "工作流操作", Enum = new[] { "list", "run", "resume", "status" })]
[ChatCommandArg("name", Type = "string", Description = "run / resume 工作流名 / status 工作流 ID")]
public sealed class WorkflowsCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /workflows 命令 — 根据子操作分发列出、运行、断点恢复、查询状态
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数、服务容器、取消令牌等</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        var resumeEnabled = JccFeatureFlags.WorkflowResumeEnabled;
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine(resumeEnabled ? "支持: list, run <name>, resume <name>, status <id>" : "支持: list, run <name>, status <id>");
            return ChatCommandResult.Continue();
        }

        if (string.IsNullOrEmpty(args)) {
            return ListWorkflows(context.GetCommandServices().PluginManager);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "list", out var listArgs)) {
            return HandleListSubCommand(listArgs, context);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "run", out var name)) {
            name = ChatCommandBase.Unquote(name);
            if (string.IsNullOrEmpty(name) || ChatCommandBase.IsHelpFlag(name)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsRunUsage));
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
                return ChatCommandResult.Continue();
            }
            return await RunWorkflowAsync(context, name).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "status", out var workflowId)) {
            workflowId = ChatCommandBase.Unquote(workflowId);
            if (string.IsNullOrEmpty(workflowId) || ChatCommandBase.IsHelpFlag(workflowId)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStatusUsage));
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
                return ChatCommandResult.Continue();
            }
            return await GetWorkflowStatusAsync(context, WorkflowId.From(workflowId)).ConfigureAwait(false);
        }

        if (resumeEnabled && ChatCommandBase.TryTakeSubCommand(args, "resume", out var resumeName)) {
            resumeName = ChatCommandBase.Unquote(resumeName);
            if (string.IsNullOrEmpty(resumeName) || ChatCommandBase.IsHelpFlag(resumeName)) {
                TerminalHelper.WriteLine("用法: /workflows resume <name>");
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
                return ChatCommandResult.Continue();
            }
            return await ResumeWorkflowAsync(context, resumeName).ConfigureAwait(false);
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsUnknownAction, args));
        TerminalHelper.WriteLine(resumeEnabled
            ? "支持：list, run, resume, status"
            : L.T(StringKey.HostWorkflowsSupportedActions));
        return ChatCommandResult.Continue();
    }

    private ChatCommandResult HandleListSubCommand(string listArgs, ChatCommandContext context) {
        if (ChatCommandBase.IsHelpFlag(listArgs)) {
            TerminalHelper.WriteLine("用法: /workflows list");
            return ChatCommandResult.Continue();
        }
        if (!string.IsNullOrEmpty(listArgs)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {listArgs}。用法: /workflows list{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        return ListWorkflows(context.GetCommandServices().PluginManager);
    }

    private static ChatCommandResult ListWorkflows(IPluginManager? pluginManager) {
        TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHeader));
        TerminalHelper.NewLine();

        if (pluginManager is not null) {
            var workflowPlugins = pluginManager.LoadedWorkflowPluginNames;

            if (workflowPlugins.Count > 0) {
                // 插件名来自字典枚举，顺序每次启动都可能不同；与 /plugins 保持一致按名称排序
                foreach (var name in workflowPlugins.OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)) {
                    TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsLoadedWorkflow, name));
                }
            } else {
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsNoLoadedWorkflows));
            }
        } else {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginManagerNotInitialized));
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsRunHint));
        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> RunWorkflowAsync(ChatCommandContext context, string name) {
        var executor = context.GetCommandServices().WorkflowTaskExecutor;
        if (executor is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutorNotInitialized));
            return ChatCommandResult.Continue();
        }

        var pluginManager = context.GetCommandServices().PluginManager;
        if (pluginManager is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginManagerNull));
            return ChatCommandResult.Continue();
        }

        // TASK065 断层9 — pluginHost 是 PluginManager 字典持有的共享宿主（借用不拥有生命周期），
        // is-pattern 变量只读传递；原 await using 会在命令结束时卸载插件宿主+插件容器
        if (pluginManager.GetWorkflowPlugin(name) is not { } pluginHost) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginNotFound, name));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
            return ChatCommandResult.Continue();
        }

        return await ExecuteWorkflowPluginAsync(executor, pluginHost, name, context.CancellationToken).ConfigureAwait(false);
    }

    private static async Task<ChatCommandResult> ResumeWorkflowAsync(ChatCommandContext context, string name) {
        var executor = context.GetCommandServices().WorkflowTaskExecutor;
        if (executor is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutorNotInitialized));
            return ChatCommandResult.Continue();
        }

        var pluginManager = context.GetCommandServices().PluginManager;
        if (pluginManager is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginManagerNull));
            return ChatCommandResult.Continue();
        }

        if (pluginManager.GetWorkflowPlugin(name) is not { } pluginHost) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginNotFound, name));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
            return ChatCommandResult.Continue();
        }

        var definition = pluginHost.GetService<WorkflowDefinition>();
        if (definition is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginNoDefinition, name));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginRegisterDefinition));
            return ChatCommandResult.Continue();
        }

        return await ResumeFromCheckpointAsync(executor, pluginHost, name, definition, context.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>断点恢复：快照里有未完成步骤才续跑，执行器按快照跳过已完成 / 已跳过的步骤。</summary>
    private static async Task<ChatCommandResult> ResumeFromCheckpointAsync(
        IWorkflowTaskExecutor executor, WorkflowPluginHost pluginHost, string name, WorkflowDefinition definition, CancellationToken ct) {
        WorkflowSnapshot? snapshot;
        try {
            snapshot = await executor.LoadCheckpointAsync(definition.WorkflowId, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("读取工作流断点", ex);
            return ChatCommandResult.Continue();
        }

        var brief = WorkflowResumeBrief.Describe(definition, snapshot);
        if (!brief.HasCheckpoint || brief.AllDone) {
            TerminalHelper.WriteLine(brief.HasCheckpoint
                ? $"工作流 {name} 的步骤已全部完成，无需恢复"
                : $"工作流 {name} 没有可恢复的断点（上次运行未失败或未留下快照），请用 /workflows run {name} 从头执行");
            return ChatCommandResult.Continue();
        }

        if (JccFeatureFlags.WorkflowResumeReportEnabled) {
            TerminalHelper.WriteLine($"从断点恢复工作流 {name}：已完成 {brief.RestorableCount}/{brief.TotalCount} 步，下一步 {brief.NextStepId ?? "-"}");
        }
        return await ExecuteWorkflowPluginAsync(executor, pluginHost, name, ct).ConfigureAwait(false);
    }

    /// <summary>执行工作流插件定义（TASK065 断层9 — pluginHost 借用段提取，传参所有权转移）。</summary>
    private static async Task<ChatCommandResult> ExecuteWorkflowPluginAsync(
        IWorkflowTaskExecutor executor, WorkflowPluginHost pluginHost, string name, CancellationToken ct) {
        var definition = pluginHost.GetService<WorkflowDefinition>();
        if (definition is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginNoDefinition, name));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsPluginRegisterDefinition));
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsRunning, name, definition.Steps.Count));
        TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutionMode, definition.ExecutionMode));
        TerminalHelper.NewLine();

        try {
            var result = await executor.ExecuteWorkflowAsync(definition, ct).ConfigureAwait(false);

            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutionComplete, result.Status));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsWorkflowId, result.WorkflowId));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsDuration, result.Duration.TotalMilliseconds));

            if (result.ErrorMessage is not null) {
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsError, result.ErrorMessage));
            }

            var completedSteps = result.StepResults.Count;
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStepResults, completedSteps, definition.Steps.Count));

            foreach (var kvp in result.StepResults) {
                var value = kvp.Value.ValueKind == JsonValueKind.Null ? L.T(StringKey.HostWorkflowsNoResult) : kvp.Value.GetRawText() ?? string.Empty;
                if (value.Length > 100) {
                    value = string.Concat(value.AsSpan(0, 97), "...");
                }
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStepResult, kvp.Key, value));
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutionCancelled));
        } catch (Exception ex) {
            ChatCommandBase.HandleError("工作流执行", ex);
        }

        return ChatCommandResult.Continue();
    }

    private static async Task<ChatCommandResult> GetWorkflowStatusAsync(ChatCommandContext context, WorkflowId workflowId) {
        var executor = context.GetCommandServices().WorkflowTaskExecutor;
        if (executor is null) {
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsExecutorNotInitialized));
            return ChatCommandResult.Continue();
        }

        try {
            var status = await executor.GetWorkflowStatusAsync(workflowId, context.CancellationToken).ConfigureAwait(false);

            // 执行器对未知 id 返回 Failed/0 步骤的占位对象，不能直接展示成真实失败
            if (status.TotalSteps == 0 && status.StepStatuses.Count == 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostWorkflowsStatusNotFound, workflowId)}{AnsiStyleEnumConstants.Reset}");
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsListHint));
                TerminalHelper.WriteLine($"{TerminalColors.Muted}工作流 ID 来自 /workflows run 的输出{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStatusHeader, workflowId));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStateLabel, status.State));
            TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsProgress, status.CompletedSteps, status.TotalSteps));

            if (status.StepStatuses.Count > 0) {
                TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStepDetails));
                foreach (var kvp in status.StepStatuses) {
                    var stepStatus = kvp.Value;
                    var duration = stepStatus.Duration.HasValue ? $" ({stepStatus.Duration.Value.TotalMilliseconds:F0}ms)" : "";
                    var error = stepStatus.Error is not null ? $" - 错误: {stepStatus.Error}" : "";
                    TerminalHelper.WriteLine(L.T(StringKey.HostWorkflowsStepStatusDetail, kvp.Key, stepStatus.State, duration, error));
                }
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("查询工作流状态", ex);
        }

        return ChatCommandResult.Continue();
    }
}