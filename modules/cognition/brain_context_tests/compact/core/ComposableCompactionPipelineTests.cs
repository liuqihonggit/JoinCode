namespace Core.Context.Compact;

/// <summary>
/// DSG085 组合式压缩管线零件测试 — 预设链解析、自定义任意组合、顺序执行、回滚与不变量、
/// 保护钉恢复、窗口凭据校验、提案解析与策略边界。
/// </summary>
public sealed class ComposableCompactionPipelineTests {
    [Theory]
    [InlineData(CompactionStrategy.ClaudeCode, "microcompact", "legacy-summary")]
    [InlineData(CompactionStrategy.MapReduce, "microcompact", "chunk-map-reduce")]
    [InlineData(CompactionStrategy.Handoff, "microcompact", "handoff")]
    public void PlanCatalog_Presets_ComposeRequestAndPersistedStages(
        CompactionStrategy strategy,
        string expectedRequestStage,
        string expectedPersistedStage) {
        var plan = CompactionPlanCatalog.ForStrategy(strategy);

        plan.For(CompactionScope.Request).Select(stage => stage.Id).Should().Equal(expectedRequestStage);
        plan.For(CompactionScope.Persisted).Select(stage => stage.Id).Should().Equal(expectedPersistedStage);
        plan.ChainText.Should().Contain(expectedRequestStage).And.Contain(expectedPersistedStage);
    }

    [Fact]
    public void PlanCatalog_LegacySummary_IsHostExecuted_AndNotBuiltIntoPipeline() {
        var stages = CompactionPlanCatalog.BuildPersistedStages(
            CompactionStrategy.ClaudeCode, null, null);

        stages.Should().BeEmpty("legacy-summary 由宿主既有摘要链路执行，不进入持久化管线");
    }

    [Fact]
    public void RequestPipeline_CustomComposition_RunsInOrderAndRecordsTrace() {
        var calls = new List<string>();
        var second = CreateRequestStage("stage-b", order: 200, CompactionStageKind.LegacySummary, (ctx, _) => {
            calls.Add("b");
            ctx.WorkingMessages = [new ApiMessage(MessageRole.User, ctx.WorkingMessages[0].Content + "-b")];
            return new CompactionRequestStageResult { Applied = true, TokensBefore = 10, TokensAfter = 8 };
        });
        var first = CreateRequestStage("stage-a", order: 100, CompactionStageKind.Microcompact, (ctx, _) => {
            calls.Add("a");
            ctx.WorkingMessages = [new ApiMessage(MessageRole.User, ctx.WorkingMessages[0].Content + "-a")];
            return new CompactionRequestStageResult { Applied = true, TokensBefore = 12, TokensAfter = 10 };
        });
        // 故意逆序传入，管线仍按 Descriptor.Order 排序执行。
        var pipeline = new RequestCompactionPipeline(PlanId.From("custom"), [second.Object, first.Object]);
        var context = new CompactionRequestContext(
            SessionId.From("s-pipeline"),
            [new ApiMessage(MessageRole.User, "hello")]);

        var result = pipeline.Execute(context);

        result.Succeeded.Should().BeTrue();
        result.Changed.Should().BeTrue();
        calls.Should().Equal("a", "b");
        result.Messages[0].Content.Should().Be("hello-a-b");
        result.Trace.Select(entry => entry.StageId.Value).Should().Equal("stage-a", "stage-b");
        result.Trace.Should().OnlyContain(entry => entry.Status == CompactionStageStatus.Applied);
    }

    [Fact]
    public void RequestPipeline_StageException_RollsBackWholeMessageList() {
        var first = CreateRequestStage("ok", order: 100, CompactionStageKind.Microcompact, (ctx, _) => {
            ctx.WorkingMessages = [new ApiMessage(MessageRole.User, "changed")];
            return new CompactionRequestStageResult { Applied = true };
        });
        var second = CreateRequestStage("boom", order: 200, CompactionStageKind.LegacySummary, (_, _) =>
            throw new InvalidOperationException("boom"));
        var pipeline = new RequestCompactionPipeline(PlanId.From("rollback"), [first.Object, second.Object]);
        var context = new CompactionRequestContext(
            SessionId.From("s-rollback"),
            [new ApiMessage(MessageRole.User, "original")]);

        var result = pipeline.Execute(context);

        result.Succeeded.Should().BeFalse();
        result.Changed.Should().BeFalse();
        result.FailureReason.Should().Contain("boom").And.Contain("InvalidOperationException");
        result.Messages.Should().ContainSingle().Which.Content.Should().Be("original");
        context.WorkingMessages.Should().ContainSingle().Which.Content.Should().Be("original");
        result.Trace.Last().Status.Should().Be(CompactionStageStatus.Failed);
    }

    [Fact]
    public void RequestPipeline_MicrocompactShapeViolation_RollsBackAndFails() {
        var structural = CreateRequestStage("drop", order: 100, CompactionStageKind.Microcompact, (ctx, _) => {
            ctx.WorkingMessages = ctx.WorkingMessages.Skip(1).ToList();
            return new CompactionRequestStageResult { Applied = true };
        });
        var pipeline = new RequestCompactionPipeline(PlanId.From("shape"), [structural.Object]);
        var context = new CompactionRequestContext(
            SessionId.From("s-shape"),
            [new ApiMessage(MessageRole.User, "one"), new ApiMessage(MessageRole.Assistant, "two")]);

        var result = pipeline.Execute(context);

        result.Succeeded.Should().BeFalse();
        result.FailureReason.Should().Contain("改变消息条数");
        result.Messages.Should().HaveCount(2);
        result.Messages[0].Content.Should().Be("one");
    }

    [Fact]
    public void RequestPipeline_StageClaimsAppliedButContentUnchanged_ReportsChangedFalse() {
        var noop = CreateRequestStage("noop", order: 100, CompactionStageKind.Microcompact, (_, _) =>
            new CompactionRequestStageResult { Applied = true, TokensBefore = 10, TokensAfter = 10 });
        var pipeline = new RequestCompactionPipeline(PlanId.From("truth"), [noop.Object]);
        var context = new CompactionRequestContext(SessionId.From("s-truth"), [new ApiMessage(MessageRole.User, "same")]);

        var result = pipeline.Execute(context);

        result.Succeeded.Should().BeTrue();
        result.Changed.Should().BeFalse("Changed 以真实内容差异为准，不信任算子自报 Applied");
        result.Messages[0].Content.Should().Be("same");
    }

    [Fact]
    public async Task PersistedPipeline_StageException_RollsBackStateAndKeepsFailureReason() {
        var keep = CreatePersistedStage("keep", order: 100, CompactionStageKind.LegacySummary, ctx => {
            ctx.State.RootMapId = RootMapId.From("kept-root");
            return Task.FromResult(new PersistedCompactionStageResult(CompactionStageStatus.Applied));
        });
        var boom = CreatePersistedStage("boom", order: 200, CompactionStageKind.LegacySummary, ctx => {
            ctx.State.HandoffDocument = "partial-write";
            throw new InvalidOperationException("persist_boom");
        });
        var pipeline = new PersistedCompactionPipeline(PlanId.From("exception"), [keep.Object, boom.Object]);
        var context = new PersistedCompactionContext(SessionId.From("s-persist-ex"), [new ApiMessage(MessageRole.User, "h")]);

        var result = await pipeline.ExecuteAsync(context).ConfigureAwait(true);

        result.Succeeded.Should().BeFalse();
        result.FailureReason.Should().Contain("persist_boom").And.Contain("InvalidOperationException");
        result.State.RootMapId.Should().Be(RootMapId.From("kept-root"));
        result.State.HandoffDocument.Should().BeNull("异常步骤状态必须回滚");
        result.Trace.Last().Status.Should().Be(CompactionStageStatus.Failed);
    }

    [Fact]
    public async Task ComposableService_MismatchedProposalStrategy_KeepsActivePlanAndRecordsWarning() {
        var mapFold = new Mock<IContextMapFoldService>();
        mapFold.SetupGet(service => service.Mode).Returns(ContextMapFoldMode.MapFold);
        mapFold.Setup(service => service.ExecuteAsync(It.IsAny<ContextMapFoldRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContextMapFoldOutcome { WindowSwitched = true, RootMapId = RootMapId.From("map-root-1") });
        await using var sut = new ComposableCompactionService(mapFold.Object, null);

        var result = await sut.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = CompactionStrategy.MapReduce,
            SessionId = SessionId.From("s-warn"),
            Messages = [new ApiMessage(MessageRole.User, "history")],
            Proposal = new CompactionProposal { StrategyHint = CompactionStrategyHint.Handoff },
        }).ConfigureAwait(true);

        result.PlanId.Should().Be(PlanId.From("map-reduce"));
        result.Warnings.Should().ContainSingle().Which.Should().Contain("已忽略");
        result.State.WindowSwitched.Should().BeTrue();
    }

    [Fact]
    public void RequestPipeline_SkippedStage_LeavesMessagesUnchanged() {
        var skipped = CreateRequestStage("skip", order: 100, CompactionStageKind.Microcompact, (_, _) => {
            throw new InvalidOperationException("should not execute");
        });
        skipped.Setup(stage => stage.ShouldExecute(It.IsAny<CompactionRequestContext>())).Returns(false);
        var pipeline = new RequestCompactionPipeline(PlanId.From("skip"), [skipped.Object]);
        var context = new CompactionRequestContext(
            SessionId.From("s-skip"),
            [new ApiMessage(MessageRole.User, "same")]);

        var result = pipeline.Execute(context);

        result.Succeeded.Should().BeTrue();
        result.Changed.Should().BeFalse();
        result.Trace.Should().ContainSingle().Which.Status.Should().Be(CompactionStageStatus.Skipped);
        context.WorkingMessages[0].Content.Should().Be("same");
    }

    [Fact]
    public async Task PersistedPipeline_CustomComposition_RollsBackFailedStepState() {
        var keep = CreatePersistedStage("keep", order: 100, CompactionStageKind.LegacySummary, ctx => {
            ctx.State.RootMapId = RootMapId.From("kept-root");
            return Task.FromResult(new PersistedCompactionStageResult(CompactionStageStatus.Applied, "kept"));
        });
        var fail = CreatePersistedStage("fail", order: 200, CompactionStageKind.LegacySummary, ctx => {
            ctx.State.HandoffDocument = "should-be-rolled-back";
            return Task.FromResult(new PersistedCompactionStageResult(CompactionStageStatus.Failed, "second_failed"));
        });
        var pipeline = new PersistedCompactionPipeline(PlanId.From("custom-persisted"), [fail.Object, keep.Object]);
        var context = new PersistedCompactionContext(
            SessionId.From("s-persist"),
            [new ApiMessage(MessageRole.User, "history")]);

        var result = await pipeline.ExecuteAsync(context).ConfigureAwait(true);

        result.Succeeded.Should().BeFalse();
        result.Changed.Should().BeTrue("前一步已生效");
        result.FailureReason.Should().Be("second_failed");
        result.State.RootMapId.Should().Be(RootMapId.From("kept-root"));
        result.State.HandoffDocument.Should().BeNull("失败步骤的修改必须回滚");
        result.Trace.Select(entry => entry.StageId.Value).Should().Equal("keep", "fail");
        result.Trace.Last().Status.Should().Be(CompactionStageStatus.Failed);
    }

    [Fact]
    public async Task PersistedPipeline_AppliedWindowStageWithoutCredential_FailsAndRollsBack() {
        var stage = CreatePersistedStage(
            "chunk-map-reduce",
            order: 200,
            CompactionStageKind.ChunkMapReduce,
            ctx => {
                ctx.State.WindowSwitched = true;
                return Task.FromResult(new PersistedCompactionStageResult(CompactionStageStatus.Applied));
            },
            maySwitchWindow: true);
        var pipeline = new PersistedCompactionPipeline(PlanId.From("credential"), [stage.Object]);
        var context = new PersistedCompactionContext(
            SessionId.From("s-cred"), [new ApiMessage(MessageRole.User, "history")]);

        var result = await pipeline.ExecuteAsync(context).ConfigureAwait(true);

        result.Succeeded.Should().BeFalse();
        result.FailureReason.Should().Contain("缺少 rootMapId");
        result.State.WindowSwitched.Should().BeFalse();
        result.State.RootMapId.Should().BeNull();
    }

    [Fact]
    public async Task MicrocompactStage_WithPreserveAnchor_RestoresProtectedOldToolResult() {
        var microcompact = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = BuildToolHistory(7, anchoredToolIndex: 0, ordinaryOldToolIndex: 1);
        var stage = new MicrocompactStage(microcompact, keepRecent: 5);
        var proposal = new CompactionProposal { Preserve = ["PIN-ANCHOR-XYZ"] };
        var context = new CompactionRequestContext(SessionId.From("s-anchor"), messages, proposal);

        var result = stage.Execute(context);

        var toolContents = context.WorkingMessages.Where(message => message.Role == MessageRole.Tool)
            .Select(message => message.Content).ToList();
        toolContents.Should().HaveCount(7);
        toolContents[0].Should().Contain("PIN-ANCHOR-XYZ", "保护钉内容必须机械恢复");
        toolContents[1].Should().Be(ContentReplacementConstants.ToolResultClearedMessage);
        toolContents.Skip(2).Should().OnlyContain(content => content.Contains("recent-", StringComparison.Ordinal));
        result.Applied.Should().BeTrue();
        result.RestoredAnchors.Should().Be(1);
        result.TokensAfter.Should().BeLessThan(result.TokensBefore);
    }

    [Fact]
    public async Task MicrocompactStage_WithoutPreserveAnchor_ClearsAllOldToolResults() {
        var microcompact = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = BuildToolHistory(7, anchoredToolIndex: 0, ordinaryOldToolIndex: 1);
        var stage = new MicrocompactStage(microcompact, keepRecent: 5);
        var context = new CompactionRequestContext(SessionId.From("s-no-anchor"), messages);

        var result = stage.Execute(context);

        var toolContents = context.WorkingMessages.Where(message => message.Role == MessageRole.Tool)
            .Select(message => message.Content).ToList();
        toolContents[0].Should().Be(ContentReplacementConstants.ToolResultClearedMessage);
        toolContents[1].Should().Be(ContentReplacementConstants.ToolResultClearedMessage);
        result.RestoredAnchors.Should().Be(0);
        result.Applied.Should().BeTrue();
    }

    [Fact]
    public async Task ComposableService_MapReduce_AppliesAndRecordsWindowCredential() {
        var mapFold = new Mock<IContextMapFoldService>();
        var captured = new List<ContextMapFoldRequest>();
        mapFold.SetupGet(service => service.Mode).Returns(ContextMapFoldMode.MapFold);
        mapFold.Setup(service => service.ExecuteAsync(It.IsAny<ContextMapFoldRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ContextMapFoldRequest request, CancellationToken _) => captured.Add(request))
            .ReturnsAsync(new ContextMapFoldOutcome {
                WindowSwitched = true,
                RootMapId = RootMapId.From("map-root-abc"),
                ChunkCount = 2,
                MessagesRemoved = 4,
                MessagesPreserved = 1,
                PostCompactTokens = 40,
            });
        await using var sut = new ComposableCompactionService(mapFold.Object, null);

        var result = await sut.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = CompactionStrategy.MapReduce,
            SessionId = SessionId.From("s-map"),
            Messages = [new ApiMessage(MessageRole.User, "history")],
            Proposal = new CompactionProposal { Goal = "保留接口", Preserve = ["PIN-9"] },
        }).ConfigureAwait(true);

        result.Succeeded.Should().BeTrue();
        result.Changed.Should().BeTrue();
        result.PlanId.Should().Be(PlanId.From("map-reduce"));
        result.State.WindowSwitched.Should().BeTrue();
        result.State.RootMapId.Should().Be(RootMapId.From("map-root-abc"));
        result.Trace.Should().ContainSingle().Which.StageId.Value.Should().Be("chunk-map-reduce");
        result.Trace[0].Status.Should().Be(CompactionStageStatus.Applied);
        captured.Should().ContainSingle();
        var mapProposal = captured[0].Proposal ?? CompactionProposal.Empty;
        mapProposal.Goal.Should().Be("保留接口");
        mapProposal.Preserve.Should().Equal("PIN-9");
    }

    [Fact]
    public async Task ComposableService_Handoff_MapsOutcomeToUnifiedState() {
        var handoff = new Mock<IContextHandoffService>();
        var captured = new List<ContextHandoffRequest>();
        handoff.SetupGet(service => service.Mode).Returns(ContextHandoffMode.Handoff);
        handoff.Setup(service => service.ExecuteAsync(It.IsAny<ContextHandoffRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ContextHandoffRequest request, CancellationToken _) => captured.Add(request))
            .ReturnsAsync(new ContextHandoffOutcome {
                State = ContextHandoffState.ActiveWithArchive,
                WindowSwitched = true,
                HandoffId = HandoffId.From("handoff-123"),
                CheckpointDocument = "doc",
                MessagesRemoved = 3,
                MessagesPreserved = 1,
                PostCompactTokens = 22,
            });
        await using var sut = new ComposableCompactionService(null, handoff.Object);

        var result = await sut.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = CompactionStrategy.Handoff,
            SessionId = SessionId.From("s-handoff"),
            Messages = [new ApiMessage(MessageRole.User, "history")],
            Proposal = new CompactionProposal { Goal = "保留接口", Focus = ["认证"] },
        }).ConfigureAwait(true);

        result.Succeeded.Should().BeTrue();
        result.State.WindowSwitched.Should().BeTrue();
        result.State.HandoffId.Should().Be(HandoffId.From("handoff-123"));
        result.State.HandoffDocument.Should().Be("doc");
        result.PlanId.Should().Be(PlanId.From("handoff"));
        captured.Should().ContainSingle();
        var handoffProposal = captured[0].Proposal ?? CompactionProposal.Empty;
        handoffProposal.Goal.Should().Be("保留接口");
        handoffProposal.Focus.Should().Equal("认证");
    }

    [Fact]
    public async Task ComposableService_MapReduceShadow_RecordsIndexButDoesNotSwitch() {
        var mapFold = new Mock<IContextMapFoldService>();
        mapFold.SetupGet(service => service.Mode).Returns(ContextMapFoldMode.Shadow);
        mapFold.Setup(service => service.ExecuteAsync(It.IsAny<ContextMapFoldRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContextMapFoldOutcome {
                ShadowRecorded = true,
                RootMapId = RootMapId.From("map-root-shadow"),
                ChunkCount = 2,
                FallbackReason = "shadow",
            });
        await using var sut = new ComposableCompactionService(mapFold.Object, null);

        var result = await sut.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = CompactionStrategy.MapReduce,
            SessionId = SessionId.From("s-shadow"),
            Messages = [new ApiMessage(MessageRole.User, "history")],
        }).ConfigureAwait(true);

        result.Succeeded.Should().BeTrue();
        result.Changed.Should().BeFalse();
        result.State.WindowSwitched.Should().BeFalse();
        result.State.ShadowRecorded.Should().BeTrue();
        result.State.RootMapId.Should().Be(RootMapId.From("map-root-shadow"));
        result.Trace[0].Status.Should().Be(CompactionStageStatus.Skipped);
        result.Trace[0].Detail.Should().Be("shadow_recorded");
    }

    [Fact]
    public async Task ComposableService_MapReduceFailure_ReturnsFailureStateForLegacyFallback() {
        var mapFold = new Mock<IContextMapFoldService>();
        mapFold.SetupGet(service => service.Mode).Returns(ContextMapFoldMode.MapFold);
        mapFold.Setup(service => service.ExecuteAsync(It.IsAny<ContextMapFoldRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContextMapFoldOutcome { FallbackReason = "write_timeout" });
        await using var sut = new ComposableCompactionService(mapFold.Object, null);

        var result = await sut.ExecuteAsync(new ComposableCompactionRequest {
            Strategy = CompactionStrategy.MapReduce,
            SessionId = SessionId.From("s-fail"),
            Messages = [new ApiMessage(MessageRole.User, "history")],
        }).ConfigureAwait(true);

        result.Succeeded.Should().BeFalse();
        result.Changed.Should().BeFalse();
        result.State.WindowSwitched.Should().BeFalse();
        result.State.FallbackReason.Should().BeNull("失败步骤的状态必须回滚");
        result.FailureReason.Should().Be("write_timeout");
    }

    [Fact]
    public void ProposalParser_JsonProposal_ExtractsClampsAndBuildsInstruction() {
        var longFocus = new string('f', 700);
        var raw = """
            {"goal":"保留接口契约","focus":["认证","认证","api", "LONG"],"preserve":" PIN-1 ","strategy":"map-reduce","targetTokens":12000}
            """.Replace("LONG", longFocus, StringComparison.Ordinal);

        var parsed = CompactionProposalParser.Parse(raw);

        parsed.Error.Should().BeNull();
        parsed.IsStructured.Should().BeTrue();
        parsed.Proposal.Goal.Should().Be("保留接口契约");
        parsed.Proposal.Focus.Should().Equal("认证", "api", longFocus[..CompactionProposalParser.MaxItemLength]);
        parsed.Proposal.Preserve.Should().Equal("PIN-1");
        parsed.Proposal.StrategyHint.Should().Be(CompactionStrategyHint.MapReduce);
        parsed.Proposal.TargetTokens.Should().Be(12000);
        parsed.CustomInstructions.Should().Contain("保留接口契约").And.Contain("重点关注").And.Contain("必须保留: PIN-1").And.Contain("目标 token: 12000");
    }

    [Fact]
    public void ProposalParser_PlainAndBrokenJson_FallBackToLegacyInstruction() {
        var plain = CompactionProposalParser.Parse("聚焦代码变更要点");
        plain.IsStructured.Should().BeFalse();
        plain.Error.Should().BeNull();
        plain.CustomInstructions.Should().Be("聚焦代码变更要点");
        plain.Proposal.Goal.Should().Be("聚焦代码变更要点");

        var broken = CompactionProposalParser.Parse("{not-json");
        broken.IsStructured.Should().BeFalse();
        broken.Error.Should().BeNull();
        broken.CustomInstructions.Should().Be("{not-json");

        var envelope = CompactionProposalParser.Parse("{\"instructions\":\"聚焦接口契约\"}");
        envelope.Error.Should().BeNull();
        envelope.IsStructured.Should().BeFalse();
        envelope.CustomInstructions.Should().Be("聚焦接口契约");
    }

    [Fact]
    public void ProposalParser_NestedStructuredEnvelope_IsUnwrapped() {
        var parsed = CompactionProposalParser.Parse("{\"instructions\":\"{\\\"goal\\\":\\\"嵌套目标\\\",\\\"preserve\\\":[\\\"PIN-9\\\"]}\"}");

        parsed.Error.Should().BeNull();
        parsed.IsStructured.Should().BeTrue();
        parsed.Proposal.Goal.Should().Be("嵌套目标");
        parsed.Proposal.Preserve.Should().Equal("PIN-9");
    }

    [Theory]
    [InlineData("{\"strategy\":\"bogus\"}", "strategy")]
    [InlineData("{\"targetTokens\":10}", "targetTokens")]
    [InlineData("{\"focus\":\"ok\",\"goal\":123}", "goal")]
    [InlineData("{\"focus\":[1]}", "focus")]
    public void ProposalParser_InvalidStructuredFields_ReturnError(string raw, string expectedErrorPart) {
        var parsed = CompactionProposalParser.Parse(raw);

        parsed.IsStructured.Should().BeTrue();
        parsed.Error.Should().Contain(expectedErrorPart);
    }

    [Fact]
    public void ProposalPolicy_BuildPromptGuidance_IncludesGoalFocusPreserveAndTarget() {
        var guidance = CompactionProposalPolicy.BuildPromptGuidance(new CompactionProposal {
            Goal = "保留接口契约",
            Focus = ["认证"],
            Preserve = ["PIN-9"],
            TargetTokens = 4000,
        });

        guidance.Should().Contain("压缩目标: 保留接口契约").And.Contain("重点关注: 认证")
            .And.Contain("必须保留以下内容").And.Contain("PIN-9").And.Contain("目标 token 上限: 4000");
        CompactionProposalPolicy.BuildPromptGuidance(CompactionProposal.Empty).Should().BeEmpty();
    }

    [Fact]
    public void ProposalPolicy_MismatchedHint_IsIgnoredWithWarning_AndMatchedHintAccepted() {
        var mismatch = CompactionProposalPolicy.ResolveStrategy(
            CompactionStrategy.MapReduce,
            new CompactionProposal { StrategyHint = CompactionStrategyHint.Handoff });
        mismatch.Strategy.Should().Be(CompactionStrategy.MapReduce);
        mismatch.Warning.Should().Contain("handoff").And.Contain("map-reduce").And.Contain("已忽略");

        var matched = CompactionProposalPolicy.ResolveStrategy(
            CompactionStrategy.Handoff,
            new CompactionProposal { StrategyHint = CompactionStrategyHint.Handoff });
        matched.Strategy.Should().Be(CompactionStrategy.Handoff);
        matched.Warning.Should().BeNull();
    }

    private static Mock<IRequestCompactionStage> CreateRequestStage(
        string id,
        int order,
        CompactionStageKind kind,
        Func<CompactionRequestContext, bool, CompactionRequestStageResult> execute) {
        var stage = new Mock<IRequestCompactionStage>();
        stage.SetupGet(s => s.Descriptor).Returns(new CompactionStageDescriptor {
            Id = id,
            Kind = kind,
            Scope = CompactionScope.Request,
            Order = order,
            DisplayName = id,
        });
        stage.Setup(s => s.ShouldExecute(It.IsAny<CompactionRequestContext>())).Returns(true);
        stage.Setup(s => s.Execute(It.IsAny<CompactionRequestContext>()))
            .Returns((CompactionRequestContext context) => execute(context, true));
        return stage;
    }

    private static Mock<IPersistedCompactionStage> CreatePersistedStage(
        string id,
        int order,
        CompactionStageKind kind,
        Func<PersistedCompactionContext, Task<PersistedCompactionStageResult>> execute,
        bool maySwitchWindow = false) {
        var stage = new Mock<IPersistedCompactionStage>();
        stage.SetupGet(s => s.Descriptor).Returns(new CompactionStageDescriptor {
            Id = id,
            Kind = kind,
            Scope = CompactionScope.Persisted,
            Order = order,
            DisplayName = id,
            MaySwitchWindow = maySwitchWindow,
        });
        stage.Setup(s => s.ShouldExecute(It.IsAny<PersistedCompactionContext>())).Returns(true);
        stage.Setup(s => s.ExecuteAsync(It.IsAny<PersistedCompactionContext>(), It.IsAny<CancellationToken>()))
            .Returns((PersistedCompactionContext context, CancellationToken _) => execute(context));
        return stage;
    }

    private static List<ApiMessage> BuildToolHistory(int toolResultCount, int anchoredToolIndex, int ordinaryOldToolIndex) {
        var messages = new List<ApiMessage>();
        for (var i = 0; i < toolResultCount; i++) {
            var id = ToolCallId.From($"call_{i}");
            var toolCalls = new List<Dictionary<string, JsonElement>> {
                new() {
                    ["Id"] = JsonSerializer.SerializeToElement(id),
                    ["Name"] = JsonSerializer.SerializeToElement("bash"),
                    ["Arguments"] = JsonSerializer.SerializeToElement("{}"),
                },
            };
            messages.Add(new ApiMessage(MessageRole.Assistant, string.Empty, new Dictionary<string, JsonElement> {
                ["ToolCalls"] = JsonSerializer.SerializeToElement(toolCalls, ComposableToolJsonContext.Default.ListDictionaryStringJsonElement),
            }));
            var content = i == anchoredToolIndex
                ? $"PIN-ANCHOR-XYZ body-{i} {new string('a', 200)}"
                : i == ordinaryOldToolIndex
                    ? $"old-body-{i} {new string('b', 200)}"
                    : $"recent-{i} body {new string('c', 200)}";
            messages.Add(new ApiMessage(MessageRole.Tool, content, new Dictionary<string, JsonElement> {
                ["ToolCallId"] = JsonSerializer.SerializeToElement(id),
            }));
        }
        return messages;
    }
}

[JsonSerializable(typeof(List<Dictionary<string, JsonElement>>))]
internal sealed partial class ComposableToolJsonContext : JsonSerializerContext;
