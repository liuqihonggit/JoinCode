namespace Core.Context.Compact;

/// <summary>
/// CompactKeepFirstUser 开关关键点：关闭时切窗计划逐位沿用既有行为（首条用户消息随旧窗口归档）；
/// 开启后把压缩前最早一条合格用户文本消息置顶保留在新窗口；已在保留窗口内不重复；无用户消息不崩；
/// 空文本恒跳过；既往压缩摘要是否跳过由子开关 CompactKeepFirstUserSkipSummary 控制。
/// </summary>
[Collection("EnvFlags")]
public sealed class CompactKeepFirstUserTests {
    private const string KeepFirstUserFlag = "JCC_COMPACT_KEEP_FIRST_USER";
    private const string KeepFirstUserSkipSummaryFlag = "JCC_COMPACT_KEEP_FIRST_USER_SKIP_SUMMARY";

    private const string HandoffDocument = """
        ## 1. 当前目标
        验证首条用户消息保留。
        ## 2. 已完成项
        切窗计划已构造。
        ## 3. 关键决策与理由
        首条用户消息置顶保留。
        ## 4. 失败/否决方案
        否决重复插入。
        ## 5. 工作集（改动文件/命令/结果）
        文件 ContextHandoffWindowSwitcher.cs；命令 dotnet test；结果通过。
        ## 6. 风险与注意事项
        tool-call 组不能拆散。
        ## 7. 待验证项
        窗口预算影响。
        ## 8. 下一步
        放量实验。
        """;

    [Fact]
    public async Task BuildPlan_FlagOff_DropsFirstUserMessageLikeLegacy() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "0");
        await using var sut = CreateSwitcher(recentMessages: 2);

        var plan = sut.BuildPlan(BuildHistory(), HandoffDocument);

        plan.PreservedMessages.Should().HaveCount(4, "关闭时沿用既有尾部保留集，首条用户消息不保留");
        plan.PreservedMessages.Should().NotContain(static m => m.Content == "first original prompt");
        plan.ArchivedMessages.Should().Contain(static m => m.Content == "first original prompt");
    }

    [Fact]
    public async Task BuildPlan_FlagOn_KeepsFirstUserMessageOnceAtFront() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "1");
        await using var sut = CreateSwitcher(recentMessages: 2);

        var plan = sut.BuildPlan(BuildHistory(), HandoffDocument);

        var pinned = plan.PreservedMessages.Where(static m => m.Content == "first original prompt").ToList();
        pinned.Should().HaveCount(1, "首条用户消息只出现一次");
        plan.PreservedMessages[0].Role.Should().Be(MessageRole.User);
        plan.PreservedMessages[0].Content.Should().Be("first original prompt");
        plan.ArchivedMessages.Should().NotContain(static m => m.Content == "first original prompt");
        plan.PreservedMessages.Skip(1).Select(static m => m.Role).Should().Equal(
            new[] { MessageRole.Assistant, MessageRole.Tool, MessageRole.Tool, MessageRole.Assistant },
            "置顶消息不拆散既有 Assistant+Tool 组");
        plan.PostCompactTokens.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task BuildPlan_FlagOn_FirstUserAlreadyPreserved_DoesNotDuplicate() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "1");
        await using var sut = CreateSwitcher(recentMessages: 10);

        var plan = sut.BuildPlan(BuildHistory(), HandoffDocument);

        plan.PreservedMessages.Should().HaveCount(7, "最近保留集已覆盖全部对话，首条消息仍在原位");
        plan.PreservedMessages.Where(static m => m.Content == "first original prompt").Should().HaveCount(1);
        plan.ArchivedMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task BuildPlan_FlagOn_NoUserMessage_DoesNotThrow() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "1");
        await using var sut = CreateSwitcher(recentMessages: 2);
        var history = new List<ApiMessage> {
            new(MessageRole.System, "static system prefix"),
            new(MessageRole.Assistant, "a1"),
            new(MessageRole.Tool, "t1"),
            new(MessageRole.Assistant, "a2"),
        };

        var plan = sut.BuildPlan(history, HandoffDocument);

        plan.PreservedMessages.Should().HaveCount(3);
        plan.ArchivedMessages.Should().BeEmpty();
        plan.PostCompactTokens.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task BuildPlan_FlagOn_SkipsEmptyTextAndPriorCompactSummary() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "1");
        using var childEnv = EnvVarScope.Set(KeepFirstUserSkipSummaryFlag, "1");
        await using var sut = CreateSwitcher(recentMessages: 1);
        var summaryMetadata = new Dictionary<string, System.Text.Json.JsonElement> {
            ["isCompactSummary"] = System.Text.Json.JsonSerializer.SerializeToElement(true),
        };
        var history = new List<ApiMessage> {
            new(MessageRole.System, "static system prefix"),
            new(MessageRole.User, "   "),
            new(MessageRole.User, "[上下文交接文档]\n旧压缩摘要", summaryMetadata),
            new(MessageRole.Assistant, "a1"),
            new(MessageRole.User, "real first prompt"),
            new(MessageRole.Assistant, "a2"),
        };

        var plan = sut.BuildPlan(history, HandoffDocument);

        plan.PreservedMessages[0].Role.Should().Be(MessageRole.User);
        plan.PreservedMessages[0].Content.Should().Be("real first prompt");
        plan.PreservedMessages.Where(static m => m.Content == "real first prompt").Should().HaveCount(1);
        plan.ArchivedMessages.Should().Contain(static m => m.Content == "   ");
        plan.ArchivedMessages.Should().Contain(static m => m.Content != null && m.Content.Contains("旧压缩摘要", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BuildPlan_ParentOnChildOff_KeepsPriorCompactSummaryAsPinned() {
        using var env = EnvVarScope.Set(KeepFirstUserFlag, "1");
        using var childEnv = EnvVarScope.Set(KeepFirstUserSkipSummaryFlag, "0");
        await using var sut = CreateSwitcher(recentMessages: 1);
        var summaryMetadata = new Dictionary<string, System.Text.Json.JsonElement> {
            ["isCompactSummary"] = System.Text.Json.JsonSerializer.SerializeToElement(true),
        };
        var history = new List<ApiMessage> {
            new(MessageRole.System, "static system prefix"),
            new(MessageRole.User, "   "),
            new(MessageRole.User, "[上下文交接文档]\n旧压缩摘要", summaryMetadata),
            new(MessageRole.Assistant, "a1"),
            new(MessageRole.User, "real first prompt"),
            new(MessageRole.Assistant, "a2"),
        };

        var plan = sut.BuildPlan(history, HandoffDocument);

        plan.PreservedMessages[0].Role.Should().Be(MessageRole.User);
        plan.PreservedMessages[0].Content.Should().Contain("旧压缩摘要");
        IsCompactSummaryMessage(plan.PreservedMessages[0]).Should().BeTrue();
        plan.PreservedMessages
            .Where(static m => m.Content != null && m.Content.Contains("旧压缩摘要", StringComparison.Ordinal))
            .Should().HaveCount(1);
        plan.ArchivedMessages.Should().Contain(static m => m.Content == "real first prompt");
    }

    private static bool IsCompactSummaryMessage(ApiMessage message) =>
        message.Metadata.TryGetValue("isCompactSummary", out var summaryMarker)
        && summaryMarker.ValueKind == System.Text.Json.JsonValueKind.True;

    private static ContextHandoffWindowSwitcher CreateSwitcher(int recentMessages) => new(
        new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance),
        new ContextHandoffOptions {
            TriggerPercent = 80,
            RecentMessagesToKeep = recentMessages,
            CheckpointMaxTokens = 2000,
            WriteTimeoutMs = 60000,
        });

    private static List<ApiMessage> BuildHistory() {
        var toolCallMetadata = new Dictionary<string, System.Text.Json.JsonElement> {
            ["toolCalls"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] {
                new { Id = "call-1", Name = "grep", Arguments = "{}" },
            }),
        };
        return [
            new ApiMessage(MessageRole.System, "static system prefix"),
            new ApiMessage(MessageRole.User, "first original prompt"),
            new ApiMessage(MessageRole.Assistant, "a1"),
            new ApiMessage(MessageRole.User, "second user prompt"),
            new ApiMessage(MessageRole.Assistant, "call grep", toolCallMetadata),
            new ApiMessage(MessageRole.Tool, "t1"),
            new ApiMessage(MessageRole.Tool, "t2"),
            new ApiMessage(MessageRole.Assistant, "a3"),
        ];
    }
}
