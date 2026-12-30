namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private readonly record struct BeeRoute(SwarmId SwarmId, string NodeId);

    private abstract record SwarmCommand {
        /// <summary>邮箱命令结果回执。</summary>
        public TaskCompletionSource<object?> Reply { get; } = TcsFactory.Create<object?>();
    }

    private sealed record SubmitCmd(AtomicTaskSpec Spec, SessionId SessionId) : SwarmCommand;

    private sealed record SubmitBatchCmd(IReadOnlyList<AtomicTaskSpec> Specs, SessionId SessionId) : SwarmCommand;

    private sealed record ListCmd(SessionId? SessionId) : SwarmCommand;

    private sealed record GetCmd(SwarmId SwarmId) : SwarmCommand;

    private sealed record WaitQueryCmd(SessionId SessionId, IReadOnlyList<SwarmId>? SwarmIds, BeeNodeId? BeeNodeId) : SwarmCommand;

    private sealed record DeleteCmd(SwarmId SwarmId) : SwarmCommand;

    /// <summary>后台删除清理（取消蜜蜂与回收 worktree）完成后回邮箱归档。</summary>
    private sealed record DeleteCleanupCompletedCmd(SwarmId SwarmId) : SwarmCommand;

    private sealed record ControlCmd(SwarmId SwarmId, SwarmControlRequest Request) : SwarmCommand;

    private sealed record RehydrateCmd(SessionId SessionId) : SwarmCommand;

    private sealed record NodeCompletedCmd(AgentId AgentId, AgentResult? Result, string? Error) : SwarmCommand;

    /// <summary>后台启动蜜蜂完成后回邮箱登记/清理（不阻塞控制面提交）。</summary>
    private sealed record BeeSpawnedCmd(SwarmId SwarmId, BeeNodeId NodeId, int Attempt, AgentId? AgentId, string? Error) : SwarmCommand;

    private sealed record StallSignalCmd(SubAgentStallSignal Signal) : SwarmCommand;

    private Task<object?> HandleCommandAsync(SwarmCommand command) => command switch {
        SubmitCmd c => HandleSubmitAsync(c),
        SubmitBatchCmd c => HandleSubmitBatchAsync(c),
        ListCmd c => HandleListAsync(c),
        GetCmd c => HandleGetAsync(c),
        WaitQueryCmd c => HandleWaitQueryAsync(c),
        DeleteCmd c => HandleDeleteAsync(c),
        DeleteCleanupCompletedCmd c => HandleDeleteCleanupCompletedAsync(c),
        ControlCmd c => HandleControlAsync(c),
        RehydrateCmd c => HandleRehydrateAsync(c),
        NodeCompletedCmd c => HandleNodeCompletedAsync(c),
        BeeSpawnedCmd c => HandleBeeSpawnedAsync(c),
        StallSignalCmd c => HandleStallSignalAsync(c),
        _ => throw new InvalidOperationException($"未知蜂群命令: {command.GetType().Name}")
    };
}