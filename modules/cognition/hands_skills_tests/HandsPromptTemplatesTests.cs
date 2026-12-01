namespace Core.Tests.Prompts;

/// <summary>代码技能提示词 — 正文来自 yml 提示词目录，按名直接取用。</summary>
public class HandsPromptTemplatesTests {
    [Fact]
    public void GetContent_ReturnsCodeGenerationTemplate() {
        var content = PromptResourceLoader.Default.GetContent("code_generation");

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetContent_ReturnsCodeAnalysisTemplate() {
        var content = PromptResourceLoader.Default.GetContent("code_analysis");

        content.Should().NotBeNullOrEmpty();
    }
}
