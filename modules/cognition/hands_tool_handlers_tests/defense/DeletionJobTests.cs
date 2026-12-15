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

    private static DeletionJob CreateJob(bool dryRun) {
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
        return DeletionJob.Create(plan, dryRun, isBuildArtifact: false);
    }
}