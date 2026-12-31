namespace Sync.Tests.Scheduling.Tasks;

/// <summary>
/// /workflows resume 断点恢复判定 — 无快照 / 中途失败 / 已跳过 / 全部完成 / 快照含未知步骤五种形态。
/// </summary>
public sealed class WorkflowResumeBriefTests {
    private static WorkflowDefinition ThreeSteps() => new() {
        WorkflowId = WorkflowId.From("wf-resume-brief"),
        Steps = [
            new WorkflowStep { StepId = StepId.From("step-1"), Name = "a" },
            new WorkflowStep { StepId = StepId.From("step-2"), Name = "b" },
            new WorkflowStep { StepId = StepId.From("step-3"), Name = "c" },
        ],
    };

    private static WorkflowSnapshot Snapshot(params (string StepId, StepState State)[] states) => new() {
        WorkflowId = WorkflowId.From("wf-resume-brief"),
        StepStates = states.ToDictionary(s => s.StepId, s => s.State),
    };

    [Fact]
    public void Describe_NoSnapshot_HasNoCheckpoint() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), null);

        brief.HasCheckpoint.Should().BeFalse();
        brief.RestorableCount.Should().Be(0);
        brief.TotalCount.Should().Be(3);
        brief.NextStepId.Should().BeNull();
        brief.AllDone.Should().BeFalse();
    }

    [Fact]
    public void Describe_EmptySnapshot_HasNoCheckpoint() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), Snapshot());

        brief.HasCheckpoint.Should().BeFalse();
        brief.AllDone.Should().BeFalse();
    }

    [Fact]
    public void Describe_FailedMiddleStep_NextIsFailedStep() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), Snapshot(("step-1", StepState.Completed), ("step-2", StepState.Failed)));

        brief.HasCheckpoint.Should().BeTrue();
        brief.RestorableCount.Should().Be(1);
        brief.TotalCount.Should().Be(3);
        brief.NextStepId.Should().Be("step-2");
        brief.AllDone.Should().BeFalse();
    }

    [Fact]
    public void Describe_SkippedCountsAsRestorable() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), Snapshot(("step-1", StepState.Skipped), ("step-2", StepState.Completed)));

        brief.RestorableCount.Should().Be(2);
        brief.NextStepId.Should().Be("step-3");
    }

    [Fact]
    public void Describe_AllCompleted_AllDone() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), Snapshot(
            ("step-1", StepState.Completed), ("step-2", StepState.Completed), ("step-3", StepState.Skipped)));

        brief.HasCheckpoint.Should().BeTrue();
        brief.AllDone.Should().BeTrue();
        brief.NextStepId.Should().BeNull();
        brief.RestorableCount.Should().Be(3);
    }

    [Fact]
    public void Describe_UnknownStepIdsInSnapshot_AreIgnored() {
        var brief = WorkflowResumeBrief.Describe(ThreeSteps(), Snapshot(("ghost-step", StepState.Completed)));

        brief.HasCheckpoint.Should().BeTrue();
        brief.RestorableCount.Should().Be(0);
        brief.NextStepId.Should().Be("step-1");
        brief.AllDone.Should().BeFalse();
    }
}
