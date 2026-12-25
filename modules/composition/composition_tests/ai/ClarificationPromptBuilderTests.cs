namespace JoinCode.Composition.Tests.Ai;

/// <summary>
/// 共享澄清模块（TASK368）契约测试 — 公共段要求（第一轮只澄清 / 兜底检索 / 实现路径图 /
/// 验收位置 + 「你怎么测」/ 确认后才完成）、Ask 与 GoalSpec 两模板、开关回退。
/// <para>开关用环境变量临时切换，测试类归入 command-output 集合与 /ask、/goal 命令测试串行，避免并发读到关态。</para>
/// </summary>
[Collection("command-output")]
public sealed class ClarificationPromptBuilderTests {
    private const string UnifiedEnv = "JCC_UNIFIED_CLARIFICATION";
    private const string DiagramEnv = "JCC_CLARIFICATION_PATH_DIAGRAM";

    /// <summary>临时切换开关环境变量执行并还原 — 读取方是 FeatureFlagCatalog（每次实时读 env）。</summary>
    private static string WithFlags(string? unified, string? diagram, Func<string> build) {
        var previousUnified = Environment.GetEnvironmentVariable(UnifiedEnv);
        var previousDiagram = Environment.GetEnvironmentVariable(DiagramEnv);
        try {
            Environment.SetEnvironmentVariable(UnifiedEnv, unified);
            Environment.SetEnvironmentVariable(DiagramEnv, diagram);
            return build();
        } finally {
            Environment.SetEnvironmentVariable(UnifiedEnv, previousUnified);
            Environment.SetEnvironmentVariable(DiagramEnv, previousDiagram);
        }
    }

    [Fact]
    public void Build_Ask_Default_Contains_CommonClarificationContract() {
        var prompt = WithFlags(null, null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask));

        prompt.Should().Contain("【需求澄清模式】");
        prompt.Should().Contain("【澄清规则】");
        prompt.Should().Contain("【实现路径图】", "公共段必须包含实现路径图要求");
        prompt.Should().Contain("Mermaid");
        prompt.Should().Contain("验收位置", "每张图必须标验收位置");
        prompt.Should().Contain("中间验收", "验收点允许在阶段之间做中间验收");
        prompt.Should().Contain("[[✅ 验收点 N：…]]", "验收点用双框节点标在流程里");
        prompt.Should().Contain("你怎么测", "每张图必须配「你怎么测」表");
        prompt.Should().Contain("原样可敲的命令", "测法必须是用户能照做的命令 / 按钮 / 连续动作");
        prompt.Should().Contain("写不出测法就不算交付");
        prompt.Should().Contain("GitHub", "用户答不上来时的兜底检索");
        prompt.Should().Contain("第一轮只澄清");
        prompt.Should().Contain("实现路径-<任务名>.md", "项目无文档约定时的默认图文件名");
        prompt.Should().Contain(ClarificationContract.DoneMarker, "完成标记是澄清完成的协议出口");
        prompt.Should().Contain("未确认前不要输出");
    }

    [Fact]
    public void Build_Ask_Default_Keeps_LegacyKeyPhrases() {
        var prompt = WithFlags(null, null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask));

        prompt.Should().Contain("选择题");
        prompt.Should().Contain("鱼骨图");
        prompt.Should().Contain("产品经理");
        prompt.Should().Contain("ask_user_question");
        prompt.Should().Contain("新手");
        prompt.Should().Contain("重述");
        prompt.Should().Contain("试图解决的问题");
    }

    [Fact]
    public void Build_GoalSpec_Default_Contains_SixFields_And_SharedContract() {
        var prompt = WithFlags(null, null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.GoalSpec, "让登录页首屏快一点"));

        prompt.Should().Contain("目标 (Outcome)");
        prompt.Should().Contain("验证方式 (Verification)");
        prompt.Should().Contain("硬性约束 (Constraints)");
        prompt.Should().Contain("工作边界 (Boundaries)");
        prompt.Should().Contain("迭代与记录 (IterationLog)");
        prompt.Should().Contain("失败熔断 (FailureCircuit)");
        prompt.Should().Contain("\"outcome\"");
        prompt.Should().Contain("\"verification\"");
        prompt.Should().Contain("\"constraints\"");
        prompt.Should().Contain("\"boundaries\"");
        prompt.Should().Contain("\"iterationLog\"");
        prompt.Should().Contain("\"failureCircuit\"");
        prompt.Should().Contain("让登录页首屏快一点");
        prompt.Should().Contain("用户初始目标提示");
        prompt.Should().Contain("【实现路径图】", "GoalSpec 模板同样要求实现路径图");
        prompt.Should().Contain("你怎么测");
        prompt.Should().Contain("中间验收");
        prompt.Should().Contain("用户确认后，输出 JSON", "确认路径图后才输出 GoalSpec JSON");
    }

    [Fact]
    public void Build_UnifiedOff_Ask_FallsBack_To_LegacyPrompt() {
        var prompt = WithFlags("0", null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask));

        prompt.Should().Be(AskClarifyPrompts.LegacySystemPrompt, "总开关关闭必须原样回退旧提示词");
        prompt.Should().NotContain("【实现路径图】");
    }

    [Fact]
    public void Build_UnifiedOff_GoalSpec_FallsBack_To_LegacyPrompt() {
        var prompt = WithFlags("0", null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.GoalSpec, "降延迟"));

        prompt.Should().Be(GoalSpecPromptBuilder.BuildLegacy("降延迟"), "总开关关闭必须原样回退旧 GoalSpec 提示词");
        prompt.Should().NotContain("【实现路径图】");
    }

    [Fact]
    public void Build_PathDiagramOff_Ask_Keeps_UnifiedClarify_Without_Diagram() {
        var prompt = WithFlags("1", "0", () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask));

        prompt.Should().Contain("【需求澄清模式】");
        prompt.Should().Contain("【澄清规则】");
        prompt.Should().NotContain("【实现路径图】", "子开关关闭只去掉实现路径图");
        prompt.Should().NotContain("[[✅ 验收点");
        prompt.Should().Contain(ClarificationContract.DoneMarker);
    }

    [Fact]
    public void Build_PathDiagramOff_GoalSpec_Keeps_SixFields_Without_Diagram() {
        var prompt = WithFlags("1", "0", () => ClarificationPromptBuilder.Build(ClarificationTemplate.GoalSpec));

        prompt.Should().Contain("目标 (Outcome)");
        prompt.Should().NotContain("【实现路径图】");
        prompt.Should().Contain("输出 JSON");
    }

    [Fact]
    public void Build_ChildFlag_Is_Constrained_By_ParentFlag() {
        var prompt = WithFlags("0", "1", () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask));

        prompt.Should().Be(AskClarifyPrompts.LegacySystemPrompt, "父开关关闭时子开关不得生效（分级开关约定）");
    }

    [Fact]
    public void AskPrompts_SystemPrompt_Forwards_To_SharedModule() {
        var prompt = WithFlags(null, null, () => AskClarifyPrompts.SystemPrompt);

        prompt.Should().Be(WithFlags(null, null, () => ClarificationPromptBuilder.Build(ClarificationTemplate.Ask)));
    }

    [Fact]
    public void Contract_DefaultValues_AreStable() {
        ClarificationContract.DoneMarker.Should().Be("【需求已明确】", "完成标记是提示词与宿主的协议契约");
        ClarificationContract.DefaultPathDiagramFilePattern.Should().Be("实现路径-<任务名>.md");
        ClarificationContract.IsExitCommand(" /END ").Should().BeTrue();
        ClarificationContract.IsExitCommand("/endd").Should().BeFalse();
    }
}