namespace JoinCode.ChatCommands;

/// <summary>
/// /goal_swarm 命令 — 蜂群 DAG 目标编排，Planner 拆分多子目标并按依赖持续执行。
/// 生命周期统一由 /goal status | pause | resume | clear 控制。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.GoalSwarm, Description = "蜂群 DAG 目标编排 — Planner 拆分多子目标并按依赖持续执行", Usage = "/goal_swarm <总目标> [--constraint '约束'] [--verify '验证方式'] [--budget <token数>]", Category = ChatCommandCategory.Task, ArgumentHint = "<总目标> [--constraint] [--verify] [--budget]")]
[ChatCommandArg("objective", Type = "string", Description = "总目标描述，由 Planner 拆分为子目标 DAG")]
[ChatCommandArg("constraint", Type = "array", Description = "约束条件，可多次指定 --constraint", ItemsType = "string", ItemsDescription = "单条约束文本")]
[ChatCommandArg("verify", Type = "string", Description = "总体验证方式/验收标准，可指定 --verify")]
[ChatCommandArg("budget", Type = "number", Description = "Token 预算上限")]
public sealed partial class GoalSwarmCommand : ChatCommandBase {
    private readonly ILogger<GoalSwarmCommand>? _logger;

    /// <summary>构造 GoalSwarmCommand 实例。</summary>
    /// <param name="logger">可选日志器。</param>
    public GoalSwarmCommand(ILogger<GoalSwarmCommand>? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc />
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(args)) {
            WriteHelp();
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrWhiteSpace(args)) {
            TerminalHelper.WriteLine("缺少总目标描述");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return ChatCommandResult.Continue();
        }

        var goalEngine = context.GetCommandServices().GoalEngine;
        if (goalEngine is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}错误: 目标引擎未注册{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        if (!JccFeatureFlags.GoalLoopEnabled || !JccFeatureFlags.GoalSwarmEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}GoalSwarm 开关已关闭，未启动蜂群目标；可使用 /goal 或开启 JCC_GOAL_SWARM{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var parsed = GoalCommand.ParseGoalArgs(args);
        if (parsed.Error is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{parsed.Error}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return ChatCommandResult.Continue();
        }
        if (parsed.IsCron) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}错误: /goal_swarm 不支持 --cron 定时模式{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        if (string.IsNullOrWhiteSpace(parsed.Objective)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}缺少总目标描述{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return ChatCommandResult.Continue();
        }
        if (context.Prompt is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}当前没有交互式会话，无法持续运行蜂群目标，未启动 GoalSwarm{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("请在交互式终端运行 /goal_swarm <总目标>。");
            return ChatCommandResult.Continue();
        }

        _logger?.LogInformation("启动蜂群目标 (目标: {Objective}, 约束: {Count}, 预算: {Budget})",
            parsed.Objective, parsed.Constraints.Count, parsed.TokenBudget?.ToString() ?? "无限制");
        try {
            var state = await goalEngine.StartSwarmAsync(
                parsed.Objective,
                parsed.Constraints,
                parsed.TokenBudget,
                verification: parsed.Verification,
                cancellationToken: context.CancellationToken).ConfigureAwait(false);
            GoalCommand.ShowGoalStarted(state);
        } catch (InvalidOperationException ex) {
            ChatCommandBase.HandleError("蜂群目标", ex);
        }
        return ChatCommandResult.Continue();
    }

    private void WriteHelp() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.WriteLine("示例: /goal_swarm 完成认证重构并补齐测试 --verify '全部测试通过' --budget 200000");
        TerminalHelper.WriteLine("生命周期: /goal status | pause | resume | clear（pause/停止蜂群保留子代理思考快照，resume 从未完成子代理继续）");
        TerminalHelper.WriteLine("子代理控制: 主代理工具 swarm_control（status/stop/restart/block/unblock，支持 #序号、NodeId、all+except）；Esc 两次可停止蜂群");
    }
}