// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Clock.Tests;

/// <summary>目标续行提示词 — 正文与元数据都来自 yml 提示词目录。</summary>
public class ClockPromptTemplatesTests {
    [Fact]
    public void GetContent_ReturnsRawYmlContentForParameterizedTemplate() {
        var resource = JoinCode.Abstractions.Utils.PromptResourceLoader.Default.GetRequired("continuation");

        resource.Category.Should().Be("goal");
        resource.Content.Should().Contain("{{objective}}");
    }
}
