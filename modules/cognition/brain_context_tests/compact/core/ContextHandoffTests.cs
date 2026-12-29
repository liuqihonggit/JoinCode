namespace Core.Context.Compact;

/// <summary>
/// 上下文交接实验（DSG082）关键点：三开关模式矩阵、触发阈值、交接文档 8 字段校验、影子台账。
/// </summary>
[Collection("EnvFlags")]
public sealed class ContextHandoffTests {
    private const string ValidDocument = """
        ## 1. 当前目标
        完成上下文交接链路。
        ## 2. 已完成项
        开关与启动诊断已接。
        ## 3. 关键决策与理由
        影子模式默认开启，避免直接改历史。
        ## 4. 失败/否决方案
        否决直接改现有摘要提示词。
        ## 5. 工作集（改动文件/命令/结果）
        改动 ContextHandoffTests；命令 dotnet test；结果通过。
        ## 6. 风险与注意事项
        写台账失败不影响主任务。
        ## 7. 待验证项
        正式切窗链路待 P2 验证。
        ## 8. 下一步
        实现窗口切换与档案检索。
        """;

    [Theory]
    [InlineData("0", "1", "1", ContextHandoffMode.Legacy)]
    [InlineData("1", "1", "1", ContextHandoffMode.Shadow)]
    [InlineData("1", "0", "1", ContextHandoffMode.Handoff)]
    [InlineData("1", "0", "0", ContextHandoffMode.HandoffNoArchive)]
    public void Mode_FollowsThreeSwitches(string enabled, string shadow, string history, ContextHandoffMode expected) {
        using var env = SetHandoffEnv(enabled, shadow, history);

        JccContextHandoffMode.Mode.Should().Be(expected);
    }

    [Fact]
    public async Task ShouldAutoCompact_ShadowMode_UsesTriggerPercent() {
        var flags = FeatureFlagCatalog.Default.Flags;
        var parameters = FeatureFlagCatalog.Default.Parameters;
        using var env = EnvVarScope.Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "1")
            .Add(parameters["ContextHandoff.TriggerPercent"].Env, "80");
        await using var sut = CreateAutoCompact();

        sut.ShouldAutoCompact(160_000, 200_000).Should().BeTrue("80% × 200K = 160K 触发");
        sut.ShouldAutoCompact(159_999, 200_000).Should().BeFalse("低于 80% 不触发");
    }

    [Fact]
    public async Task ShouldAutoCompact_LegacyMode_KeepsOriginalThreshold() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextHandoff"].Env, "0");
        await using var sut = CreateAutoCompact();

        sut.ShouldAutoCompact(160_000, 200_000).Should().BeFalse("Legacy 不在 80% 触发");
        sut.ShouldAutoCompact(167_000, 200_000).Should().BeTrue("Legacy 保持原硬阈值 200K-20K-13K");
    }

    [Fact]
    public async Task CheckpointWriter_ValidDocument_ReportsEightFields() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidDocument);
        await using var sut = CreateWriter(chat.Object);

        var result = await sut.WriteAsync(CreateRequest());

        result.Success.Should().BeTrue();
        result.FieldsComplete.Should().Be(8);
        result.Document.Should().Contain("## 1. 当前目标");
    }

    [Fact]
    public async Task CheckpointWriter_MissingField_FailsValidation() {
        var document = ValidDocument.ReplaceLineEndings("\n").Replace("## 8. 下一步\n实现窗口切换与档案检索。", string.Empty, StringComparison.Ordinal);
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        await using var sut = CreateWriter(chat.Object);

        var result = await sut.WriteAsync(CreateRequest());

        result.Success.Should().BeFalse();
        result.FieldsComplete.Should().Be(7);
        result.FailureReason.Should().Contain("incomplete_fields");
    }

    [Fact]
    public async Task CheckpointWriter_OverTokenLimit_FailsValidation() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidDocument);
        var options = new ContextHandoffOptions {
            TriggerPercent = 80,
            RecentMessagesToKeep = 6,
            CheckpointMaxTokens = 10,
            WriteTimeoutMs = 60000,
        };
        await using var sut = new ContextHandoffCheckpointWriter(
            chat.Object,
            new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance),
            options);

        var result = await sut.WriteAsync(CreateRequest());

        result.Success.Should().BeFalse();
        result.FailureReason.Should().Be("checkpoint_too_large");
        result.CheckpointTokens.Should().BeGreaterThan(10);
    }

    [Fact]
    public async Task ShadowService_ValidDocument_WritesLedgerAndDocument_WithoutTouchingHistory() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "1");
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidDocument);
        var fs = CreateFileSystem();
        var options = TestOptions();
        await using var sut = new ContextHandoffService(CreateWriter(chat.Object, options), fs, options);

        var outcome = await sut.ExecuteAsync(CreateRequest());

        outcome.State.Should().Be(ContextHandoffState.ShadowRecorded);
        outcome.FallbackToLegacy.Should().BeTrue("影子模式行为不变，继续 Legacy 压缩");
        outcome.WindowSwitched.Should().BeFalse();
        var ledger = fs.ReadAllText("/test/project/.xxx/logs/context-handoff/ledger.jsonl");
        ledger.Should().Contain("\"arm\":\"C\"");
        ledger.Should().Contain("\"mode\":\"shadow\"");
        ledger.Should().Contain("\"switchResult\":\"shadow_recorded\"");
        ledger.Should().Contain("\"checkpointFieldsComplete\":8");
        fs.FileExists("/test/project/.xxx/logs/context-handoff/handoff-test-session.md").Should().BeTrue();
    }

    [Fact]
    public async Task ShadowService_InvalidDocument_RecordsFailureAndFallsBack() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "1");
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("这是一段没有固定字段的普通摘要");
        var fs = CreateFileSystem();
        var options = TestOptions();
        await using var sut = new ContextHandoffService(CreateWriter(chat.Object, options), fs, options);

        var outcome = await sut.ExecuteAsync(CreateRequest());

        outcome.State.Should().Be(ContextHandoffState.Legacy);
        outcome.FallbackToLegacy.Should().BeTrue();
        outcome.FallbackReason.Should().Contain("incomplete_fields");
        var ledger = fs.ReadAllText("/test/project/.xxx/logs/context-handoff/ledger.jsonl");
        ledger.Should().Contain("\"switchResult\":\"shadow_failed\"");
    }

    [Fact]
    public async Task CheckpointWriter_WithProposal_AppendsGuidanceToPrompt() {
        string? capturedPrompt = null;
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string prompt, CancellationToken _) => capturedPrompt = prompt)
            .ReturnsAsync(ValidDocument);
        await using var sut = CreateWriter(chat.Object);
        var request = new ContextHandoffRequest {
            SessionId = SessionId.From("test-session"),
            TriggerTokens = 160_000,
            ContextWindowTokens = 200_000,
            Proposal = new CompactionProposal { Goal = "保留接口契约", Focus = ["认证"], Preserve = ["PIN-9"] },
        };

        var result = await sut.WriteAsync(request);

        result.Success.Should().BeTrue();
        capturedPrompt.Should().NotBeNull();
        capturedPrompt.Should().Contain("保留接口契约").And.Contain("认证").And.Contain("PIN-9");
    }

    private static EnvVarScope SetHandoffEnv(string enabled, string shadow, string history) {
        var flags = FeatureFlagCatalog.Default.Flags;
        return EnvVarScope.Set(flags["ContextHandoff"].Env, enabled)
            .Add(flags["ContextHandoffShadow"].Env, shadow)
            .Add(flags["ContextHandoffHistorySearch"].Env, history);
    }

    private static AutoCompactService CreateAutoCompact() => new(
        new MiddlewarePipeline<CompactContext>([]),
        new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance));

    private static ContextHandoffCheckpointWriter CreateWriter(IChatService chat, ContextHandoffOptions? options = null) => new(
        chat,
        new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance),
        options ?? TestOptions());

    private static ContextHandoffOptions TestOptions() => new() {
        TriggerPercent = 80,
        RecentMessagesToKeep = 6,
        CheckpointMaxTokens = 2000,
        WriteTimeoutMs = 60000,
    };

    private static ContextHandoffRequest CreateRequest() => new() {
        SessionId = SessionId.From("test-session"),
        TriggerTokens = 160_000,
        ContextWindowTokens = 200_000,
    };

    private static Testing.Common.Services.InMemoryFileSystem CreateFileSystem() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }
}

