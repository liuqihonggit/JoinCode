namespace Core.Tests.Prompts;

public class UserPromptKeywordAnalyzerTests {
    [Fact]
    public void AnalyzeInput_GCPressure_ReturnsPerformanceAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("检查一下GC压力问题");

        result.Type.Should().Be(UserPromptKeywordType.PerformanceAudit);
        result.MatchedKeyword.Should().Be("GC压力");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_SpanOptimization_ReturnsPerformanceAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("用Span优化这段代码");

        result.Type.Should().Be(UserPromptKeywordType.PerformanceAudit);
        result.MatchedKeyword.Should().Be("Span");
    }

    [Fact]
    public void AnalyzeInput_AsParallel_ReturnsPerformanceAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("这里可以用AsParallel吗");

        result.Type.Should().Be(UserPromptKeywordType.PerformanceAudit);
        result.MatchedKeyword.Should().Be("AsParallel");
    }

    [Fact]
    public void AnalyzeInput_TaskWhenAll_ReturnsPerformanceAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("改用Task.WhenAll并行");

        result.Type.Should().Be(UserPromptKeywordType.PerformanceAudit);
        result.MatchedKeyword.Should().Be("Task.WhenAll");
    }

    [Fact]
    public void AnalyzeInput_Deadlock_ReturnsDeadlockAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("这里可能有死锁问题");

        result.Type.Should().Be(UserPromptKeywordType.DeadlockAudit);
        result.MatchedKeyword.Should().Be("死锁");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Hung_ReturnsDeadlockAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("程序卡死了");

        result.Type.Should().Be(UserPromptKeywordType.DeadlockAudit);
        result.MatchedKeyword.Should().Be("卡死");
    }

    [Fact]
    public void AnalyzeInput_RaceCondition_ReturnsDeadlockAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("这是竞态条件吗");

        result.Type.Should().Be(UserPromptKeywordType.DeadlockAudit);
        result.MatchedKeyword.Should().Be("竞态条件");
    }

    [Fact]
    public void AnalyzeInput_Elite_ReturnsCompetitiveEdge() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("elite mode");

        result.Type.Should().Be(UserPromptKeywordType.CompetitiveEdge);
        result.MatchedKeyword.Should().Be("elite");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Codex_ReturnsCompetitiveEdge() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("codex benchmark");

        result.Type.Should().Be(UserPromptKeywordType.CompetitiveEdge);
        result.MatchedKeyword.Should().Be("codex");
    }

    [Fact]
    public void AnalyzeInput_Serious_ReturnsCompetitiveEdge() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("严肃点做这个");

        result.Type.Should().Be(UserPromptKeywordType.CompetitiveEdge);
        result.MatchedKeyword.Should().Be("严肃");
    }

    [Fact]
    public void AnalyzeInput_GovernancePortability_ReturnsGovernancePortability() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("把这些规范治理移植到别人的项目");

        result.Type.Should().Be(UserPromptKeywordType.GovernancePortability);
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_SwitchBinary_ReturnsBinarySwitchAcceptance() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("做开关二值验证");

        result.Type.Should().Be(UserPromptKeywordType.BinarySwitchAcceptance);
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_DesktopUiWorkflow_ReturnsDesktopUiWorkflow() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("桌面客户端的布局对齐和圆角微调");

        result.Type.Should().Be(UserPromptKeywordType.DesktopUiWorkflow);
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_DesktopUiWorkflowEnglish_ReturnsDesktopUiWorkflow() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("fix border-radius with visual regression");

        result.Type.Should().Be(UserPromptKeywordType.DesktopUiWorkflow);
        result.MatchedKeyword.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void AnalyzeInput_DesktopUiWorkflowColorContrast_ReturnsDesktopUiWorkflow() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("检查这个界面的颜色对比度是否达到 WCAG AA");

        result.Type.Should().Be(UserPromptKeywordType.DesktopUiWorkflow);
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_DesktopUiWorkflowHasPriorityOverStructuredTask() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("调整这个桌面客户端界面的布局间距");

        result.Type.Should().Be(UserPromptKeywordType.DesktopUiWorkflow);
    }

    [Fact]
    public void AnalyzeInput_AcquisitionLoopKeyword_ReturnsAcquisitionLoop() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("记住获取循环，按测量结果修改");

        result.Type.Should().Be(UserPromptKeywordType.AcquisitionLoop);
        result.MatchedKeyword.Should().Be("获取循环");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_ReactKeyword_ReturnsAcquisitionLoop() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("像 ReAct 一样循环获取反馈");

        result.Type.Should().Be(UserPromptKeywordType.AcquisitionLoop);
        result.MatchedKeyword.Should().Be("ReAct");
    }

    [Fact]
    public void AnalyzeInput_MultiViewModeling_ReturnsAcquisitionLoop() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("用多视图建模出图，比例要一致");

        result.Type.Should().Be(UserPromptKeywordType.AcquisitionLoop);
        result.MatchedKeyword.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void AnalyzeInput_DesktopUiWorkflowHasPriorityOverAcquisitionLoop() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("调整桌面客户端界面布局并参考多视图建模");

        result.Type.Should().Be(UserPromptKeywordType.DesktopUiWorkflow);
    }

    [Fact]
    public void AnalyzeInput_IntentGoal_ReturnsIntentGoalWish() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("识别意图再定目标");

        result.Type.Should().Be(UserPromptKeywordType.IntentGoalWish);
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Replace_ReturnsReplacementMethodology() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("替换所有的旧方法名");

        result.Type.Should().Be(UserPromptKeywordType.ReplacementMethodology);
        result.MatchedKeyword.Should().Be("替换");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_BatchReplace_ReturnsReplacementMethodology() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("批量替换命名空间");

        result.Type.Should().Be(UserPromptKeywordType.ReplacementMethodology);
        result.MatchedKeyword.Should().Be("批量替换");
    }

    [Fact]
    public void AnalyzeInput_Consolidate_ReturnsConsolidation() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("归纳整理这些代码");

        result.Type.Should().Be(UserPromptKeywordType.Consolidation);
        result.MatchedKeyword.Should().Be("归纳");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Modify_ReturnsStructuredTaskWorkflow() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("帮我修改这个函数");

        result.Type.Should().Be(UserPromptKeywordType.StructuredTaskWorkflow);
        result.MatchedKeyword.Should().Be("修改");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Refactor_ReturnsStructuredTaskWorkflow() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("重构这段代码");

        result.Type.Should().Be(UserPromptKeywordType.StructuredTaskWorkflow);
        result.MatchedKeyword.Should().Be("重构");
    }

    [Fact]
    public void AnalyzeInput_FuckingBroken_ReturnsNegative() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("this is fucking broken");

        result.Type.Should().Be(UserPromptKeywordType.Negative);
        result.MatchedKeyword.Should().NotBeNullOrEmpty();
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_Continue_ReturnsKeepGoing() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("continue");

        result.Type.Should().Be(UserPromptKeywordType.KeepGoing);
        result.MatchedKeyword.Should().Be("continue");
        result.HasPromptInjection.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeInput_NoMatch_ReturnsNone() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("今天天气怎么样");

        result.Type.Should().Be(UserPromptKeywordType.None);
        result.HasPromptInjection.Should().BeFalse();
    }

    [Fact]
    public void AnalyzeInput_Hello_ReturnsNone() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("你好");

        result.Type.Should().Be(UserPromptKeywordType.None);
        result.HasPromptInjection.Should().BeFalse();
    }

    [Fact]
    public void AnalyzeInput_Empty_ReturnsNone() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("");

        result.Type.Should().Be(UserPromptKeywordType.None);
    }

    [Fact]
    public void AnalyzeInput_Null_ReturnsNone() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput(null!);

        result.Type.Should().Be(UserPromptKeywordType.None);
    }

    [Fact]
    public void AnalyzeInput_Whitespace_ReturnsNone() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("   ");

        result.Type.Should().Be(UserPromptKeywordType.None);
    }

    [Fact]
    public void AnalyzeInput_CompetitiveEdgeHasPriorityOverPerformanceAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("认真做性能优化");

        result.Type.Should().Be(UserPromptKeywordType.CompetitiveEdge);
    }

    [Fact]
    public void AnalyzeInput_PerformanceAuditHasPriorityOverDeadlockAudit() {
        var result = UserPromptKeywordAnalyzer.AnalyzeInput("GC压力导致死锁");

        result.Type.Should().Be(UserPromptKeywordType.PerformanceAudit);
    }

    [Fact]
    public void MatchesCompetitiveEdgeKeyword_Elite_ReturnsTrue() {
        UserPromptKeywordAnalyzer.MatchesCompetitiveEdgeKeyword("elite mode").Should().BeTrue();
    }

    [Fact]
    public void MatchesCompetitiveEdgeKeyword_HelloWorld_ReturnsFalse() {
        UserPromptKeywordAnalyzer.MatchesCompetitiveEdgeKeyword("hello world").Should().BeFalse();
    }
}