// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Mcp.Tests;

/// <summary>MCP 提示词 — 分析类型分支仍由本地化 StringKey 驱动（多语言），此处只锁行为。</summary>
public class McpPromptTemplatesTests {
    [Fact]
    public void GetAnalysisPrompt_ReturnsLocalizedTextPerType() {
        var bugs = PromptTemplates.GetAnalysisPrompt(AnalysisType.Bugs);
        var security = PromptTemplates.GetAnalysisPrompt(AnalysisType.Security);

        bugs.Should().NotBeNullOrEmpty();
        security.Should().NotBeNullOrEmpty();
        bugs.Should().NotBe(security);
    }

    [Fact]
    public void GetAnalysisPrompt_UnknownTypeFallsBackToGeneral() {
        var general = PromptTemplates.GetAnalysisPrompt(AnalysisType.General);
        var unknown = PromptTemplates.GetAnalysisPrompt("no_such_type");

        unknown.Should().Be(general);
    }
}
