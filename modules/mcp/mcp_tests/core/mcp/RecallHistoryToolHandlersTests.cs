namespace Mcp.Tests;

public sealed class RecallHistoryToolHandlersTests {
    private const string ArchiveJson = """{"foldId":"fold-1","summary":"handoff","messages":[{"role":"user","content":"run build failed with XX001"},{"role":"assistant","content":"retry build"}]}""";

    [Fact]
    public async Task RecallHistory_FormalHandoffMode_SearchesArchiveContentAndCitesSource() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = JoinCode.Abstractions.Utils.EnvVarScope
            .Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "0")
            .Add(flags["ContextHandoffHistorySearch"].Env, "1");
        var archive = new Mock<JoinCode.Abstractions.LLM.Chat.IContextArchiveService>();
        archive.Setup(a => a.ListArchivesAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new JoinCode.Abstractions.LLM.Chat.ContextArchiveEntry {
                    FoldId = FoldId.From("fold-1"), SummaryPreview = "handoff", Timestamp = DateTimeOffset.UtcNow, MessageCount = 2,
                },
            ]);
        archive.Setup(a => a.ReadArchiveAsync(It.IsAny<SessionId>(), FoldId.From("fold-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ArchiveJson);
        var handler = new McpToolDispatch.RecallHistoryToolHandlers(archive.Object);

        var result = await handler.RecallHistoryAsync(query: "XX001", fold_id: null, limit: 5);

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("[fold-1]");
        text.Should().Contain("run build failed with XX001");
        text.Should().NotContain("retry build");
    }

    [Fact]
    public async Task RecallHistory_ShadowMode_IsRejected() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = JoinCode.Abstractions.Utils.EnvVarScope
            .Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "1");
        var archive = new Mock<JoinCode.Abstractions.LLM.Chat.IContextArchiveService>();
        var handler = new McpToolDispatch.RecallHistoryToolHandlers(archive.Object);

        var result = await handler.RecallHistoryAsync(query: "x", fold_id: null, limit: 5);

        result.IsError.Should().BeTrue();
        result.GetFirstText().Should().Contain("only available in ContextHandoff formal mode");
    }

    [Fact]
    public async Task RecallHistory_EmptyArguments_ReturnsError() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = JoinCode.Abstractions.Utils.EnvVarScope
            .Set(flags["ContextHandoff"].Env, "1")
            .Add(flags["ContextHandoffShadow"].Env, "0")
            .Add(flags["ContextHandoffHistorySearch"].Env, "1");
        var archive = new Mock<JoinCode.Abstractions.LLM.Chat.IContextArchiveService>();
        var handler = new McpToolDispatch.RecallHistoryToolHandlers(archive.Object);

        var result = await handler.RecallHistoryAsync(query: null, fold_id: null, limit: 5);

        result.IsError.Should().BeTrue();
        result.GetFirstText().Should().Contain("Either query or fold_id is required");
    }
}
