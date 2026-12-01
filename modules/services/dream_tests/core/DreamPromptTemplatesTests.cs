// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Dream.Tests;

/// <summary>记忆整合提示词 — 正文与元数据都来自 yml 提示词目录。</summary>
public class DreamPromptTemplatesTests {
    [Fact]
    public void GetContent_ReturnsRawYmlContentForParameterizedTemplate() {
        var resource = JoinCode.Abstractions.Utils.PromptResourceLoader.Default.GetRequired("dream_consolidation");

        resource.Category.Should().Be("dream");
        resource.Content.Should().Contain("{{memory_root}}");
    }
}
