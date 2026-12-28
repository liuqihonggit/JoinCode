namespace Core.Tests.Query.Gate;

/// <summary>
/// TASK380 / ADR 0261 审核收敛护栏测试 — 失败轮/返工/新类 churn/存量与 nit 分流/熔断不随返工清零。
/// </summary>
public sealed class ReviewConvergenceSessionTests {
    private static List<ReviewSwarmNodeCandidate> CodeThreeNodes() => [
        new("correctness", "verification", false, false),
        new("contract", "verification", false, false),
        new("tests", "verification", false, false),
    ];

    private static void CompleteRound(ReviewWorkflowSession workflow, string swarmId) {
        workflow.ValidateAndAcceptDispatch(swarmId, CodeThreeNodes(), false).Accepted.Should().BeTrue();
        var snapshots = new List<ReviewSwarmNodeSnapshot> {
            new("correctness", null, 0, ReviewSwarmNodeStatus.Completed),
            new("contract", null, 0, ReviewSwarmNodeStatus.Completed),
            new("tests", null, 0, ReviewSwarmNodeStatus.Completed),
        };
        workflow.ObserveSwarmNodes(swarmId, snapshots).Should().BeTrue();
    }

    private static RoundGateInvocation Invoke(
        RoundGateChoice choice, RoundGateVerdict verdict = RoundGateVerdict.None,
        string? defectClass = null, string? evidence = null, string? subject = null,
        FindingOrigin? origin = null) => new() {
        Choice = choice,
        Verdict = verdict,
        DefectClass = defectClass,
        Evidence = evidence ?? "本轮有可验证证据",
        Subject = subject,
        FindingOrigin = origin,
    };

    [Fact]
    public void FailRound_CountsOnce_FixesClass_ThenPassClosesLedger() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");

        var failStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        failStep.Review!.ReviewRounds.Should().Be(1);
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingFix);
        session.Ledger.HasOpenBlocking.Should().BeTrue();
        session.EvaluateStop(required: true).Allowed.Should().BeFalse();

        session.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界处理"));
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeFalse("没派新鱼群复审不得 pass");

        CompleteRound(workflow, "swarm-2");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        session.Ledger.HasOpenBlocking.Should().BeFalse("pass 后已修类应关闭");
        workflow.CleanRounds.Should().Be(1);
    }

    [Fact]
    public void ThreeFailRounds_FusesToReplan() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker")).Review!.ReviewRounds.Should().Be(1);
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker")).Review!.ReviewRounds.Should().Be(2);

        var third = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));

        third.Review!.ReviewRounds.Should().Be(3);
        third.Fuse.Should().NotBeNull();
        third.Fuse!.ForcedChoice.Should().Be(RoundGateChoice.Replan, "失败轮到上限必须强制重新规划");
        session.SelfAcceptFailStreak.Should().Be(3, "返工不清零自验失败连击");
    }

    [Fact]
    public void SameSubjectNewClassAfterRework_CountsChurn_AndFusesToReplan() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        session.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界"));
        CompleteRound(workflow, "swarm-2");

        var churnStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker,cache-leak:major", subject: "边界"));

        churnStep.Review!.ChurnCount.Should().Be(1);
        churnStep.Fuse.Should().NotBeNull();
        churnStep.Fuse!.ForcedChoice.Should().Be(RoundGateChoice.Replan);
    }

    [Fact]
    public void PreExistingFailure_DoesNotAdvanceReviewRounds() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");

        var failStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "legacy:blocker", origin: FindingOrigin.PreExisting));

        failStep.Review!.ReviewRounds.Should().Be(0);
        session.ReviewRounds.Should().Be(0);
        workflow.ReviewRounds.Should().Be(0);
        session.Ledger.PreExistingCount.Should().Be(1);
        session.Ledger.HasOpenBlocking.Should().BeFalse();
    }

    [Fact]
    public void NitOnlyFailure_DoesNotAdvanceReviewRounds() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");

        var failStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "naming:nit"));

        failStep.Review!.ReviewRounds.Should().Be(0);
        session.Ledger.NitCount.Should().Be(1);
        session.Ledger.HasOpenBlocking.Should().BeFalse();
    }

    [Fact]
    public void Rework_DoesNotResetSelfAcceptFailStreak_AndPassRequiresCleanRounds() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        session.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界"));

        session.SelfAcceptFailStreak.Should().Be(1);
        CompleteRound(workflow, "swarm-2");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.CleanRounds.Should().Be(1);
        session.Record(Invoke(RoundGateChoice.Done));
        session.EvaluateStop(required: true).Allowed.Should().BeFalse("连续 clean 未到 2 不得完成");
    }
}