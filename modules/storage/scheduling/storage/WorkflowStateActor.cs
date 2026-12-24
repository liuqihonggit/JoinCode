
namespace Core.Scheduling;

/// <summary>
/// WorkflowStateStore Actor 命令 — Channel 中的消息类型
/// </summary>
internal interface IWorkflowStateCommand;

internal sealed record SaveSnapshotCmd(WorkflowId WorkflowId, WorkflowSnapshot Snapshot, CancellationToken Ct, TaskCompletionSource Tcs) : IWorkflowStateCommand;
internal sealed record LoadSnapshotCmd(WorkflowId WorkflowId, CancellationToken Ct, TaskCompletionSource<WorkflowSnapshot?> Tcs) : IWorkflowStateCommand;

/// <summary>
/// Workflow 状态存储 Actor — 序列化文件 I/O，消除 AsyncLock 锁内长 await。
/// </summary>
internal sealed class WorkflowStateActor : ActorBase<IWorkflowStateCommand, Unit> {
    private readonly WorkflowStateStore _owner;
    private readonly ILogger<WorkflowStateStore>? _logger;

    /// <summary>构造工作流状态 Actor。</summary>
    /// <param name="owner">所属状态存储。</param>
    /// <param name="logger">日志记录器。</param>
    public WorkflowStateActor(WorkflowStateStore owner, ILogger<WorkflowStateStore>? logger)
        : base() {
        _owner = owner;
        _logger = logger;
    }


    /// <summary>异步保存工作流快照。</summary>
    public async Task SaveSnapshotAsync(WorkflowId workflowId, WorkflowSnapshot snapshot, CancellationToken ct) {
        var tcs = TcsFactory.Create();
        Tell(new SaveSnapshotCmd(workflowId, snapshot, ct, tcs));
        await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>异步加载工作流快照。</summary>
    public async Task<WorkflowSnapshot?> LoadSnapshotAsync(WorkflowId workflowId, CancellationToken ct) {
        var tcs = TcsFactory.Create<WorkflowSnapshot?>();
        Tell(new LoadSnapshotCmd(workflowId, ct, tcs));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    protected override void Handle(IWorkflowStateCommand command, CancellationToken ct) {
        RegisterInFlight(HandleAsyncImpl(command, ct).AsTask());
    }

    private async ValueTask HandleAsyncImpl(IWorkflowStateCommand command, CancellationToken ct) {
        switch (command) {
            case SaveSnapshotCmd cmd: {
                try {
                    await _owner.SaveSnapshotCoreAsync(cmd.WorkflowId, cmd.Snapshot, cmd.Ct).ConfigureAwait(false);
                    cmd.Tcs.TrySetResult();
                } catch (Exception ex) { cmd.Tcs.TrySetException(ex); }
                break;
            }
            case LoadSnapshotCmd cmd: {
                try {
                    var result = await _owner.LoadSnapshotCoreAsync(cmd.WorkflowId, cmd.Ct).ConfigureAwait(false);
                    cmd.Tcs.TrySetResult(result);
                } catch (Exception ex) { cmd.Tcs.TrySetException(ex); }
                break;
            }
        }
    }

    protected override void OnConsumerError(Exception ex) {
        _logger?.LogError(ex, "[WorkflowStateStore] Actor Consumer 异常");
    }
}