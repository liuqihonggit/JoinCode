namespace JoinCode.Gui.Hosting;

internal sealed partial class JccChatSession {
    /// <summary>
    /// 获取后台子代理快照 — IAgentService 运行列表 + 活跃 fork 归并（forkId 亦为合法终止键）
    /// </summary>
    public async Task<IReadOnlyList<BackgroundAgentInfo>> GetBackgroundAgentsAsync(CancellationToken cancellationToken = default) {
        var result = new List<BackgroundAgentInfo>();

        var agentService = _services.GetService<IAgentService>();
        if (agentService is not null) {
            foreach (var info in await agentService.GetRunningAgentsAsync(cancellationToken)) {
                result.Add(new BackgroundAgentInfo(
                    info.Id,
                    Name: info.DisplayName ?? info.Variant?.ToString() ?? info.Role.ToString().ToLowerInvariant(),
                    Description: info.Description,
                    State: info.State,
                    StartedAt: info.StartedAt,
                    ToolUseCount: info.ToolUseCount,
                    TokenCount: info.TokenCount,
                    Activities: info.Activities,
                    LastActivityText: info.LastActivityText,
                    FinalOutput: info.FinalOutput,
                    IsSuccess: info.IsSuccess,
                    ExecutionTimeMs: info.ExecutionTimeMs,
                    Role: info.Role.ToString().ToLowerInvariant()));
            }
        }

        var forkManager = _services.GetService<IForkSubAgentManager>();
        if (forkManager is not null) {
            foreach (var fork in await forkManager.GetActiveForksAsync(cancellationToken)) {
                if (fork.State != ForkState.Running)
                    continue;
                result.Add(new BackgroundAgentInfo(
                    fork.ForkId.Value,
                    Name: "fork",
                    Description: $"fork {fork.ForkId}",
                    State: AgentStatus.Running,
                    StartedAt: fork.CreatedAt,
                    ToolUseCount: 0,
                    TokenCount: 0,
                    Activities: Array.Empty<AgentActivityEntry>(),
                    LastActivityText: null,
                    FinalOutput: fork.Result,
                    IsSuccess: fork.State == ForkState.Completed ? true : null,
                    ExecutionTimeMs: null,
                    Role: "fork"));
            }
        }

        return result;
    }

    /// <summary>
    /// 获取后台工具任务快照 — 托管工具的 Pending 行（ADR 0173 §8.7 风险 3）。
    /// <para>只取本会话：宿主按 sessionId 过滤，避免把别的会话的任务显示到当前面板。</para>
    /// </summary>
    public Task<IReadOnlyList<BackgroundToolTaskInfo>> GetBackgroundToolTasksAsync(CancellationToken cancellationToken = default) {
        var sessionId = _services.GetService<IChatContextManager>()?.SessionId;
        if (sessionId is not { } sid || sid.IsEmpty || _services.GetService<IToolTaskHost>() is not { } taskHost)
            return Task.FromResult<IReadOnlyList<BackgroundToolTaskInfo>>([]);

        var tasks = taskHost.List(sid)
            .Select(snapshot => new BackgroundToolTaskInfo(
                snapshot.TaskId.Value,
                snapshot.ToolName,
                snapshot.GroupId,
                snapshot.Status,
                snapshot.StartedAt.LocalDateTime,
                snapshot.Elapsed,
                snapshot.Error) {
                Suspended = snapshot.Suspended,
            })
            .ToArray();
        return Task.FromResult<IReadOnlyList<BackgroundToolTaskInfo>>(tasks);
    }

    /// <summary>
    /// 取消一个后台工具任务 — 面板停止按钮入口。
    /// <para>只停本会话的任务：面板本来看不到别的会话的任务，若停止能打穿全进程，
    /// 一个传错的 id 就能停掉另一个会话正在跑的活 —— "列表按会话过滤、取消不按会话过滤"是不自洽的。</para>
    /// <para>无会话上下文（CLI/精简装配）或任务本身无归属时放行：这两种情况下不存在"别人的会话"。</para>
    /// </summary>
    public Task<bool> StopBackgroundToolTaskAsync(string taskId, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(taskId) || _services.GetService<IToolTaskHost>() is not { } taskHost)
            return Task.FromResult(false);

        // 已终态的任务没有可停止的东西 —— 先查一次让"停不掉"与"本来就结束了"都返回 false，不再依赖 TryCancel 的副作用。
        var snapshot = taskHost.TryGet(TaskId.From(taskId));
        if (snapshot is null || snapshot.Status != ToolTaskStatus.Running)
            return Task.FromResult(false);

        var sessionId = _services.GetService<IChatContextManager>()?.SessionId;
        if (sessionId is { } current && !current.IsEmpty
            && snapshot.SessionId is { } owner && !owner.IsEmpty
            && owner != current) {
            App.LogDiag($"[JccChatSession] 拒绝停止其它会话的任务 {taskId}（归属 {owner}，当前 {current}）");
            return Task.FromResult(false);
        }

        return Task.FromResult(taskHost.TryCancel(TaskId.From(taskId)));
    }

    /// <summary>
    /// 获取本会话仍在跑的 shell 后台进程（ADR 0177 需求⑥）。
    /// <para>
    /// 面板原先只有后台代理 + 托管工具任务，看不到「模型跑出去的命令还在机器上」——
    /// 这类任务恰恰是最占资源、最该被用户掐死的。归因不明的条目（无 SessionId）也列出来：
    /// 宁可多看到一条，也不要出现"面板永远看不到、但机器上确实在跑"的任务。
    /// </para>
    /// </summary>
    public Task<IReadOnlyList<BackgroundShellTaskInfo>> GetBackgroundShellTasksAsync(CancellationToken cancellationToken = default) {
        if (_services.GetService<global::Services.SystemActuator.SessionToolMap>() is not { } toolMap)
            return Task.FromResult<IReadOnlyList<BackgroundShellTaskInfo>>([]);

        var sessionId = _services.GetService<IChatContextManager>()?.SessionId;
        var tasks = new List<BackgroundShellTaskInfo>();
        foreach (var info in toolMap.GetAll().Values) {
            if (!BelongsToCurrentSession(info.SessionId, sessionId))
                continue;

            var active = toolMap.ActiveElapsed(info);
            var wall = DateTime.UtcNow - info.StartTime;
            var suspended = wall > active ? wall - active : TimeSpan.Zero;
            tasks.Add(new BackgroundShellTaskInfo(
                info.Key,
                info.ToolName.Value,
                info.ProcessId,
                ToolTaskStatusWords.Panel(ToolTaskStatus.Running),
                info.StartTime.ToLocalTime(),
                active,
                suspended) {
                SessionId = info.SessionId is { } ownerSessionId ? ownerSessionId.Value : null,
            });
        }

        tasks.Sort((left, right) => left.StartedAt.CompareTo(right.StartedAt));
        return Task.FromResult<IReadOnlyList<BackgroundShellTaskInfo>>(tasks);
    }

    /// <summary>
    /// 掐死一个 shell 后台进程 — 与列表同口径：别的会话的任务即使 id 传对了也拒绝。
    /// <para>
    /// 已转后台的任务（<see cref="ToolLifecycleInfo.BackgroundTaskId"/> 有值）走后台注册表
    /// <see cref="ISystemActuatorRegistry.CancelTaskAsync"/> 通道：杀进程树 + 摘除生命周期条目 +
    /// 登记 Cancelled 终态，与 TUI 面板停止同一语义。纯前台长跑进程没有注册表任务，回退进程面
    /// <see cref="SessionToolMap.TryStop"/> 掐死 —— 面板上看得到就要停得掉。
    /// </para>
    /// </summary>
    public async Task<bool> StopBackgroundShellTaskAsync(string taskId, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(taskId)
            || _services.GetService<global::Services.SystemActuator.SessionToolMap>() is not { } toolMap
            || toolMap.Get(taskId) is not { } info)
            return false;

        var sessionId = _services.GetService<IChatContextManager>()?.SessionId;
        if (!BelongsToCurrentSession(info.SessionId, sessionId)) {
            App.LogDiag($"[JccChatSession] 拒绝停止其它会话的 shell 任务 {taskId}（归属 {info.SessionId}，当前 {sessionId}）");
            return false;
        }

        if (info.BackgroundTaskId is { IsEmpty: false } backgroundTaskId
            && _services.GetService<ISystemActuatorRegistry>() is { } registry) {
            // UI 层项目禁 ConfigureAwait(false)（JCC3014）— 该门面在宿主侧异步路径上调用
            return await registry.CancelTaskAsync(backgroundTaskId, cancellationToken);
        }

        return toolMap.TryStop(info.Key);
    }

    /// <summary>
    /// 条目是否属于当前会话 — 无会话上下文或条目未归因时视为属于（这两种情况不存在"别人的会话"）
    /// </summary>
    /// <param name="ownerSessionId">条目归属会话</param>
    /// <param name="currentSessionId">当前会话</param>
    private static bool BelongsToCurrentSession(SessionId? ownerSessionId, SessionId? currentSessionId) =>
        ownerSessionId is not { } owner || owner.IsEmpty
        || currentSessionId is not { } current || current.IsEmpty
        || owner == current;

    /// <summary>终止后台代理 — 先按 agentId 停止；未命中且是活跃 teammate 时停止之；再未命中且是活跃 fork 时取消之</summary>
    public async Task<bool> StopBackgroundAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        var agentService = _services.GetService<IAgentService>();
        if (agentService is not null && await agentService.StopAgentAsync(AgentId.From(agentId), cancellationToken))
            return true;

        var teammateExecutor = _services.GetService<IInProcessTeammateTaskExecutor>();
        if (teammateExecutor is not null) {
            var teammates = await teammateExecutor.GetActiveTeammatesAsync(cancellationToken);
            if (teammates.Contains(TeammateId.From(agentId))) {
                await teammateExecutor.StopTeammateAsync(TeammateId.From(agentId), cancellationToken);
                return true;
            }
        }

        var forkManager = _services.GetService<IForkSubAgentManager>();
        if (forkManager is not null) {
            var forks = await forkManager.GetActiveForksAsync(cancellationToken);
            if (forks.Any(f => f.ForkId == ForkId.From(agentId))) {
                await forkManager.CancelForkAsync(ForkId.From(agentId), cancellationToken);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 用户在前台关闭了后台任务 → 回灌主代理（ADR 0172 §2）：空闲直接开会话轮，运行中进注入邮箱。
    /// 主代理据此不会再等一个不会出结果的任务。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="kind">任务类别</param>
    /// <param name="taskId">任务标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task NotifyBackgroundTaskCancelledAsync(string sessionId, string kind, string taskId, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;
        var sid = SessionId.From(sessionId);

        var text = JoinCode.Abstractions.Interfaces.BackgroundEventTexts.UserCancelled(kind, TaskId.From(taskId));
        JoinCode.Abstractions.Interfaces.BackgroundEventMetrics.RecordUserCancelled();
        var mailbox = _services.GetService<ISteerInputMailbox>();
        var waker = _services.GetService<IAgentWaker>();
        if (waker is null) {
            mailbox?.Enqueue(sid, text);
            return;
        }

        var outcome = await waker.WakeAsync(sid, WakeReason.BackgroundTaskCancelled, text, cancellationToken);
        // 已开轮 = 文本已是新轮输入；冷却中 = 同类事件已有投递。其余走邮箱保底
        if (outcome is not (WakeOutcome.StartedTurn or WakeOutcome.Throttled))
            mailbox?.Enqueue(sid, text);
    }

    /// <summary>中断子代理当前 work（非终止）— 委托 teammateExecutor.InterruptTeammateAsync，teammate 进 idle 等 next prompt</summary>
    public async Task<bool> InterruptSubAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        var teammateExecutor = _services.GetService<IInProcessTeammateTaskExecutor>();
        if (teammateExecutor is null)
            return false;
        return await teammateExecutor.InterruptTeammateAsync(TeammateId.From(agentId), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> FindSubAgentIdByNameAsync(string name, CancellationToken cancellationToken = default) {
        var agentService = _services.GetService<IAgentService>();
        if (agentService is null)
            return null;
        var foundId = await agentService.FindAgentIdByNameAsync(name, cancellationToken);
        return foundId is { IsEmpty: false } resolved ? resolved.Value : null;
    }

    /// <inheritdoc />
    public async Task<bool> ForwardInputToSubAgentAsync(string agentId, string message, CancellationToken cancellationToken = default) {
        var agentService = _services.GetService<IAgentService>();
        if (agentService is null)
            return false;
        return await agentService.ForwardUserInputToAgentAsync(AgentId.From(agentId), message, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> GetSubAgentWorktreePathAsync(string agentId, CancellationToken cancellationToken = default) {
        var agentService = _services.GetService<IAgentService>();
        if (agentService is null)
            return null;
        return await agentService.GetAgentWorktreePathAsync(AgentId.From(agentId), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SubSessionInfo>> GetSubSessionsAsync(SessionId parentSessionId, CancellationToken cancellationToken = default) {
        var result = new List<SubSessionInfo>();

        // teammate 子会话（GUI 子代理走 teammate 模型，支持 Interrupt 中断 + idle 恢复）
        var teammateExecutor = _services.GetService<IInProcessTeammateTaskExecutor>();
        if (teammateExecutor is not null) {
            var snapshots = await teammateExecutor.GetActiveTeammateSnapshotsAsync(cancellationToken);
            foreach (var s in snapshots) {
                if (s.ParentSessionId is not { } sParentSessionId || !string.Equals(sParentSessionId.Value, parentSessionId.Value, StringComparison.Ordinal))
                    continue;
                var title = $"子会话 {s.TeammateId.Value.AsSpan(0, Math.Min(8, s.TeammateId.Value.Length)).ToString()}";
                var worktree = await GetSubAgentWorktreePathAsync(s.TeammateId.Value, cancellationToken);
                var state = s.IsIdle ? "Idle" : "Running";
                result.Add(new SubSessionInfo(s.TeammateId.Value, s.ParentSessionId ?? parentSessionId, title, state, worktree));
            }
        }

        // fork 子会话（保留 — fork 其他消费方如 MagicDocsManager 创建的仍需显示）
        var forkManager = _services.GetService<IForkSubAgentManager>();
        if (forkManager is not null) {
            var forks = await forkManager.GetActiveForksAsync(cancellationToken);
            foreach (var f in forks) {
                if (!string.Equals(f.ParentSessionId.Value, parentSessionId.Value, StringComparison.Ordinal))
                    continue;
                var title = $"子会话 {f.ForkId.Value.AsSpan(0, Math.Min(8, f.ForkId.Value.Length)).ToString()}";
                var worktree = await GetSubAgentWorktreePathAsync(f.ForkId.Value, cancellationToken);
                result.Add(new SubSessionInfo(f.ForkId.Value, f.ParentSessionId, title, f.State.ToString(), worktree));
            }
        }

        return result;
    }

    /// <inheritdoc />
    public void UpdateToolBlacklist(HashSet<string> blacklistedTools) {
        var monitor = _services.GetService<IToolHealthMonitor>();
        monitor?.UpdateBlacklist(blacklistedTools);
    }

    /// <inheritdoc />
    public void UpdateProtectedDrives(HashSet<string> protectedDrives) {
        var store = _services.GetService<Core.Hooks.Execution.Interception.IProtectedDriveStore>();
        store?.Update(protectedDrives.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public async Task<ToolResult> ExecuteToolAsync(string toolName, Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken = default) {
        var registry = _services.GetService<IToolRegistry>();
        if (registry is null)
            return new ToolResult { IsError = true, Content = [new() { Text = "引擎未就绪：工具注册表不可用" }] };
        // 门面边界保留字符串入参；进入注册表前按 ToolName 规则显式解析，非法名按未注册工具处理（不向注册表抛空值）
        if (!ToolName.TryParse(toolName, out var name))
            return new ToolResult { IsError = true, Content = [new() { Text = $"Tool '{toolName}' not found." }] };
        return await registry.ExecuteToolAsync(name, arguments, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ToolInfo?> GetToolInfoAsync(string toolName, CancellationToken cancellationToken = default) {
        var registry = _services.GetService<IToolRegistry>();
        if (registry is null)
            return null;
        if (!ToolName.TryParse(toolName, out var name))
            return null;
        return await registry.GetToolInfoAsync(name, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetPermissionModeAsync(PermissionMode mode, CancellationToken cancellationToken = default) {
        var manager = _services.GetService<IToolPermissionManager>();
        if (manager is not null)
            await manager.SetPermissionModeAsync(mode, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PermissionMode> GetCurrentPermissionModeAsync(CancellationToken cancellationToken = default) {
        var manager = _services.GetService<IToolPermissionManager>();
        return manager is not null ? await manager.GetCurrentModeAsync(cancellationToken) : PermissionMode.Auto;
    }
}
