namespace Core.Query;

public sealed partial class QueryEngine {
    private static readonly ConcurrentDictionary<string, string> s_roundZeroInstallTasks = new(StringComparer.Ordinal);

    /// <summary>
    /// 第 0 轮缺失工具的全后台自动安装（DSG074）— 由全后台工具任务宿主托管安装进程，完成后经既有完成回灌叫醒当前会话。
    /// </summary>
    private IReadOnlyList<EnvironmentFact> StartRoundZeroBackgroundInstalls(
        IReadOnlyList<EnvironmentFact> facts, string cwd, RuntimeRoundZeroConfig config, QueryMiddlewareContext context) {
        var host = _serviceProvider?.GetService<IToolTaskHost>();
        if (host is null) return facts;
        var updated = new EnvironmentFact[facts.Count];
        for (var i = 0; i < facts.Count; i++) {
            var fact = facts[i];
            updated[i] = fact.Kind == EnvironmentFactKind.Tool && !fact.Present && fact.RecommendedForProject
                ? StartSingleBackgroundInstall(fact, host, cwd, config, context)
                : fact;
        }
        return updated;
    }

    private EnvironmentFact StartSingleBackgroundInstall(
        EnvironmentFact fact, IToolTaskHost host, string cwd, RuntimeRoundZeroConfig config, QueryMiddlewareContext context) {
        if (!EnvironmentInstallCatalog.TryGetPlan(fact.Name, out var plan) || !plan.AutoInstallable)
            return fact;
        if (s_roundZeroInstallTasks.TryGetValue(fact.Name, out var existingId) && host.TryGet(TaskId.From(existingId)) is { } existing) {
            if (existing.Status == ToolTaskStatus.Running) return fact with { InstallTaskId = TaskId.From(existingId) };
            if (existing.Status is ToolTaskStatus.Failed or ToolTaskStatus.Cancelled or ToolTaskStatus.Abandoned)
                return fact; // 已失败/取消不自动重试，回退为推荐安装命令，避免每轮重复拉起安装
        }
        var owner = SubAgentContext.Current;
        var ownerAgentId = owner?.AgentId is { IsEmpty: false } ownerId ? ownerId : AgentId.From("main");
        var bot = owner is null ? "coordinator" : owner.Variant?.ToValue() ?? owner.Role.ToValue();
        var taskName = "environment_install";
        var sessionId = context.Options?.SessionId;
        var handle = host.Start(
            new ToolTaskStartOptions(taskName, "system", sessionId, $"后台安装 {fact.Name}", OwnerAgentId: ownerAgentId, Bot: bot),
            innerToken => RunBackgroundInstallAsync(plan, fact.Name, cwd, config, innerToken));
        s_roundZeroInstallTasks[fact.Name] = handle.TaskId.Value;
        ScheduleCompletionWake(handle, host, taskName, sessionId);
        Diag.WriteLine($"[PERCEPTION-ENV] round0 background install started tool={fact.Name} task={handle.TaskId} cmd={plan.DisplayCommand}");
        return fact with { InstallTaskId = handle.TaskId };
    }

    private async Task<ToolResult> RunBackgroundInstallAsync(
        EnvironmentInstallPlan plan, string toolName, string cwd, RuntimeRoundZeroConfig config, CancellationToken ct) {
        var process = _serviceProvider?.GetService<IProcessService>() ?? global::IO.ProcessService.ProcessServiceFactory.Create();
        ProcessResult result;
        try {
            result = await process.ExecuteAsync(new ProcessOptions {
                FileName = plan.Executable,
                ArgumentList = plan.Arguments,
                WorkingDirectory = cwd,
                TimeoutMs = config.InstallTimeoutMs,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText($"后台环境安装 {toolName} 启动失败: {ex.Message}").Build();
        }
        EnvironmentRoundZeroProbe.Default.InvalidateToolCache();
        var probeConfig = config with { Tools = [toolName], InstructionFiles = [] };
        var facts = await EnvironmentRoundZeroProbe.Default.ProbeAsync(cwd, probeConfig, ct).ConfigureAwait(false);
        var nowFact = facts.FirstOrDefault(static f => f.Kind == EnvironmentFactKind.Tool);
        if (result.Success && nowFact is { Present: true })
            return ToolResultBuilder.Success().WithText($"后台环境安装完成: {toolName} 已安装 版本={nowFact.Version ?? "未知"}").Build();
        var errorText = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        if (errorText.Length > 300) errorText = errorText[..300] + "…";
        return ToolResultBuilder.Error()
            .WithText($"后台环境安装失败: {toolName} exit={result.ExitCode} {(string.IsNullOrWhiteSpace(errorText) ? string.Empty : errorText)}")
            .Build();
    }
}
