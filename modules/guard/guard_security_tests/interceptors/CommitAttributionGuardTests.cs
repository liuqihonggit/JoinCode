namespace Guard.Security.Tests;

/// <summary>
/// CommitAttributionGuard 单元测试 — 验证 AI 署名行识别与剥离，保留正常署名。
/// </summary>
public class CommitAttributionGuardTests {
    [Theory]
    [InlineData("feat: x\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>")]
    [InlineData("feat: x\n\nCo-authored-by: doubao <doubao@local>")]
    [InlineData("feat: x\n\nCo-Authored-By: OpenAI Codex <noreply@openai.com>")]
    [InlineData("feat: x\n\nCo-Authored-By: GitHub Copilot <copilot@github.com>")]
    [InlineData("feat: x\n\nClaude-Session: 2f0777d0aaca")]
    [InlineData("feat: x\n\nGenerated with Claude Code")]
    [InlineData("feat: x\n\nGenerated with [Claude Code](https://claude.com/claude-code)")]
    [InlineData("feat: x\n\n🤖 Generated with Claude Code")]
    public void ContainsAiAttribution_AttributionPresent_ReturnsTrue(string text) {
        CommitAttributionGuard.ContainsAiAttribution(text).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("feat: 添加新功能")]
    [InlineData("feat: x\n\nCo-Authored-By: Alice <alice@example.com>")]
    [InlineData("fix: generated with care 的手写校验")]
    public void ContainsAiAttribution_NormalOrHumanText_ReturnsFalse(string? text) {
        CommitAttributionGuard.ContainsAiAttribution(text).Should().BeFalse();
    }

    [Fact]
    public void StripAiAttributionLines_RemovesAttributionAndPreservesContent() {
        var text = "## 变更\n说明正文\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>\nGenerated with [Claude Code](https://claude.com/claude-code)\nClaude-Session: abc\n";
        var stripped = CommitAttributionGuard.StripAiAttributionLines(text);
        stripped.Should().Be("## 变更\n说明正文");
    }

    [Fact]
    public void StripAiAttributionLines_PreservesHumanCoAuthor() {
        var text = "feat: x\n\nCo-Authored-By: Alice <alice@example.com>";
        CommitAttributionGuard.StripAiAttributionLines(text).Should().Be(text);
    }

    [Fact]
    public void StripAiAttributionLines_OnlyAttribution_ReturnsEmpty() {
        CommitAttributionGuard.StripAiAttributionLines("Co-Authored-By: Claude <noreply@anthropic.com>").Should().BeEmpty();
    }

    [Fact]
    public void StripAiAttributionLines_InlineTitleSuffix_RemovesOnlySuffix() {
        CommitAttributionGuard.StripAiAttributionLines("feat: 正常标题 🤖 Generated with Claude Code")
            .Should().Be("feat: 正常标题");
    }

    [Fact]
    public void StripAiAttributionLines_Null_ReturnsNull() {
        CommitAttributionGuard.StripAiAttributionLines(null).Should().BeNull();
    }
}