namespace Hands.Tests.ToolHandlers;

/// <summary>删除作业状态机测试 — TASK257：迁移白名单与 Ask 闸门。</summary>
public class DeletionJobTests {
    [Fact]
    public void HappyPath_ShouldRequireApprovalBeforeExecution() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("等待人类授权");
        job.MarkApproved();
        job.MarkExecuting(DeletionExecutionState.SoftDelete);
        job.MarkVerified();

        job.State.Should().Be(DeletionJobState.Verified);
        job.ExecutionState.Should().Be(DeletionExecutionState.SoftDelete);
    }

    [Fact]
    public void DryRun_ShouldEndInPreview() {
        var job = CreateJob(dryRun: true);
        job.MarkEvaluated();
        job.MarkPreview();

        job.State.Should().Be(DeletionJobState.Preview);
        job.ExecutionState.Should().Be(DeletionExecutionState.None);
    }

    [Fact]
    public void ExecutionWithoutApproval_ShouldThrow() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("等待人类授权");

        var act = () => job.MarkExecuting(DeletionExecutionState.Physical);

        act.Should().Throw<InvalidOperationException>().WithMessage("*非法状态迁移*");
    }

    [Fact]
    public void RejectFromEvaluated_ShouldBeTerminal() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkRejected("硬闸阻断");

        job.State.Should().Be(DeletionJobState.Rejected);
        var act = () => job.MarkApproved();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SelfConfirm_WithoutFingerprint_ShouldNotExecute() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingSelfConfirm();

        job.State.Should().Be(DeletionJobState.AwaitingSelfConfirm);
        var act = () => job.MarkExecuting(DeletionExecutionState.Physical);
        act.Should().Throw<InvalidOperationException>().WithMessage("*非法状态迁移*");
    }

    [Fact]
    public void SelfConfirm_WithFingerprint_ShouldProceedToExecution() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingSelfConfirm();
        job.MarkApproved();
        job.MarkExecuting(DeletionExecutionState.SoftDelete);
        job.MarkVerified();

        job.State.Should().Be(DeletionJobState.Verified);
    }

    [Fact]
    public void Backtrack_FromApprovalPending_ShouldReturnToPreviewAndAllowRetry() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("等待人类授权");

        job.MarkBackToPreview("重新查看事实");
        job.State.Should().Be(DeletionJobState.Preview);

        job.MarkAwaitingApproval("再次授权");
        job.MarkApproved();
        job.State.Should().Be(DeletionJobState.Approved, "回退后必须能重新批准并继续（ADR 0215）");
    }

    [Fact]
    public void Cancelled_ShouldBeTerminal() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkCancelled("用户中断");

        job.State.Should().Be(DeletionJobState.Cancelled);
        var act = () => job.MarkApproved();
        act.Should().Throw<InvalidOperationException>().WithMessage("*不能进入 Approved*");
    }

    [Fact]
    public void Backtrack_AfterExecution_ShouldThrow() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("授权");
        job.MarkApproved();
        job.MarkExecuting(DeletionExecutionState.Physical);

        var act = () => job.MarkBackToPreview("副作用已发生");
        act.Should().Throw<InvalidOperationException>("执行后不得回退到只读观察态");
    }

    [Fact]
    public void Expired_ShouldBeTerminal() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("等待授权", DeletionApprovalKind.Supervisor);
        job.MarkExpired("授权超时");

        job.State.Should().Be(DeletionJobState.Expired);
        job.RejectionKind.Should().Be(DeletionRejectionKind.Expired);
        var act = () => job.MarkCancelled("超时后取消");
        act.Should().Throw<InvalidOperationException>("Expired 是终态，不能再取消");
    }

    [Fact]
    public void TransitionWhitelist_ShouldGateAllEdges() {
        var job = CreateJob(dryRun: false);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("等待人类授权");
        job.MarkApproved();

        job.CanTransitTo(DeletionJobState.Executing).Should().BeTrue();
        job.CanTransitTo(DeletionJobState.Preview).Should().BeFalse("Approved 不能回退到只读预览");
        job.CanTransitTo(DeletionJobState.Cancelled).Should().BeTrue();
        job.MarkExecuting(DeletionExecutionState.Physical);
        job.CanTransitTo(DeletionJobState.Cancelled).Should().BeFalse("执行开始后不能走取消迁移，只能报告 Verified/Partial/Failed");
    }

    [Fact]
    public void ChannelAndApprovalKind_ShouldBeRecorded() {
        var job = CreateJob(dryRun: false, DeletionChannel.FileDelete);
        job.MarkEvaluated();
        job.MarkAwaitingApproval("人类批准", DeletionApprovalKind.Human);
        job.MarkApproved();

        job.Channel.Should().Be(DeletionChannel.FileDelete);
        job.ApprovalKind.Should().Be(DeletionApprovalKind.Human);
    }

    private static DeletionJob CreateJob(bool dryRun, DeletionChannel channel = DeletionChannel.DeletePath) {
        var plan = new DeletionPlan {
            Target = "/work/cache",
            IsDirectory = true,
            Files = [new PlannedFile("/work/cache/a.txt", 1)],
            Directories = ["/work/cache"],
            TotalBytes = 1,
            MaxFileBytes = 1,
            ReparsePointCount = 0,
            IsIncomplete = false,
            Fingerprint = "sha256:test",
        };
        return DeletionJob.Create(plan, dryRun, isBuildArtifact: false, channel);
    }
}