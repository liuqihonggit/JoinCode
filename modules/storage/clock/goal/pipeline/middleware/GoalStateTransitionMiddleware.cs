namespace Core.Goal;


/// <summary>
/// 状态变更中间件 — 根据操作类型执行状态转换
/// </summary>
public sealed partial class GoalStateTransitionMiddleware : ServiceEntity, IGoalLifecycleMiddleware {

    /// <summary>
    /// 构造 GoalStateTransitionMiddleware — 注入时钟服务用于记录状态变更时间
    /// </summary>
    /// <param name="clock">时钟服务</param>
    public GoalStateTransitionMiddleware(IClockService clock) {
        _clock = clock;
    }
    private readonly IClockService _clock;


    /// <inheritdoc />
    public Task InvokeAsync(GoalLifecycleContext ctx, MiddlewareDelegate<GoalLifecycleContext> next, CancellationToken ct) {
        switch (ctx.Operation) {
            case GoalOperation.Start:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            break;

            case GoalOperation.Pause:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            ctx.State.PausedAt = _clock.GetUtcNow();
            break;

            case GoalOperation.Resume:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            ctx.State.PausedAt = null;
            break;

            case GoalOperation.Clear:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            ctx.State.AchievedAt = _clock.GetUtcNow();
            break;

            case GoalOperation.MarkCompleted:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            ctx.State.AchievedAt = _clock.GetUtcNow();
            ctx.State.LastEvaluation = GoalEvaluationResult.Completed(ctx.Reason ?? "Completed");
            break;

            case GoalOperation.MarkUnmet:
            GoalStateTransitions.Transit(ctx.State, ctx.Operation);
            ctx.State.AchievedAt = _clock.GetUtcNow();
            ctx.State.LastEvaluation = GoalEvaluationResult.NotCompleted(ctx.Reason ?? "Not completed");
            break;

            case GoalOperation.Reset:
            GoalStateTransitions.ResetProgress(ctx.State);
            break;
        }

        ctx.StateTransitioned = true;
        return next(ctx, ct);
    }
}