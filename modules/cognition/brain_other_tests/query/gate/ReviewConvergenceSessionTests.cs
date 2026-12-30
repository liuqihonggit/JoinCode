namespace Core.Tests.Query.Gate;

/// <summary>
/// TASK382 / ADR 0261 审核收敛护栏测试 — 失败轮/返工/新类 churn/存量与 nit 分流/熔断不随返工清零。
/// </summary>
public sealed class ReviewConvergenceSessionTests {
    private static List<ReviewSwarmNodeCandidate> CodeThreeNodes() => [
        new("correctness", "verification", false, false),
        new("contract", "verification", false, false),
        new("tests", "verification", false, false),
    ];

    private static void CompleteRound(ReviewWorkflowSession workflow, string swarmId) {
        workflow.ValidateAndAcceptDispatch(SwarmId.From(swarmId), CodeThreeNodes(), false).Accepted.Should().BeTrue();
        var snapshots = new List<ReviewSwarmNodeSnapshot> {
            new("correctness", null, 0, ReviewSwarmNodeStatus.Completed),
            new("contract", null, 0, ReviewSwarmNodeStatus.Completed),
            new("tests", null, 0, ReviewSwarmNodeStatus.Completed),
        };
        workflow.ObserveSwarmNodes(SwarmId.From(swarmId), snapshots).Should().BeTrue();
    }

    private static RoundGateInvocation Invoke(
        RoundGateChoice choice, RoundGateVerdict verdict = RoundGateVerdict.None,
        string? defectClass = null, string? evidence = null, string? subject = null,
        FindingOrigin? origin = null, string? sources = null) => new() {
        Choice = choice,
        Verdict = verdict,
        DefectClass = defectClass,
        Evidence = evidence ?? "本轮有可验证证据",
        Subject = subject,
        FindingOrigin = origin,
        Sources = sources,
    };

    [Fact]
    public void FailRound_CountsOnce_FixesClass_ThenPassClosesLedger() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-1");

        var failStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        failStep.Review.Should().NotBeNull();
        failStep.Review!.ReviewRounds.Should().Be(1);
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingFix);
        session.Ledger.HasOpenBlocking.Should().BeTrue();
        session.EvaluateStop(required: true).Allowed.Should().BeFalse();

        session.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界处理"));
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-skip-fix"), CodeThreeNodes(), false).Accepted.Should().BeFalse("失败后未写文件不得空转复审");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeFalse("没派新鱼群复审不得 pass");

        workflow.ObserveWrite().Should().BeTrue();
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
        var firstFail = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        firstFail.Review.Should().NotBeNull();
        firstFail.Review!.ReviewRounds.Should().Be(1);
        var secondFail = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        secondFail.Review.Should().NotBeNull();
        secondFail.Review!.ReviewRounds.Should().Be(2);

        var third = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));

        third.Review.Should().NotBeNull();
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
        workflow.ObserveWrite();
        CompleteRound(workflow, "swarm-2");

        var churnStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker,cache-leak:major", subject: "边界"));

        churnStep.Review.Should().NotBeNull();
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

        failStep.Review.Should().NotBeNull();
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

        failStep.Review.Should().NotBeNull();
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
        workflow.ObserveWrite();
        CompleteRound(workflow, "swarm-2");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.CleanRounds.Should().Be(1);
        session.Record(Invoke(RoundGateChoice.Done));
        session.EvaluateStop(required: true).Allowed.Should().BeFalse("连续 clean 未到 2 不得完成");
    }

    [Fact]
    public void ThreeFailRounds_SpreadAcrossCallbackQueries_StillFusesToReplan() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);

        CompleteRound(workflow, "swarm-q1");
        var first = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var firstStep = first.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        firstStep.Review.Should().NotBeNull();
        firstStep.Review!.ReviewRounds.Should().Be(1);

        workflow.ObserveWrite();
        CompleteRound(workflow, "swarm-q2");
        var second = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var secondStep = second.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));
        secondStep.Review.Should().NotBeNull();
        secondStep.Review!.ReviewRounds.Should().Be(2);

        workflow.ObserveWrite();
        CompleteRound(workflow, "swarm-q3");
        var third = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var step = third.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker"));

        step.Review.Should().NotBeNull();
        step.Review!.ReviewRounds.Should().Be(3, "回调唤醒新查询后账本与失败轮必须跨查询保留");
        step.Fuse.Should().NotBeNull();
        step.Fuse!.ForcedChoice.Should().Be(RoundGateChoice.Replan);
        third.Ledger.Count.Should().Be(1, "跨查询共享同一份审核发现账本");
        third.Ledger.Findings.Single().FirstRound.Should().Be(1);
    }

    [Fact]
    public void Churn_AcrossCallbackQueries_WithOmittedSubject_StillFuses() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        CompleteRound(workflow, "swarm-c1");
        var first = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        first.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker", subject: "边界处理"));
        first.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界处理"));
        workflow.ObserveWrite();

        CompleteRound(workflow, "swarm-c2");
        var second = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var churnStep = second.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker,cache-leak:major"));

        churnStep.Review.Should().NotBeNull();
        churnStep.Review!.ChurnCount.Should().Be(1, "未重复填 subject 也不应漏判 churn");
        churnStep.Fuse.Should().NotBeNull();
        churnStep.Fuse!.ForcedChoice.Should().Be(RoundGateChoice.Replan);
    }

    [Fact]
    public void SameClassReworkOverLimit_AcrossCallbackQueries_FusesToReplan() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var first = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        first.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界")).Fuse.Should().BeNull();
        var second = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        second.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界")).Fuse.Should().BeNull();
        var third = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var step = third.Record(Invoke(RoundGateChoice.Rework, defectClass: "boundary:blocker", subject: "边界"));

        workflow.MaxClassReworkCount().Should().Be(3);
        step.Fuse.Should().NotBeNull();
        step.Fuse!.ForcedChoice.Should().Be(RoundGateChoice.Replan);
    }

    [Fact]
    public void RoundGateSources_AreRecordedOnLedgerFinding() {
        var workflow = new ReviewWorkflowSession(ReviewStandard.Code, ReviewerMode.ThreeFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteRound(workflow, "swarm-src");

        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Fail, "boundary:blocker", sources: "correctness, contract"));

        session.Ledger.Findings.Single().Sources.Should().Equal("correctness", "contract");
    }
}