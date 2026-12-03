namespace JoinCode.CodeIndex.Tests;

/// <summary>
/// 查询分类关键词契约测试 — 守内嵌资源可用、词表规模与 fail-closed 行为。
/// </summary>
public sealed class QueryClassifierDataTests {
    [Fact]
    public void Default_LoadsEmbeddedKeywords() {
        var data = JoinCode.CodeIndex.Query.QueryClassifierData.Default;

        Assert.Equal(11, data.SymbolKeywords.Count);
        Assert.Equal(11, data.SemanticKeywords.Count);
        Assert.Contains("find references", (IEnumerable<string>)data.SymbolKeywords);
        Assert.Contains("find similar", (IEnumerable<string>)data.SemanticKeywords);
    }

    [Fact]
    public void Parse_EmptyList_Throws() {
        const string yaml = """
            symbol_keywords: []
            semantic_keywords:
              - "find similar"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => JoinCode.CodeIndex.Query.QueryClassifierData.Parse(yaml, "unit"));
        Assert.Contains("symbol_keywords", ex.Message);
    }
}
