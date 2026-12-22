namespace Core.Tests.Prompts;

public class KeywordSectionMapperTests {
    [Fact]
    public void GetSectionContent_StructuredTaskWorkflow_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.StructuredTaskWorkflow);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_PerformanceAudit_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.PerformanceAudit);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_ReplacementMethodology_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.ReplacementMethodology);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_DeadlockAudit_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.DeadlockAudit);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_Consolidation_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.Consolidation);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_CompetitiveEdge_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.CompetitiveEdge);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_None_ReturnsNull() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.None);

        content.Should().BeNull();
    }

    [Fact]
    public void GetSectionContent_Negative_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.Negative);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_KeepGoing_ReturnsContent() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.KeepGoing);

        content.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GetSectionContent_GovernancePortability_ReturnsArrowHint() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.GovernancePortability);

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("探测（只读）→");
    }

    [Fact]
    public void GetSectionContent_BinarySwitchAcceptance_ReturnsBinaryEvidenceHint() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.BinarySwitchAcceptance);

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("关 →");
        content.Should().Contain("开 →");
    }

    [Fact]
    public void GetSectionContent_IntentGoalWish_ReturnsDisciplineHint() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.IntentGoalWish);

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("意图识别 →");
        content.Should().Contain("减少留痕 →");
    }
}