namespace Core.Tests.Prompts;

/// <summary>
/// 目标驱动提示词契约 — 锁住「先问目标、无目标不执行、推断要确认、模糊要讲利弊」四条硬规则。
/// <para>这些不是文案偏好：少一条，模型就会在目标未确认时开始改文件，
/// 或者把「推断」当成用户已经点头的目标。</para>
/// </summary>
public sealed class GoalDrivenSectionTests {
    [Fact]
    public void GetContent_RequiresAskingGoalBeforeAnyWork() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("这次的目标是什么？");
        content.Should().Contain("没有明确目标就不要执行任何任务");
    }

    [Fact]
    public void GetContent_TreatsInferredNeedsAsCandidatesOnly() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("逐条列出并让用户确认");
        content.Should().Contain("未确认的推断不得当成目标");
    }

    [Fact]
    public void GetContent_ForcesProsAndConsForVagueGoals() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("好处与代价");
        content.Should().Contain("2~3 个可判定的具体解释");
    }

    [Fact]
    public void GetContent_WiresGoalToolsAndModelSwitchReconfirmation() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("goal_get");
        content.Should().Contain("goal_update");
        content.Should().NotContain("goal_graph_define");
        content.Should().Contain("切换模型");
        content.Should().Contain("重新确认方向");
    }

    [Fact]
    public void GetContent_AllowsAutonomyWhenGoalExplicit_AndListsConsultConditions() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("用户已经明确说出要做什么时，直接按该目标执行");
        content.Should().Contain("只有以下情况必须先协商再动手");
        content.Should().NotContain("每次开始工作前，先反问用户");
    }

    [Fact]
    public void GetContent_StopsOnGoalDriftOrUnauthorizedHarmfulActions() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("偏离已确认目标");
        content.Should().Contain("立即停手");
        content.Should().Contain("攻击性/破坏性/高风险操作");
    }

    [Fact]
    public void GetContent_RoutesSingleAndSwarmGoals_AndExcludesPureQa() {
        var content = GoalDrivenSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("/goal <目标>");
        content.Should().NotContain("/goal_swarm");
        content.Should().Contain("swarm_spawn");
        content.Should().Contain("纯问答");
        content.Should().Contain("不得擅自改路由");
    }
}
