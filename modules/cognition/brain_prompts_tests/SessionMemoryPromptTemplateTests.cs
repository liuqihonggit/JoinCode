namespace Core.Tests.Prompts;

[Trait("Category", "Unit")]
public class SessionMemoryPromptTemplateTests {
    [Fact]
    public void DefaultTemplate_LearningsSection_ContainsVerifiedDeadEndsGuidance() {
        var template = SessionMemoryPromptTemplate.DefaultSessionMemoryTemplate;

        template.Should().Contain("已验证过且不建议继续");
    }

    [Fact]
    public void DefaultTemplate_LearningsSection_ContainsMisjudgmentGuidance() {
        var template = SessionMemoryPromptTemplate.DefaultSessionMemoryTemplate;

        template.Should().Contain("容易误判");
    }

    [Fact]
    public void DefaultUpdatePrompt_ForbidsUserTone() {
        var prompt = SessionMemoryPromptTemplate.GetDefaultUpdatePrompt("/tmp/notes.md", "# 会话标题\n");

        prompt.Should().Contain("不记录用户的语气、情绪、态度或说话方式");
    }
}