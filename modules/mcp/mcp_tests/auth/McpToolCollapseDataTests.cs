namespace Mcp.Tests.Auth;

/// <summary>
/// MCP 工具折叠分类词表契约测试 — 守 yml 内嵌资源可用、词表规模与 fail-closed 行为。
/// </summary>
public sealed class McpToolCollapseDataTests {
    [Fact]
    public void Default_LoadsEmbeddedWordLists() {
        var data = McpClient.Auth.McpToolCollapseData.Default;

        Assert.Equal(28, data.SearchTools.Count);
        Assert.Equal(64, data.ReadTools.Count);
        Assert.Contains("web_search", (IEnumerable<string>)data.SearchTools);
        Assert.Contains("list_repos", (IEnumerable<string>)data.ReadTools);
    }

    [Fact]
    public void Parse_DuplicateEntry_Throws() {
        const string yaml = """
            search_tools:
              - "search"
              - "SEARCH"
            read_tools:
              - "get"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => McpClient.Auth.McpToolCollapseData.Parse(yaml, "unit"));
        Assert.Contains("重复", ex.Message);
    }

    [Fact]
    public void Parse_MissingList_Throws() {
        const string yaml = """
            search_tools:
              - "search"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => McpClient.Auth.McpToolCollapseData.Parse(yaml, "unit"));
        Assert.Contains("read_tools", ex.Message);
    }
}
