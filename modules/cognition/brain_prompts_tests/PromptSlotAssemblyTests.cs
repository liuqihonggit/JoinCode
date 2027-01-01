namespace Core.Tests.Prompts;

/// <summary>提示词槽位与片段装配（ADR 0269）— 加载期校验、排序、参数隔离与真实槽位共享片段。</summary>
public sealed class PromptSlotAssemblyTests {
    private static PromptResourceCatalog LoadOnly(params (string Name, string Yaml)[] resources) {
        var sources = resources
            .Select(item => new PromptResourceSource($"{item.Name}.yml", item.Yaml))
            .ToList();
        return PromptResourceLoader.Load(typeof(PromptSlotAssemblyTests).Assembly, sources);
    }

    private const string AlphaFragment = """
        name: alpha
        kind: fragment
        version: 1
        priority: 10
        slots:
          - long_task_pump
        content: |-
          A 无参数
        """;

    private const string BetaFragment = """
        name: beta
        kind: fragment
        version: 1
        priority: 30
        slots:
          - long_task_pump
        params:
          - elapsed
        content: |-
          B {{elapsed}}
        """;

    private const string GammaFragment = """
        name: gamma
        kind: fragment
        version: 1
        slots:
          - long_task_pump
        content: |-
          G 默认优先级
        """;

    [Fact]
    public void RenderSlot_OrdersByPriorityDescendingThenName() {
        var catalog = LoadOnly(("alpha", AlphaFragment), ("beta", BetaFragment), ("gamma", GammaFragment));

        var text = catalog.RenderSlot(PromptSlot.LongTaskPump, new Dictionary<string, string> { ["elapsed"] = "1 小时" });

        text.Should().Be("G 默认优先级\n\nB 1 小时\n\nA 无参数");
        catalog.GetSlotFragments(PromptSlot.LongTaskPump).Select(f => f.Name)
            .Should().Equal("gamma", "beta", "alpha");
    }

    [Fact]
    public void RenderSlot_MissingDeclaredParam_Throws() {
        var catalog = LoadOnly(("beta", BetaFragment));

        var act = () => catalog.RenderSlot(PromptSlot.LongTaskPump);

        act.Should().Throw<InvalidOperationException>().WithMessage("*PROMPT-ARG-MISSING*elapsed*");
    }

    [Fact]
    public void RenderSlot_UnknownArg_Throws() {
        var catalog = LoadOnly(("alpha", AlphaFragment));

        var act = () => catalog.RenderSlot(PromptSlot.LongTaskPump, new Dictionary<string, string> { ["unknown"] = "x" });

        act.Should().Throw<InvalidOperationException>().WithMessage("*PROMPT-ARG-UNKNOWN*unknown*");
    }

    [Fact]
    public void RenderSlot_EmptySlot_Throws() {
        var catalog = LoadOnly(("alpha", AlphaFragment));

        var act = () => catalog.RenderSlot(PromptSlot.GoalStagnationAlert);

        act.Should().Throw<InvalidOperationException>().WithMessage("*PROMPT-SLOT-EMPTY*goal_stagnation_alert*");
    }

    [Fact]
    public void Load_FragmentWithoutSlots_Throws() {
        const string yaml = """
            name: no_slot
            kind: fragment
            version: 1
            content: |-
              没有归属槽位
            """;

        var act = () => LoadOnly(("no_slot", yaml));

        act.Should().Throw<InvalidOperationException>().WithMessage("*必须声明非空 'slots'*");
    }

    [Fact]
    public void Load_FragmentWithUnknownSlot_Throws() {
        const string yaml = """
            name: bad_slot
            kind: fragment
            version: 1
            slots:
              - nonexistent_slot
            content: |-
              槽位不存在
            """;

        var act = () => LoadOnly(("bad_slot", yaml));

        act.Should().Throw<InvalidOperationException>().WithMessage("*非法槽位 'nonexistent_slot'*");
    }

    [Fact]
    public void Load_FragmentWithDuplicateSlot_Throws() {
        const string yaml = """
            name: dup_slot
            kind: fragment
            version: 1
            slots:
              - long_task_pump
              - long_task_pump
            content: |-
              槽位重复
            """;

        var act = () => LoadOnly(("dup_slot", yaml));

        act.Should().Throw<InvalidOperationException>().WithMessage("*槽位 'long_task_pump' 重复*");
    }

    [Fact]
    public void Load_TemplateDeclaringSlots_Throws() {
        const string yaml = """
            name: template_with_slot
            kind: template
            version: 1
            slots:
              - long_task_pump
            content: |-
              模板不能声明槽位
            """;

        var act = () => LoadOnly(("template_with_slot", yaml));

        act.Should().Throw<InvalidOperationException>().WithMessage("*不得声明 'slots'*");
    }

    [Fact]
    public void EmbeddedFragments_BothSlotsRenderSharedProblemBisection() {
        var catalog = PromptResourceLoader.Default;

        var pump = catalog.RenderSlot(PromptSlot.LongTaskPump, new Dictionary<string, string> {
            ["elapsed"] = "1 小时 1 分钟",
        });
        var alert = catalog.RenderSlot(PromptSlot.GoalStagnationAlert, new Dictionary<string, string> {
            ["objective"] = "实现用户注册",
            ["formatted_duration"] = "1h",
            ["turns_completed"] = "3",
            ["avg_seconds_per_turn"] = "120",
        });

        pump.Should().Contain("目标复核").And.Contain("立即停手").And.Contain("1 小时 1 分钟").And.Contain("二分");
        alert.Should().Contain("STAGNATION ALERT").And.Contain("autonomous action").And.Contain("实现用户注册").And.Contain("二分");
    }
}
