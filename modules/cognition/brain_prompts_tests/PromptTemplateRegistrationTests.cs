namespace Core.Tests.Prompts;

/// <summary>
/// 提示词目录 — yml 是唯一来源；C# 侧不再维护同名元数据与生成注册表。
/// </summary>
public class PromptCatalogTests {
    [Fact]
    public void GetContent_ReturnsPromptSuggestionTemplate() {
        var content = PromptResourceLoader.Default.GetContent("prompt_suggestion");

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("建议模式");
    }

    [Fact]
    public void GetContent_BlockOnlyTemplateHasEmptyContent() {
        // compact 的正文全部在 blocks 里，由压缩器按块组装
        PromptResourceLoader.Default.GetContent("compact").Should().BeEmpty();
    }

    [Fact]
    public void GetContent_UnknownTemplate_Throws() {
        var act = () => PromptResourceLoader.Default.GetContent("nonexistent");

        act.Should().Throw<InvalidOperationException>().WithMessage("*PROMPT-MISSING*");
    }

    [Fact]
    public void Catalog_ExposesMetadataFromYml() {
        var resource = PromptResourceLoader.Default.GetRequired("baseline_survey");

        resource.Category.Should().Be("system");
        resource.Parameters.Should().Contain("domain");
        resource.Description.Should().NotBeEmpty();
    }
}
