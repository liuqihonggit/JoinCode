namespace McpToolRegistry.Tests;

/// <summary>
/// MCP 工具巡检 / 语义检索词表契约测试 — 守内嵌资源可用、词表规模与 fail-closed 行为。
/// </summary>
public sealed class NonGuardYmlDataTests {
    [Fact]
    public void ToolPatrolData_LoadsEmbeddedWordLists() {
        var data = McpToolDispatch.ToolPatrolData.Default;

        Assert.Equal(6, data.GitSideEffectTools.Count);
        Assert.Single(data.NetworkSideEffectTools);
        Assert.Contains("enter_worktree", (IEnumerable<string>)data.GitSideEffectTools);
        Assert.Contains("mcp_connect", (IEnumerable<string>)data.NetworkSideEffectTools);
    }

    [Fact]
    public void SemanticSearchRerankerData_LoadsEmbeddedStopWords() {
        var data = McpToolDispatch.SemanticSearchRerankerData.Default;

        Assert.Equal(54, data.StopWords.Count);
        Assert.Contains("readonly", (IEnumerable<string>)data.StopWords);
        Assert.Contains("the", (IEnumerable<string>)data.StopWords);
    }

    [Fact]
    public void ToolPatrolData_DuplicateEntry_Throws() {
        const string yaml = """
            git_side_effect_tools:
              - "worktree_create"
              - "worktree_create"
            network_side_effect_tools:
              - "mcp_connect"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => McpToolDispatch.ToolPatrolData.Parse(yaml, "unit"));
        Assert.Contains("重复", ex.Message);
    }
}
