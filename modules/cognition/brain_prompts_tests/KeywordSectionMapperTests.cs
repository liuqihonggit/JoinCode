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
        content.Should().Contain("AB实验→AB二值开关→真机开验收→真机关验收→提供消融证据不做消融");
        content.Should().Contain("多级开关 → 总开关 + 子开关/档位");
        content.Should().Contain("涉及界面→截图验收");
    }

    [Fact]
    public void GetSectionContent_AcquisitionLoop_ReturnsLoopHint() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.AcquisitionLoop);

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("获取循环");
        content.Should().Contain("ReAct");
        content.Should().Contain("不是固定步骤清单");
        content.Should().Contain("自己泛化");
        content.Should().Contain("多视图建模出图");
        content.Should().Contain("网格化测量");
    }

    [Fact]
    public void GetSectionContent_IntentGoalWish_ReturnsDisciplineHint() {
        var content = KeywordSectionMapper.GetSectionContentForKeywordType(UserPromptKeywordType.IntentGoalWish);

        content.Should().NotBeNullOrEmpty();
        content.Should().Contain("意图识别 →");
        content.Should().Contain("减少留痕 →");
    }
}