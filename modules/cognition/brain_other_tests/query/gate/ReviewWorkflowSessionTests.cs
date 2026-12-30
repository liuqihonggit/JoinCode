namespace Core.Tests.Query.Gate;

/// <summary>
/// TASK382 / ADR 0261 审核鱼群工作流状态机测试 — 派审校验、节点聚合、replace 映射、收敛与阶段门禁。
/// </summary>
public sealed class ReviewWorkflowSessionTests {
    private static List<ReviewSwarmNodeCandidate> CodeThreeNodes() => [
        new("correctness", "verification", false, false),
        new("contract", "verification", false, false),
        new("tests", "verification", false, false),
    ];

    private static List<ReviewSwarmNodeSnapshot> Completed(params string[] ids) =>
        ids.Select(id => new ReviewSwarmNodeSnapshot(id, null, 0, ReviewSwarmNodeStatus.Completed)).ToList();

    private static ReviewWorkflowSession Started(ReviewerMode mode = ReviewerMode.ThreeFish) =>
        new(ReviewStandard.Code, mode);

    private static void CompleteThreeFishRound(ReviewWorkflowSession workflow, string swarmId) {
        workflow.ValidateAndAcceptDispatch(SwarmId.From(swarmId), CodeThreeNodes(), false).Accepted.Should().BeTrue();
        workflow.ObserveSwarmNodes(SwarmId.From(swarmId), Completed("correctness", "contract", "tests")).Should().BeTrue();
    }

    [Fact]
    public void Dispatch_RejectsWrongNodes_ThenAcceptsValidSwarm() {
        var workflow = Started();
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReviewDispatch);
        workflow.TryGetStopBlock(out var initialBlock).Should().BeTrue();
        initialBlock.Should().Contain("swarm_spawn");

        var wrong = workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-bad"), [new("goldfish", "verification", false, false)], false);
        wrong.Accepted.Should().BeFalse();
        workflow.PendingSwarmId.Should().BeNull();

        var ok = workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false);
        ok.Accepted.Should().BeTrue();
        workflow.PendingSwarmId.Should().Be(SwarmId.From("swarm-1"));
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReviewResults);
        workflow.TryGetStopBlock(out _).Should().BeFalse("等待回抛期间允许结束本轮");
    }

    [Fact]
    public void Dispatch_RejectsDuplicateSwarmId_AndSecondPendingSwarm() {
        var workflow = Started();
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeTrue();
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-2"), CodeThreeNodes(), false).Accepted.Should().BeFalse("已有待回抛鱼群不得重复提交");

        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1"), Completed("correctness", "contract", "tests")).Should().BeTrue();
        workflow.Phase.Should().Be(ReviewWorkflowPhase.ReviewAggregate);
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeFalse("复审必须使用新 swarm_id");
    }

    [Fact]
    public void ObserveSwarmNodes_ReplacedNode_MapsToOriginalRequiredIdByAttempt() {
        var workflow = Started();
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeTrue();

        var snapshots = new List<ReviewSwarmNodeSnapshot> {
            new("correctness", null, 0, ReviewSwarmNodeStatus.Failed),
            new("correctness-r1", "correctness", 1, ReviewSwarmNodeStatus.Completed),
            new("contract", null, 0, ReviewSwarmNodeStatus.Completed),
            new("tests", null, 0, ReviewSwarmNodeStatus.Completed),
        };
        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1"), snapshots).Should().BeTrue();

        workflow.Phase.Should().Be(ReviewWorkflowPhase.ReviewAggregate);
        workflow.LastReviewerRun.Should().Be(ReviewerRunState.Completed);
        workflow.CurrentFishRuns.Should().OnlyContain(r => r.State == ReviewSwarmNodeStatus.Completed);
    }

    [Fact]
    public void ObserveSwarmNodes_PartialFailure_StaysWaitingForRemainingCallback() {
        var workflow = Started();
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeTrue();

        var partial = new List<ReviewSwarmNodeSnapshot> {
            new("correctness", null, 0, ReviewSwarmNodeStatus.Completed),
            new("contract", null, 0, ReviewSwarmNodeStatus.Running),
            new("tests", null, 0, ReviewSwarmNodeStatus.Failed),
        };
        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1"), partial).Should().BeTrue();

        workflow.PendingSwarmId.Should().Be(SwarmId.From("swarm-1"));
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReviewResults);
        workflow.CurrentFishRuns.Should().Contain(r => r.NodeId == "tests" && r.State == ReviewSwarmNodeStatus.Failed);
    }

    [Fact]
    public void FullConvergence_TwoCleanRounds_ThenDoneAllowed() {
        var workflow = Started();
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);

        CompleteThreeFishRound(workflow, "swarm-1");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.CleanRounds.Should().Be(1);
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReReviewDispatch);
        session.EvaluateStop(required: true).Allowed.Should().BeFalse("只 clean 1 轮不得收尾");
        session.EvaluateStop(required: true).Reason.Should().Contain("复审");

        CompleteThreeFishRound(workflow, "swarm-2");
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.CleanRounds.Should().Be(2);
        workflow.IsConverged.Should().BeTrue();

        session.Record(Invoke(RoundGateChoice.Done));
        session.EvaluateStop(required: true).Allowed.Should().BeTrue();
    }

    [Fact]
    public void OneFishMode_ConvergesWithSingleGoldfishNode() {
        var workflow = Started(ReviewerMode.OneFish);
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        var goldfish = new List<ReviewSwarmNodeCandidate> { new("goldfish", "verification", false, false) };

        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1fish-a"), goldfish, false).Accepted.Should().BeTrue();
        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1fish-a"), Completed("goldfish")).Should().BeTrue();
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.CleanRounds.Should().Be(1);

        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1fish-b"), goldfish, false).Accepted.Should().BeTrue();
        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1fish-b"), Completed("goldfish")).Should().BeTrue();
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeTrue();
        workflow.IsConverged.Should().BeTrue();
    }

    [Fact]
    public void SelfAcceptPass_WithoutCompletedFish_IsRejected() {
        var workflow = Started();
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);

        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeFalse();
        session.EvaluateStop(required: true).Allowed.Should().BeFalse();
        workflow.CleanRounds.Should().Be(0);
    }

    [Fact]
    public void WriteAfterCompletedReview_ForcesFreshReviewBeforePass() {
        var workflow = Started();
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        CompleteThreeFishRound(workflow, "swarm-1");

        workflow.ObserveWrite().Should().BeTrue();
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReReviewDispatch);
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        session.SelfAcceptPassed.Should().BeFalse();
        workflow.CleanRounds.Should().Be(0);
    }

    [Fact]
    public void SingleFallback_IsRecognizedOnlyWhenNoPendingSwarm() {
        var workflow = Started();
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeTrue();
        workflow.ObserveSingleFallback().Should().BeFalse("待回抛鱼群期间不得走单条降级");

        var fallbackWorkflow = Started();
        fallbackWorkflow.ObserveSingleFallback().Should().BeTrue();
        fallbackWorkflow.LastReviewerRun.Should().Be(ReviewerRunState.SingleFallbackCompleted);
        fallbackWorkflow.Phase.Should().Be(ReviewWorkflowPhase.ReviewAggregate);
    }

    [Fact]
    public void FailedFish_AllTerminal_EntersAwaitingReplace_BlocksStopAndPass_ThenReplaceCompletes() {
        var workflow = Started();
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-1"), CodeThreeNodes(), false).Accepted.Should().BeTrue();
        var failed = new List<ReviewSwarmNodeSnapshot> {
            new("correctness", null, 0, ReviewSwarmNodeStatus.Completed),
            new("contract", null, 0, ReviewSwarmNodeStatus.Completed),
            new("tests-1", null, 1, ReviewSwarmNodeStatus.Failed),
        };

        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1"), failed).Should().BeTrue();
        workflow.Phase.Should().Be(ReviewWorkflowPhase.AwaitingReplace);
        workflow.LastReviewerRun.Should().Be(ReviewerRunState.NotRun);
        workflow.TryGetStopBlock(out var block).Should().BeTrue();
        block.Should().Contain("swarm_control(action=replace)");
        session.EvaluateStop(required: true).Allowed.Should().BeFalse("金鱼失败不得借 PendingSwarmId 收尾等待");
        session.EvaluateStop(required: true).Reason.Should().Contain("replace");

        var passStep = session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        passStep.Review.Should().NotBeNull();
        passStep.Review!.PassRejectReason.Should().NotBeNull();
        session.SelfAcceptPassed.Should().BeFalse();

        var afterReplace = failed.Append(new ReviewSwarmNodeSnapshot("worker-tests-r2", "tests-1", 2, ReviewSwarmNodeStatus.Completed)).ToList();
        workflow.ObserveSwarmNodes(SwarmId.From("swarm-1"), afterReplace).Should().BeTrue();
        workflow.Phase.Should().Be(ReviewWorkflowPhase.ReviewAggregate);
        workflow.LastReviewerRun.Should().Be(ReviewerRunState.Completed);
        workflow.PendingSwarmId.Should().BeNull();
    }

    [Fact]
    public void DispatchBeforeAggregatingCompletedRound_IsRejected() {
        var workflow = Started();
        CompleteThreeFishRound(workflow, "swarm-1");
        workflow.Phase.Should().Be(ReviewWorkflowPhase.ReviewAggregate);

        var early = workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-2"), CodeThreeNodes(), false);

        early.Accepted.Should().BeFalse();
        early.Reason.Should().Contain("round_gate");
        var session = new RoundGateSession(strictMode: false, reviewConvergenceEnabled: true, workflow: workflow);
        session.Record(Invoke(RoundGateChoice.SelfAccept, RoundGateVerdict.Pass));
        workflow.ValidateAndAcceptDispatch(SwarmId.From("swarm-2"), CodeThreeNodes(), false).Accepted.Should().BeTrue();
    }

    private static RoundGateInvocation Invoke(
        RoundGateChoice choice, RoundGateVerdict verdict = RoundGateVerdict.None,
        string? defectClass = null, string? evidence = null, string? subject = null, string? sources = null) => new() {
        Choice = choice,
        Verdict = verdict,
        DefectClass = defectClass,
        Evidence = evidence ?? "本轮有可验证证据",
        Subject = subject,
        Sources = sources,
    };
}