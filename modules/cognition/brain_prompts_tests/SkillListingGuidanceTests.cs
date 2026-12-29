namespace Brain.Prompts.Tests;

/// <summary>
/// 技能列表引导与 skill_list 分页测试 — 词表常驻注入（最后一公里）与 skill_list 的分页/搜索/报错先浮顶。
/// </summary>
public sealed class SkillListingGuidanceTests {
    private static SkillDefinition Skill(string name, string description = "技能描述", params string[] tags) => new() {
        Name = name,
        Description = description,
        Tags = tags,
        Steps = [new SkillStep { Id = "s1", Type = SkillStepType.Prompt, Prompt = "步骤" }],
    };

    private static (Core.Prompts.Services.ToolListingService Service, Mock<ISystemReminderManager> Reminder) CreateListingService(params SkillDefinition[] skills) {
        var reminder = new Mock<ISystemReminderManager>();
        reminder.Setup(r => r.AddReminderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var skillService = new Mock<ISkillService>();
        skillService.Setup(s => s.GetAvailableSkillsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(skills);
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ISkillService))).Returns(skillService.Object);
        var service = new Core.Prompts.Services.ToolListingService(reminder.Object, serviceProvider: provider.Object);
        return (service, reminder);
    }

    private static async Task<string> CaptureInjectedContentAsync(Core.Prompts.Services.ToolListingService service, Mock<ISystemReminderManager> reminder) {
        await service.InjectSkillListingAsync().ConfigureAwait(true);
        string? captured = null;
        reminder.Verify(r => r.AddReminderAsync(
            "skill-listing",
            It.IsAny<string>(),
            It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Once);
        reminder.Invocations
            .Where(i => i.Method.Name == nameof(ISystemReminderManager.AddReminderAsync) && Equals(i.Arguments[0], "skill-listing"))
            .ToList()
            .ForEach(i => captured = i.Arguments[1] as string);
        return captured ?? string.Empty;
    }

    [Fact]
    public async Task InjectSkillListing_AppendsTagVocabularyAndWritingGuidance() {
        var (service, reminder) = CreateListingService(
            Skill("docx", "Word 文档", "office", "docx"),
            Skill("xlsx", "Excel 表格", "office", "xlsx"));

        var content = await CaptureInjectedContentAsync(service, reminder);

        content.Should().Contain("可用技能列表");
        content.Should().Contain("docx");
        content.Should().Contain("标签词表（写技能 tags 时优先复用）");
        content.Should().Contain("office(2)");
        content.Should().Contain("必须优先复用上述词表标签");
        content.Should().Contain("/skills --tags");
    }

    [Fact]
    public async Task InjectSkillListing_OmitsTagGuidance_WhenTagDiscoverySwitchOff() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY");
        Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", "false");
        try {
            var (service, reminder) = CreateListingService(Skill("docx", "Word 文档", "office"));
            var content = await CaptureInjectedContentAsync(service, reminder);

            content.Should().Contain("docx");
            content.Should().NotContain("标签词表（写技能 tags 时优先复用）");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_TAG_DISCOVERY", previous);
        }
    }

    private static (McpToolDispatch.SkillToolHandlers Handler, Mock<ISkillService> SkillService) CreateToolHandler(params SkillDefinition[] skills) {
        var skillService = new Mock<ISkillService>();
        skillService.Setup(s => s.GetAvailableSkillsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(skills);
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ISkillService))).Returns(skillService.Object);
        return (new McpToolDispatch.SkillToolHandlers(provider.Object), skillService);
    }

    [Fact]
    public async Task SkillList_PagesAndAppendsVocabularyGuidance() {
        var skills = Enumerable.Range(1, 60)
            .Select(i => Skill($"skill-{i:00}", $"描述 {i}", "bulk"))
            .ToArray();
        var (handler, _) = CreateToolHandler(skills);

        var result = await handler.SkillListAsync(page: 2);

        result.IsError.Should().BeFalse();
        var text = result.GetTextContent();
        text.Should().Contain("第 2/2 页（每页 50 条）");
        text.Should().Contain("skill-51");
        text.Should().Contain("skill-60");
        text.Should().NotContain("skill-01");
        text.Should().Contain("上一页: 调用 skill_list 时传 page=1");
        text.Should().Contain("标签词表（写技能 tags 时优先复用）");
        text.Should().Contain("bulk(60)");
        text.Should().Contain("必须优先复用上述词表标签");
    }

    [Fact]
    public async Task SkillList_SearchAndTagFilter_BeforePaging() {
        var skills = new[] {
            Skill("docx", "Word 文档", "office", "docx"),
            Skill("xlsx", "Excel 表格", "office", "excel"),
            Skill("pdf", "PDF 文档", "office", "pdf"),
        };
        var (handler, _) = CreateToolHandler(skills);

        var bySearch = await handler.SkillListAsync(search: "excel");
        bySearch.GetTextContent().Split("标签词表（")[0].Should().Contain("xlsx").And.NotContain("pdf");

        var byTag = await handler.SkillListAsync(tag: "office, excel");
        byTag.GetTextContent().Split("标签词表（")[0].Should().Contain("xlsx").And.NotContain("docx");
    }

    [Fact]
    public async Task SkillList_UnknownTag_ReportsErrorFirstWithSuggestion() {
        var (handler, _) = CreateToolHandler(Skill("docx", "Word 文档", "office", "docx"));

        var result = await handler.SkillListAsync(tag: "offic");

        result.IsError.Should().BeTrue();
        var text = result.GetTextContent();
        text.Should().Contain("未知标签: offic");
        text.Should().Contain("你是不是要找: office");
        text.IndexOf("未知标签: offic", StringComparison.Ordinal)
            .Should().BeLessThan(text.IndexOf("你是不是要找", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SkillList_PageOutOfRangeAndInvalidPageSize_ReturnErrors() {
        var (handler, _) = CreateToolHandler(Skill("docx", "Word 文档", "office"));

        var outOfRange = await handler.SkillListAsync(page: 9);
        outOfRange.IsError.Should().BeTrue();
        outOfRange.GetTextContent().Should().Contain("页码超出范围: 9").And.Contain("可请求 page=1..1");

        var badSize = await handler.SkillListAsync(page_size: 500);
        badSize.IsError.Should().BeTrue();
        badSize.GetTextContent().Should().Contain("每页条数必须是 1-200 的整数: 500");

        var badPage = await handler.SkillListAsync(page: 0);
        badPage.IsError.Should().BeTrue();
        badPage.GetTextContent().Should().Contain("页码必须是正整数: 0");
    }

    [Fact]
    public async Task SkillList_PagingSwitchOff_FallsBackToFullLegacyListing() {
        var previous = Environment.GetEnvironmentVariable("JCC_SKILL_LISTING_PAGING");
        Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", "false");
        try {
            var skills = Enumerable.Range(1, 60)
                .Select(i => Skill($"skill-{i:00}", $"描述 {i}", "bulk"))
                .ToArray();
            var (handler, _) = CreateToolHandler(skills);

            var result = await handler.SkillListAsync(search: "excel");

            result.IsError.Should().BeFalse();
            var text = result.GetTextContent();
            text.Should().Contain("skill-01").And.Contain("skill-60");
            text.Should().NotContain("第 1/2 页");
            text.Should().NotContain("标签词表（写技能 tags 时优先复用）");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SKILL_LISTING_PAGING", previous);
        }
    }
}
