namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 关键词提取回归 — P3：常见仓库文件名（README.md 等）不得作为检索关键词，
/// 否则任意「读取 README」类任务都会被 docs 探针判成「已有实现」并误走 S3 追问。
/// </summary>
public sealed class DToTKeywordsTests {
    [Fact]
    public void Extract_FiltersGenericRepositoryFileNames() {
        var keywords = DToTKeywordExtractor.Extract(
            "请读取 README.md 前 5 行并告诉我第一行，任务代号 Qw7Xz9",
            DToTKeywordCatalog.Default);

        keywords.Should().NotContain("README.md", "README.md 是通用仓库文件名，不构成实现证据");
        keywords.Should().Contain("Qw7Xz9", "任务专属标识符仍应保留");
    }

    [Fact]
    public void Extract_FiltersGenericFileNamesCaseInsensitively() {
        var keywords = DToTKeywordExtractor.Extract("修改 readme.md 的标题", DToTKeywordCatalog.Default);

        keywords.Should().NotContain("readme.md");
    }

    [Fact]
    public void Extract_KeepsDomainSpecificIdentifiers() {
        var keywords = DToTKeywordExtractor.Extract("实现 D-ToT 确定性前置检查状态机", DToTKeywordCatalog.Default);

        keywords.Should().Contain("D-ToT", "领域标识符必须保留，否则真实任务的既有实现检索会漏判");
    }
}