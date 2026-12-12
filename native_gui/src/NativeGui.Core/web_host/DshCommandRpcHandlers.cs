namespace JoinCode.Gui.WebHost;

/// <summary>
/// commands/* 斜杠命令列表与执行的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshCommandRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造命令处理器。</summary>
    public DshCommandRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>commands/list：引擎斜杠命令目录投影（TASK058 B5 — 引擎 [ChatCommand] 特性为唯一数据源；
    /// 前端自带贡献的同名命令剔除，见 <see cref="DshCommandsProjection.ClientContributedNames"/>）</summary>
    public DshRpcResult CommandsList(JsonElement args) => DshRpcResults.Ok(
        JsonSerializer.SerializeToElement(
            DshCommandsProjection.ProjectAll(_services.Engine?.GetAvailableSlashCommands() ?? []),
            DshJsonContext.Default.ListDshCommandInfo));

    /// <summary>
    /// commands/execute：执行斜杠命令（TASK058 B5）。委托引擎 SlashCommandRunner（与 CLI/TUI 同一链路）；
    /// v1 不支持附件参数。成功与未知命令都带输出文本（前端即时反馈渲染）。
    /// <c>/plan on|off|status</c> 由宿主拦截：对齐 Claude Code 的计划模式语义，映射到引擎
    /// <see cref="PermissionMode.Plan"/> 并同步 plan/permissions 投影（TASK066 C7）。
    /// <para>
    /// 结果同时写入会话流（command/run + command/done）：前端契约要求宿主把 lifecycle 落成事件，
    /// 结果才渲染成对话区里的持久命令节点；只回 RPC 结果时界面无任何输出（真机现象）。
    /// </para>
    /// </summary>
    public async Task<DshRpcResult> CommandsExecute(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCommandsExecuteArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId) || string.IsNullOrWhiteSpace(request.Line)) {
            return DshRpcResults.Fail("commands/rejected", $"commands/execute 需要 {{agentId, line}}；收到 args={Describe(args)}（附件参数暂不支持）");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("commands/not-ready", "引擎仍在组装中，稍后重试；若长时间未就绪查看 dumps/startup_timing.log");
        }
        var commandId = Guid.NewGuid().ToString("N");
        var (name, commandArgs) = SplitLine(request.Line);
        await _services.Streams.PublishAsync(request.AgentId, "command/run", new DshCommandRunData {
            CommandId = commandId,
            Name = name,
            Args = commandArgs,
        }).ConfigureAwait(false);
        if (TryParsePlanCommand(request.Line, out var planAction)) {
            return await ExecutePlanCommandAsync(planAction, request.AgentId, engine, commandId, cancellationToken).ConfigureAwait(false);
        }
        string output;
        try {
            output = await engine.ExecuteSlashCommandAsync(request.Line, cancellationToken).ConfigureAwait(false);
            // GUI 文本节点不解析 ANSI：[1m 等 SGR 序列会原样显示成乱码（/help 实测）
            output = AnsiStripper.Strip(output).TrimEnd();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            await PublishDoneAsync(request.AgentId, commandId, "error", ex.Message).ConfigureAwait(false);
            return Ok(name, "error", ex.Message);
        }
        await PublishDoneAsync(request.AgentId, commandId, "success", output).ConfigureAwait(false);
        return Ok(name, "success", output);
    }

    /// <summary>把命令行拆成「命令名 + 参数原文」（无参数返回 null；命令名去掉斜杠）</summary>
    private static (string Name, string? Args) SplitLine(string line) {
        var parts = line.Trim().Split(' ', 2);
        var rest = parts.Length > 1 ? parts[1].Trim() : "";
        return (parts[0].TrimStart('/'), rest.Length == 0 ? null : rest);
    }

    /// <summary>写 command/done 事件（前端据此把结果填进命令节点）</summary>
    private Task PublishDoneAsync(string sessionId, string commandId, string kind, string? text) =>
        _services.Streams.PublishAsync(sessionId, "command/done", new DshCommandDoneData {
            CommandId = commandId,
            Kind = kind,
            Text = text,
        });

    /// <summary>
    /// 解析宿主接管的 <c>/plan</c> 动作：裸命令或 on/enter 开启，off/exit 关闭，status 查询。
    /// 其它子参数返回 false，交还引擎 <c>PlanCommand</c>（保留 TUI 自己的计划任务能力）。
    /// </summary>
    /// <param name="line">前端命令行</param>
    /// <param name="action">on / off / status</param>
    private static bool TryParsePlanCommand(string line, out string action) {
        action = "";
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !string.Equals(parts[0], "/plan", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }
        if (parts.Length == 1) {
            action = "on";
            return true;
        }
        action = parts[1].ToLowerInvariant() switch {
            "on" or "enter" => "on",
            "off" or "exit" => "off",
            "status" => "status",
            _ => "",
        };
        return action.Length > 0;
    }

    /// <summary>执行宿主接管的一步 <c>/plan</c> 动作（引擎权限模式是应用级状态，作用于全部会话）</summary>
    private async Task<DshRpcResult> ExecutePlanCommandAsync(
        string action,
        string sessionId,
        Hosting.IJccChatSession engine,
        string commandId,
        CancellationToken cancellationToken) {
        if (string.Equals(action, "status", StringComparison.Ordinal)) {
            var current = await engine.GetCurrentPermissionModeAsync(cancellationToken).ConfigureAwait(false);
            var planOn = current is PermissionMode.Plan;
            var status = $"计划模式：{(planOn ? "已开启" : "已关闭")}（当前权限预设 {current.ToValue()}）";
            await PublishDoneAsync(sessionId, commandId, "success", status).ConfigureAwait(false);
            return Ok("plan", "success", status);
        }
        var preset = action == "on" ? PermissionMode.Plan.ToValue() : PermissionMode.Auto.ToValue();
        var (ok, message) = await _services.ApplyPermissionPresetAsync(preset, cancellationToken).ConfigureAwait(false);
        if (!ok) {
            await PublishDoneAsync(sessionId, commandId, "error", message).ConfigureAwait(false);
            return Ok("plan", "error", message);
        }
        var text = action == "on"
            ? $"计划模式已开启（会话 {sessionId}）：只读分析并给出计划，执行前需退出（/plan off）"
            : $"计划模式已关闭（会话 {sessionId}，权限预设 {preset}）";
        await PublishDoneAsync(sessionId, commandId, "success", text).ConfigureAwait(false);
        return Ok("plan", "success", text);
    }

    /// <summary>构造 commands/execute 结果（命令名 + 结果类别 + 文本）</summary>
    private static DshRpcResult Ok(string commandId, string kind, string? text) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            new DshCommandsExecuteResult {
                CommandId = commandId,
                Result = new DshCommandOutcome { Kind = kind, Text = text },
            },
            DshJsonContext.Default.DshCommandsExecuteResult));

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}