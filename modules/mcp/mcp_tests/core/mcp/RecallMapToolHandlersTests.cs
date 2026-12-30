namespace Mcp.Tests;

/// <summary>
/// DSG084 recall_map 关键点：默认不可见（开关门控）、根/子节点下钻、按 id 读原文片段、关键词检索与 token 上限。
/// </summary>
public sealed class RecallMapToolHandlersTests {
    [Fact]
    public async Task RecallMap_DisabledFlag_IsRejected() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "0");
        var store = new Mock<JoinCode.Abstractions.LLM.Chat.IContextMapIndexStore>();
        var handler = new McpToolDispatch.RecallMapToolHandlers(store.Object);

        var result = await handler.RecallMapAsync();

        result.IsError.Should().BeTrue();
        result.GetFirstText().Should().Contain("disabled");
    }

    [Fact]
    public async Task RecallMap_MapIdDownsThenReadsOriginalFragments() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1");
        var store = new Mock<JoinCode.Abstractions.LLM.Chat.IContextMapIndexStore>();
        store.Setup(s => s.GetNodeAsync(It.IsAny<SessionId>(), ContextNodeId.From("map-root-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JoinCode.Abstractions.LLM.Chat.ContextMapNode {
                NodeId = ContextNodeId.From("map-root-1"), Kind = "root", ChildIds = [ContextNodeId.From("map-00-abc")],
                Summary = new JoinCode.Abstractions.LLM.Chat.ContextMapSummary { Brief = "顶层交接文档" },
            });
        store.Setup(s => s.GetNodeAsync(It.IsAny<SessionId>(), ContextNodeId.From("map-00-abc"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JoinCode.Abstractions.LLM.Chat.ContextMapNode {
                NodeId = ContextNodeId.From("map-00-abc"), Kind = "map",
                Messages = [new JoinCode.Abstractions.LLM.Chat.ContextMapMessageRecord { Role = "user", Content = "第一轮口令 ALPHA-7f3a" }],
            });
        var handler = new McpToolDispatch.RecallMapToolHandlers(store.Object);

        var down = await handler.RecallMapAsync(map_id: "map[map-root-1]");
        var read = await handler.RecallMapAsync(map_id: "map-00-abc", read: true);

        down.IsError.Should().BeFalse();
        down.GetFirstText().Should().Contain("map-00-abc");
        down.GetFirstText().Should().Contain("顶层交接文档");
        read.IsError.Should().BeFalse();
        read.GetFirstText().Should().Contain("ALPHA-7f3a");
    }

    [Fact]
    public async Task RecallMap_Query_SearchesMapSummariesAndMessages() {
        var flags = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1");
        var store = new Mock<JoinCode.Abstractions.LLM.Chat.IContextMapIndexStore>();
        store.Setup(s => s.SearchAsync(It.IsAny<SessionId>(), "XX001", 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new JoinCode.Abstractions.LLM.Chat.ContextMapNodeEntry { NodeId = ContextNodeId.From("map-01-def"), RangeStart = 2, RangeEnd = 3, SummaryPreview = "错误 XX001" }]);
        var handler = new McpToolDispatch.RecallMapToolHandlers(store.Object);

        var result = await handler.RecallMapAsync(query: "XX001");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("[map-01-def]");
    }

    [Fact]
    public async Task RecallMap_TruncatesToConfiguredTokenCap() {
        var catalog = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default;
        var flags = catalog.Flags;
        var parameters = catalog.Parameters;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1")
            .Add(parameters["ContextMapRetrieval.MaxTokens"].Env, "10");
        var store = new Mock<JoinCode.Abstractions.LLM.Chat.IContextMapIndexStore>();
        store.Setup(s => s.GetNodeAsync(It.IsAny<SessionId>(), ContextNodeId.From("map-root-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JoinCode.Abstractions.LLM.Chat.ContextMapNode {
                NodeId = ContextNodeId.From("map-root-1"),
                Summary = new JoinCode.Abstractions.LLM.Chat.ContextMapSummary { Brief = new string('长', 200) },
            });
        var handler = new McpToolDispatch.RecallMapToolHandlers(store.Object);

        var result = await handler.RecallMapAsync(map_id: "map-root-1");

        var text = result.GetFirstText() ?? string.Empty;
        text.Should().Contain("recall_map 已按 token 上限截断");
        text.Length.Should().BeLessThan(200);
    }
}
