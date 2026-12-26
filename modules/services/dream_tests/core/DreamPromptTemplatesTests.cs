namespace Dream.Tests;

/// <summary>记忆整合提示词 — 正文与元数据都来自 yml 提示词目录。</summary>
public class DreamPromptTemplatesTests {
    [Fact]
    public void GetContent_ReturnsRawYmlContentForParameterizedTemplate() {
        var resource = JoinCode.Abstractions.Utils.PromptResourceLoader.Default.GetRequired("dream_consolidation");

        resource.Category.Should().Be("dream");
        resource.Content.Should().Contain("{{memory_root}}");
    }

    [Fact]
    public void ConsolidationPrompts_ForbidUserTone() {
        var loader = JoinCode.Abstractions.Utils.PromptResourceLoader.Default;

        loader.GetBlock("dream_consolidation", "meta_memory_system").Should().Contain("用户的语气/情绪/态度/说话方式");
        loader.GetBlock("dream_consolidation", "meta_topic_system").Should().Contain("用户的语气/情绪/态度/说话方式");
    }
}
