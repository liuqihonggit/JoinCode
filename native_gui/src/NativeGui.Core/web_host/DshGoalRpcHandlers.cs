namespace JoinCode.Gui.WebHost;

/// <summary>
/// goals/* 目标七方法的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshGoalRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造目标处理器。</summary>
    public DshGoalRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>goals/get：会话目标（DSH agent 作用域；无目标返回 undefined，wire 上省略 value 键）</summary>
    public DshRpcResult GoalsGet(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshGoalsAgentArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId)) {
            return DshRpcResults.Fail("goals/rejected", $"goals/get 需要 {{agentId}}；收到 args={Describe(args)}");
        }
        var goal = _services.Goals.Get(request.AgentId);
        return goal is null
            ? new DshRpcResult { Ok = true }
            : DshRpcResults.Ok(JsonSerializer.SerializeToElement(goal, DshJsonContext.Default.DshGoal));
    }

    /// <summary>goals/create：创建目标（DSH wire {agentId, request:{objective, maxGoalRounds?}}；已存在 conflict 引导）</summary>
    public async Task<DshRpcResult> GoalsCreate(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshGoalsCreateArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId) || request.Request is null) {
            return DshRpcResults.Fail("goals/rejected",
                $"goals/create 需要 {{agentId, request:{{objective, maxGoalRounds?}}}}；收到 args={Describe(args)}");
        }
        var (reference, error) = _services.Goals.Create(request.AgentId, request.Request.Objective, request.Request.MaxGoalRounds);
        if (error is not null || reference is null) {
            return error ?? DshRpcResults.Fail("goals/rejected", "创建失败");
        }
        await _services.PublishGoalProjectionAsync(request.AgentId, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(new DshGoalsCreateResult { Ref = reference },
            DshJsonContext.Default.DshGoalsCreateResult));
    }

    /// <summary>goals/edit：CAS 编辑（objective/maxGoalRounds）</summary>
    public async Task<DshRpcResult> GoalsEdit(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshGoalsEditArgs);
        if (request is null || request.AgentId is not { Length: > 0 } || request.Ref is null || request.Request is null) {
            return DshRpcResults.Fail("goals/rejected", $"goals/edit 需要 {{agentId, ref, request:{{objective?, maxGoalRounds?}}}}；收到 args={Describe(args)}");
        }
        var (goal, error) = _services.Goals.Edit(request.AgentId, request.Ref, request.Request.Objective, request.Request.MaxGoalRounds);
        if (error is not null) {
            return error;
        }
        await _services.PublishGoalProjectionAsync(request.AgentId, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(goal, DshJsonContext.Default.DshGoal));
    }

    /// <summary>状态迁移路由共用（ref 校验 + 委托 + 成功后推 goal 投影帧）</summary>
    private async Task<DshRpcResult> GoalsTransition(JsonElement args, Func<string, DshGoalRef, (DshGoal? Goal, DshRpcResult? Error)> action, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshGoalsRefArgs);
        if (request is null || request.AgentId is not { Length: > 0 } || request.Ref is null) {
            return DshRpcResults.Fail("goals/rejected", $"goals 方法需要 {{agentId, ref:{{id, revision}}}}；收到 args={Describe(args)}");
        }
        var (goal, error) = action(request.AgentId, request.Ref);
        if (error is not null) {
            return error;
        }
        await _services.PublishGoalProjectionAsync(request.AgentId, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(goal, DshJsonContext.Default.DshGoal));
    }

    /// <summary>goals/pause</summary>
    public Task<DshRpcResult> GoalsPause(JsonElement args, CancellationToken cancellationToken) =>
        GoalsTransition(args, _services.Goals.Pause, cancellationToken);

    /// <summary>goals/resume</summary>
    public Task<DshRpcResult> GoalsResume(JsonElement args, CancellationToken cancellationToken) =>
        GoalsTransition(args, _services.Goals.Resume, cancellationToken);

    /// <summary>goals/complete</summary>
    public Task<DshRpcResult> GoalsComplete(JsonElement args, CancellationToken cancellationToken) =>
        GoalsTransition(args, _services.Goals.Complete, cancellationToken);

    /// <summary>goals/clear：清除（返回裸 GoalRef；推送 goal:null 投影帧隐藏目标条）</summary>
    public async Task<DshRpcResult> GoalsClear(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshGoalsRefArgs);
        if (request is null || request.AgentId is not { Length: > 0 } || request.Ref is null) {
            return DshRpcResults.Fail("goals/rejected", $"goals/clear 需要 {{agentId, ref:{{id, revision}}}}；收到 args={Describe(args)}");
        }
        var (reference, error) = _services.Goals.Clear(request.AgentId, request.Ref);
        if (error is not null || reference is null) {
            return error ?? DshRpcResults.Fail("goals/rejected", "清除失败");
        }
        await _services.PublishGoalProjectionAsync(request.AgentId, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(reference, DshJsonContext.Default.DshGoalRef));
    }

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}