// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Composition.Tests.Commands;

/// <summary>
/// /skills 命令单元测试 — 覆盖空参列表(空技能引导创建/内置与用户技能及自定义命令分组渲染)/
/// info 详情(按全名/短名匹配)/info 未知名(相近建议)/info 缺参用法/注册表缺失降级/
/// 技能文件加载失败置顶(报错先浮顶)
/// <para>ChatCommandRegistry 真实例 + CustomChatCommand 包装 CustomCommand 经 harness 注入;
/// 测试环境非交互走纯文本列表回退分支</para>
/// </summary>
[Collection("command-output")]
public sealed class SkillsCommandTest {
    private static CustomCommand CreateSkill(
        string name,
        string content = "技能内容 $ARGUMENTS",
        string description = "示例技能",
        string? ns = null,
        string sourcePath = @"C:\proj\.trae\commands\demo.md") => new() {
        Name = name,
        Content = content,
        Description = description,
        SourcePath = sourcePath,
        Namespace = ns,
    };

    private static SkillDefinition CreateSkillDefinition(
        string name,
        string description = "内置技能",
        string? sourcePath = null,
        string prompt = "技能步骤提示",
        IReadOnlyList<string>? tags = null) => new() {
        Name = name,
        Description = description,
        SourcePath = sourcePath ?? $"builtin:{name}",
        SourceFormat = SkillSourceFormat.Markdown,
        Steps = [new SkillStep { Id = "step1", Type = SkillStepType.Prompt, Prompt = prompt }],
        Tags = tags ?? Array.Empty<string>(),
    };

    private static (SkillsCommand Command, ChatCommandContext Context) ArrangeWithSkillService(
        string arguments,
        IReadOnlyList<SkillDefinition> skills,
        IReadOnlyList<SkillLoadIssue>? issues = null) {
        var skillService = new Mock<ISkillService>();
        skillService.Setup(s => s.GetAvailableSkillsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(skills);
        skillService.Setup(s => s.GetLoadIssues())
            .Returns(issues ?? Array.Empty<SkillLoadIssue>());

        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(skillService.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new SkillsCommand(), context);
    }

    private static (SkillsCommand Command, ChatCommandContext Context) Arrange(
        string arguments = "",
        params CustomCommand[] skills) {
        var registry = new ChatCommandRegistry();
        foreach (var skill in skills) {
            registry.Register(new CustomChatCommand(skill));
        }
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new SkillsCommand(), context);
    }

    [Fact]
    public async Task Execute_HelpFlag_ShowsUsageInsteadOfListing() {
        var (cmd, context) = Arrange(arguments: "--help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]");
        output.Should().Contain("按标签: --tag <标签> 筛选");
        output.Should().Contain("分页与搜索: 默认每页 20 条");
        output.Should().NotContain("当前无自定义技能");
    }

    [Fact]
    public async Task Execute_InfoHelpFlag_ShowsSubcommandUsageWithoutLookup() {
        var (cmd, context) = Arrange(arguments: "info --help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /skills info <skill-name>");
        output.Should().NotContain("未知技能");
    }

    [Fact]
    public async Task Execute_EmptyArgs_NoSkills_ShowsCreationGuide() {
        var (cmd, context) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("当前无可用技能");
        output.Should().Contain("项目级: .jcc/commands/<skill-name>.md");
        output.Should().Contain("用户级: ~/.jcc/commands/<skill-name>.md");
        output.Should().Contain("兼容: .claude/commands、.codex/commands、.trae/commands 同样会被加载");
    }

    [Fact]
    public async Task Execute_EmptyArgs_WithSkills_ListsGroupedCommands() {
        var (cmd, context) = Arrange(
            arguments: "",
            CreateSkill("demo", description: "演示技能"),
            CreateSkill("deploy", description: "部署技能", ns: "ops", sourcePath: @"C:\proj\.trae\commands\ops\deploy.md"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用技能 ===");
        output.Should().Contain("/demo - 演示技能");
        output.Should().Contain("/ops:deploy - 部署技能");
        output.Should().Contain("使用 /skills info <skill-name> 查看详细信息");
    }

    [Fact]
    public async Task Execute_List_WithSkills_ListsGroupedCommands() {
        var (cmd, context) = Arrange(
            arguments: "list",
            CreateSkill("demo", description: "演示技能"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用技能 ===");
        output.Should().Contain("/demo - 演示技能");
    }

    [Fact]
    public async Task Execute_List_WithExtraArg_RejectsWithoutListing() {
        var (cmd, context) = Arrange(arguments: "list extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().NotContain("可用技能");
    }

    [Fact]
    public async Task Execute_UnknownAction_ShowsUsageWithoutListing() {
        var (cmd, context) = Arrange(arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知操作: bogus");
        output.Should().Contain("/skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>]");
        output.Should().NotContain("可用技能");
    }

    [Fact]
    public async Task Execute_Info_WithoutName_ShowsUsage() {
        var (cmd, context) = Arrange(arguments: "info");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /skills info <skill-name>");
        output.Should().Contain("使用 /skills 查看全部可用技能");
    }

    [Fact]
    public async Task Execute_Info_WithExtraArg_Rejects() {
        var (cmd, context) = Arrange(arguments: "info demo extra", CreateSkill("demo"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().NotContain("名称: demo");
    }

    [Fact]
    public async Task Execute_Info_WithFullName_ShowsSkillDetail() {
        var (cmd, context) = Arrange(
            arguments: "info ops:deploy",
            CreateSkill("deploy", content: "部署步骤内容", ns: "ops"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("名称: ops:deploy");
        output.Should().Contain("来源: ");
        output.Should().Contain("内容预览:");
        output.Should().Contain("部署步骤内容");
    }

    [Fact]
    public async Task Execute_Info_WithShortName_MatchesByNameToo() {
        var (cmd, context) = Arrange(
            arguments: "info deploy",
            CreateSkill("deploy", ns: "ops"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("名称: ops:deploy", "短名也应能命中带命名空间的技能");
    }

    [Fact]
    public async Task Execute_Info_NameIsCaseInsensitive() {
        var (cmd, context) = Arrange(
            arguments: "info DEMO",
            CreateSkill("demo"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("名称: demo");
    }

    [Fact]
    public async Task Execute_Info_UnknownSkill_ShowsUnknownHint() {
        var (cmd, context) = Arrange(
            arguments: "info nope",
            CreateSkill("demo"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知技能: nope");
    }

    [Fact]
    public async Task Execute_LongContent_IsTruncatedInPreview() {
        var longContent = new string('x', 300);
        var (cmd, context) = Arrange(
            arguments: "info demo",
            CreateSkill("demo", content: longContent));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain(new string('x', 200) + "...", "超过 200 字符的内容预览应截断加省略号");
    }

    [Fact]
    public async Task Execute_WithoutRegistry_ShowsEmptyGuide() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new SkillsCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前无可用技能", "注册表缺失视为无技能,输出创建引导");
    }

    [Fact]
    public async Task Execute_WithSkillService_ListsBuiltInAndUserSkillsGrouped() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档技能"),
            CreateSkillDefinition("my-skill", description: "我的技能", sourcePath: @"C:\Users\me\.jcc\skills\my-skill\SKILL.md"),
        };
        var (cmd, context) = ArrangeWithSkillService("", skills);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用技能 ===");
        output.Should().Contain("[内置技能] (1)");
        output.Should().Contain("/docx - Word 文档技能");
        output.Should().Contain("[用户技能] (1)");
        output.Should().Contain("/my-skill - 我的技能");
        output.Should().Contain(@"C:\Users\me\.jcc\skills\my-skill\SKILL.md", "用户技能应展示来源路径");
        output.Should().Contain("使用 /skills info <skill-name> 查看详细信息");
    }

    [Fact]
    public async Task Execute_WithLoadIssues_ShowsIssuesAboveSkillList() {
        var skills = new List<SkillDefinition> { CreateSkillDefinition("docx") };
        var issues = new List<SkillLoadIssue> {
            new() {
                FilePath = @"C:\Users\me\.jcc\skills\broken\SKILL.md",
                Errors = ["frontmatter 缺少 description（模型据此判断何时使用该技能）"],
            },
        };
        var (cmd, context) = ArrangeWithSkillService("", skills, issues);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("1 个技能文件无法加载");
        output.Should().Contain(@"✗ C:\Users\me\.jcc\skills\broken\SKILL.md");
        output.Should().Contain("frontmatter 缺少 description（模型据此判断何时使用该技能）");
        output.IndexOf("1 个技能文件无法加载", StringComparison.Ordinal)
            .Should().BeLessThan(output.IndexOf("=== 可用技能 ===", StringComparison.Ordinal),
                "报错先浮顶：错误信息必须先于技能列表输出");
    }

    [Fact]
    public async Task Execute_Info_UnknownSkill_SuggestsClosestName() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx"),
            CreateSkillDefinition("html"),
        };
        var (cmd, context) = ArrangeWithSkillService("info docxx", skills);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知技能: docxx");
        output.Should().Contain("你是不是要找: /docx");
        output.Should().NotContain("/html", "相近建议只给真正相近的名称");
        output.IndexOf("未知技能: docxx", StringComparison.Ordinal)
            .Should().BeLessThan(output.IndexOf("你是不是要找", StringComparison.Ordinal),
                "报错先浮顶：错误首行在前，建议在后");
    }

    [Fact]
    public async Task Execute_Info_UnknownSkill_NoSuggestionWhenNothingSimilar() {
        var skills = new List<SkillDefinition> { CreateSkillDefinition("docx") };
        var (cmd, context) = ArrangeWithSkillService("info zzzzzzz", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知技能: zzzzzzz");
        output.Should().NotContain("你是不是要找");
        output.Should().Contain("使用 /skills 查看全部可用技能");
    }

    [Fact]
    public async Task Execute_SwitchOff_FallsBackToLegacyListing() {
        var previousParent = Environment.GetEnvironmentVariable("JCC_SKILL_CATALOG");
        var previousChild = Environment.GetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS");
        Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG", "false");
        Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS", "true");
        try {
            var (cmd, context) = ArrangeWithSkillService("", [CreateSkillDefinition("docx")]);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("当前无可用技能", "关态回退旧 /skills：只列自定义命令，内置技能不可见");
            output.Should().NotContain("/docx");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG", previousParent);
            Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS", previousChild);
        }
    }

    [Fact]
    public async Task Execute_Info_UnknownSkill_NoSuggestion_WhenSuggestionsSwitchOff() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS");
        Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS", "false");
        try {
            var (cmd, context) = ArrangeWithSkillService("info docxx", [CreateSkillDefinition("docx")]);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未知技能: docxx");
            output.Should().NotContain("你是不是要找");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_CATALOG_SUGGESTIONS", previous);
        }
    }

    [Fact]
    public async Task Execute_Tags_ListsVocabularyWithCounts() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档", tags: ["office", "docx", "excel"]),
            CreateSkillDefinition("xlsx", description: "Excel 表格", tags: ["office", "xlsx", "excel"]),
            CreateSkillDefinition("pdf", description: "PDF 文档", tags: ["office", "pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tags", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 技能标签 ===");
        output.Should().Contain("office (3)：docx、pdf、xlsx");
        output.Should().Contain("excel (2)：docx、xlsx");
        output.Should().Contain("使用 /skills --tag <标签> 按标签筛选");
    }

    [Fact]
    public async Task Execute_Tag_FiltersSkillsAndShowsCount() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档", tags: ["office", "docx"]),
            CreateSkillDefinition("xlsx", description: "Excel 表格", tags: ["office", "xlsx"]),
            CreateSkillDefinition("pdf", description: "PDF 文档", tags: ["pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tag office", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 按标签筛选: office (2) ===");
        output.Should().Contain("/docx - Word 文档");
        output.Should().Contain("/xlsx - Excel 表格");
        output.Should().NotContain("/pdf");
    }

    [Fact]
    public async Task Execute_Tag_MultipleTags_RequireAll() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", tags: ["office", "docx"]),
            CreateSkillDefinition("pdf", tags: ["office", "pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tag office --tag pdf", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 按标签筛选: office + pdf (1) ===");
        output.Should().Contain("/pdf");
        output.Should().NotContain("/docx");
    }

    [Fact]
    public async Task Execute_Tag_UnknownTag_ReportsErrorAboveSuggestions() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", tags: ["office", "docx"]),
            CreateSkillDefinition("html", tags: ["office", "html"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tag offic", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知标签: offic");
        output.Should().Contain("你是不是要找: office");
        output.Should().Contain("使用 /skills --tags 查看全部标签");
        output.Should().NotContain("按标签筛选:");
        output.IndexOf("未知标签: offic", StringComparison.Ordinal)
            .Should().BeLessThan(output.IndexOf("你是不是要找", StringComparison.Ordinal), "报错先浮顶：错误行先于建议");
    }

    [Fact]
    public async Task Execute_Tag_MissingValue_ShowsUsageError() {
        var (cmd, context) = ArrangeWithSkillService("--tag", [CreateSkillDefinition("docx")]);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("缺少标签名。用法: /skills --tag <标签>");
    }

    [Fact]
    public async Task Execute_Tag_NoIntersection_ShowsNoMatchHint() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", tags: ["docx"]),
            CreateSkillDefinition("pdf", tags: ["pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tag docx --tag pdf", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有技能同时带标签: docx、pdf");
        output.Should().Contain("使用 /skills --tags 查看全部标签");
    }

    [Fact]
    public async Task Execute_Info_ShowsTagLookupHint() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", tags: ["office", "docx", "word"]),
        };
        var (cmd, context) = ArrangeWithSkillService("info docx", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("标签: office, docx, word");
        output.Should().Contain("按标签查找: /skills --tag office");
    }

    [Fact]
    public async Task Execute_TagOption_SwitchOff_FallsBackToUnknownAction() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY");
        Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", "false");
        try {
            var skills = new List<SkillDefinition> { CreateSkillDefinition("docx", tags: ["office"]) };
            var (cmd, context) = ArrangeWithSkillService("--tag office", skills);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未知操作: --tag");
            output.Should().NotContain("按标签筛选");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", previous);
        }
    }

    [Fact]
    public async Task Execute_Info_TagLookupHint_SwitchOff_IsOmitted() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY");
        Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", "false");
        try {
            var skills = new List<SkillDefinition> { CreateSkillDefinition("docx", tags: ["office"]) };
            var (cmd, context) = ArrangeWithSkillService("info docx", skills);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("标签: office");
            output.Should().NotContain("按标签查找");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", previous);
        }
    }

    [Fact]
    public void SkillTagSearchKey_MatchesSelectorFilterByTag() {
        var searchText = SkillTagVocabulary.BuildSearchText("内置", "创建 Excel 表格", ["office", "xlsx", "excel"]);
        var entries = new[] { (Item: "xlsx", Search: searchText) };

        JoinCode.Cli.SelectorFilter.Apply(entries, e => e.Search, "excel")
            .Should().ContainSingle(e => e.Item == "xlsx");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new SkillsCommand();
        cmd.Name.Should().Be("skills");
        cmd.Usage.Should().Be("/skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]");
        cmd.Aliases.Should().Contain("skill");
    }

    private static List<SkillDefinition> CreateNumberedSkills(int count, IReadOnlyList<string>? tags = null)
        => [.. Enumerable.Range(1, count).Select(i => CreateSkillDefinition($"skill-{i:00}", description: $"技能 {i}", tags: tags))];

    [Fact]
    public async Task Execute_List_DefaultPageSize_PaginatesWithNextHint() {
        var (cmd, context) = ArrangeWithSkillService("", CreateNumberedSkills(25));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("第 1/2 页（共 25 条，每页 20 条）");
        output.Should().Contain("下一页: /skills --page 2");
        output.Should().Contain("/skill-01");
        output.Should().Contain("/skill-20");
        output.Should().NotContain("/skill-21");
        output.Split("    /skill-", StringSplitOptions.None).Length.Should().Be(21, "首页只渲染 20 条，不刷屏");
    }

    [Fact]
    public async Task Execute_List_Page2_ShowsRemainingAndPreviousHint() {
        var (cmd, context) = ArrangeWithSkillService("--page 2", CreateNumberedSkills(25));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("第 2/2 页（共 25 条，每页 20 条）");
        output.Should().Contain("上一页: /skills --page 1");
        output.Should().Contain("/skill-21");
        output.Should().Contain("/skill-25");
        output.Should().NotContain("/skill-01");
    }

    [Fact]
    public async Task Execute_List_PageOutOfRange_ReportsErrorFirstWithoutListing() {
        var (cmd, context) = ArrangeWithSkillService("--page 9", CreateNumberedSkills(25));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("页码超出范围: 9");
        output.Should().Contain("共 2 页");
        output.Should().Contain("有效页码: 1-2");
        output.Should().NotContain("=== 可用技能 ===");
    }

    [Fact]
    public async Task Execute_List_CustomPageSize_SlicesCorrectly() {
        var (cmd, context) = ArrangeWithSkillService("--page-size 10 --page 2", CreateNumberedSkills(25));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("第 2/3 页（共 25 条，每页 10 条）");
        output.Should().Contain("/skill-11");
        output.Should().Contain("/skill-20");
        output.Should().NotContain("/skill-10");
        output.Should().NotContain("/skill-21");
    }

    [Theory]
    [InlineData("--page-size 0", "每页条数必须是 1-200 的整数: 0")]
    [InlineData("--page-size 999", "每页条数必须是 1-200 的整数: 999")]
    [InlineData("--page abc", "页码必须是正整数: abc")]
    [InlineData("--page 0", "页码必须是正整数: 0")]
    public async Task Execute_InvalidPagingArgs_ReportsErrorWithoutListing(string arguments, string expectedError) {
        var (cmd, context) = ArrangeWithSkillService(arguments, CreateNumberedSkills(3));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain(expectedError);
        output.Should().NotContain("=== 可用技能 ===");
    }

    [Fact]
    public async Task Execute_Search_MatchesNameDescriptionAndTagsWithAndSemantics() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档", tags: ["office", "docx", "excel"]),
            CreateSkillDefinition("xlsx", description: "Excel 表格", tags: ["office", "xlsx", "excel"]),
            CreateSkillDefinition("pdf", description: "PDF 文档", tags: ["office", "pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--search Word excel", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 搜索「Word excel」 (1) ===");
        output.Should().Contain("/docx");
        output.Should().NotContain("/xlsx");
        output.Should().NotContain("/pdf");
    }

    [Fact]
    public async Task Execute_Search_ByTag_MatchesSkillTags() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档", tags: ["office", "docx"]),
            CreateSkillDefinition("pdf", description: "PDF 文档", tags: ["office", "pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--search docx", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 搜索「docx」 (1) ===");
        output.Should().Contain("/docx");
        output.Should().NotContain("/pdf");
    }

    [Fact]
    public async Task Execute_Search_NoMatch_ReportsFirstWithSuggestion() {
        var (cmd, context) = ArrangeWithSkillService("--search docxx", [CreateSkillDefinition("docx")]);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有找到匹配「docxx」的技能");
        output.Should().Contain("你是不是要找: /docx");
        output.Should().Contain("使用 /skills 查看全部可用技能");
    }

    [Fact]
    public async Task Execute_TagAndSearch_CombineAndPaginate() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", description: "Word 文档", tags: ["office", "excel"]),
            CreateSkillDefinition("xlsx", description: "Excel 表格", tags: ["office", "excel"]),
            CreateSkillDefinition("pdf", description: "PDF 文档", tags: ["office", "pdf"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tag office --search excel", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 按标签筛选: office + 搜索「excel」 (2) ===");
        output.Should().Contain("/docx");
        output.Should().Contain("/xlsx");
        output.Should().NotContain("/pdf");
    }

    [Fact]
    public async Task Execute_Tag_FilteredResultPaginationPreservesTagInNextCommand() {
        var skills = CreateNumberedSkills(25, ["bulk"]);
        var (cmd, context) = ArrangeWithSkillService("--tag bulk", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 按标签筛选: bulk (25) ===");
        output.Should().Contain("下一页: /skills --tag bulk --page 2");
        output.Should().NotContain("/skill-21");
    }

    [Fact]
    public async Task Execute_Tags_TruncatesLongSkillNameList() {
        var skills = CreateNumberedSkills(6, ["office"]);
        var (cmd, context) = ArrangeWithSkillService("--tags", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("office (6)：skill-01、skill-02、skill-03、skill-04、skill-05… 等 6 个");
        output.Should().NotContain("skill-06");
    }

    [Fact]
    public async Task Execute_Tags_PaginatesAndSearchFilters() {
        var skills = Enumerable.Range(1, 25)
            .Select(i => CreateSkillDefinition($"skill-{i:00}", tags: [$"tag-{i:00}"]))
            .ToList();
        var (cmd, context) = ArrangeWithSkillService("--tags --page 2", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("第 2/2 页（共 25 个标签，每页 20 条）");
        output.Should().Contain("tag-25 (1)");
        output.Should().NotContain("tag-01 (1)");

        var (searchCmd, searchContext) = ArrangeWithSkillService("--tags --search tag-2", skills);
        var (_, searchOutput) = await CommandTestHarness.CaptureOutputAsync(() => searchCmd.ExecuteAsync(searchContext));
        searchOutput.Should().Contain("tag-20 (1)");
        searchOutput.Should().Contain("tag-25 (1)");
        searchOutput.Should().NotContain("tag-01 (1)");
    }

    [Fact]
    public async Task Execute_Tags_SimilarTagsShownBeforeVocabularyWithMergeSuggestion() {
        var skills = new List<SkillDefinition> {
            CreateSkillDefinition("docx", tags: ["office", "docx"]),
            CreateSkillDefinition("xlsx", tags: ["office"]),
            CreateSkillDefinition("writer", tags: ["offic"]),
            CreateSkillDefinition("web", tags: ["web-dev", "webdev"]),
        };
        var (cmd, context) = ArrangeWithSkillService("--tags", skills);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("疑似重复标签（建议合并，保留使用次数多者）");
        output.Should().Contain("offic (1) → office：拼写相近（编辑距离 1）");
        output.Should().Contain("webdev (1) → web-dev：写法差异（分隔符/单复数）");
        output.IndexOf("疑似重复标签", StringComparison.Ordinal)
            .Should().BeLessThan(output.IndexOf("=== 技能标签 ===", StringComparison.Ordinal), "报错先浮顶：重复提示先于词表输出");
    }

    [Fact]
    public async Task Execute_ListingPagingSwitchOff_FallsBackToFullOutput() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_LISTING_PAGING");
        Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", "false");
        try {
            var (cmd, context) = ArrangeWithSkillService("", CreateNumberedSkills(25));

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("/skill-25", "关态全量输出，不分页");
            output.Should().NotContain("第 1/2 页");

            var (pageCmd, pageContext) = ArrangeWithSkillService("--page 2", CreateNumberedSkills(25));
            var (_, pageOutput) = await CommandTestHarness.CaptureOutputAsync(() => pageCmd.ExecuteAsync(pageContext));
            pageOutput.Should().Contain("未知操作: --page");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", previous);
        }
    }

    [Fact]
    public async Task Execute_Tags_SimilarTagWarningOmitted_WhenPagingSwitchOff() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_LISTING_PAGING");
        Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", "false");
        try {
            var skills = new List<SkillDefinition> {
                CreateSkillDefinition("typo1", tags: ["offic"]),
                CreateSkillDefinition("alpha-1", tags: ["office"]),
                CreateSkillDefinition("alpha-2", tags: ["office"]),
                CreateSkillDefinition("alpha-3", tags: ["office"]),
                CreateSkillDefinition("alpha-4", tags: ["office"]),
                CreateSkillDefinition("alpha-5", tags: ["office"]),
                CreateSkillDefinition("zeta", tags: ["office"]),
            };
            var (cmd, context) = ArrangeWithSkillService("--tags", skills);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("=== 技能标签 ===");
            output.Should().NotContain("疑似重复标签");
            output.Should().Contain("zeta", "分页开关关闭时标签词表回退全量列名，不截断");
            output.Should().NotContain("等 6 个");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", previous);
        }
    }

    private static (SkillsCommand Command, ChatCommandContext Context) ArrangeWithMcpServerSkills(
        string arguments,
        McpServerSkillInfo info,
        SkillDefinition? definition) {
        var client = new Mock<IMcpClient>();
        var skillClient = client.As<IMcpServerSkillClient>();
        skillClient.Setup(c => c.ListServerSkillsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<McpServerSkillInfo>>.Ok(new List<McpServerSkillInfo> { info }));
        skillClient.Setup(c => c.LoadServerSkillAsync("aimyear", info, It.IsAny<CancellationToken>()))
            .ReturnsAsync(definition is null
                ? OperationResult<SkillDefinition?>.Fail("SKILL.md 摘要校验失败（sha256 不一致）")
                : OperationResult<SkillDefinition?>.Ok(definition));
        var registry = new Mock<IMcpToolRegistry>();
        registry.Setup(r => r.GetAllRemoteClientsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<ClientId, IMcpClient> { [ClientId.From("aimyear")] = client.Object });
        var services = CommandTestHarness.CreateServices(configureDi: di => di.AddSingleton(registry.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new SkillsCommand(), context);
    }

    private static McpServerSkillInfo AimServerSkill() => new(
        "aim", "年度目标技能", "skill://aim/SKILL.md", [new McpServerSkillFile("SKILL.md", 0, string.Empty)]);

    private static SkillDefinition AimServerSkillDefinition() => CreateSkillDefinition(
        "aimyear:aim", "年度目标技能", "skill://aim/SKILL.md", "服务器技能正文");

    [Fact]
    public async Task Execute_McpServerSkills_SwitchOn_ListsServerColonSkill() {
        var previous = Environment.GetEnvironmentVariable("JCC_MCP_SERVER_SKILLS");
        var previousRead = Environment.GetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ");
        try {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", "1");
            var (cmd, context) = ArrangeWithMcpServerSkills("", AimServerSkill(), AimServerSkillDefinition());

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("[MCP 技能] (1)");
            output.Should().Contain("/aimyear:aim - 年度目标技能");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", previous);
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", previousRead);
        }
    }

    [Fact]
    public async Task Execute_McpServerSkills_MasterOff_KeepsOldListing() {
        var previous = Environment.GetEnvironmentVariable("JCC_MCP_SERVER_SKILLS");
        try {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", "0");
            var (cmd, context) = ArrangeWithMcpServerSkills("", AimServerSkill(), AimServerSkillDefinition());

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("aimyear:aim");
            output.Should().NotContain("[MCP 技能]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", previous);
        }
    }
}
