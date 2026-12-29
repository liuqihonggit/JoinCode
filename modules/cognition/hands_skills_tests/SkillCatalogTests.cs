namespace Core.Tests.Skills;

/// <summary>
/// 技能目录测试 — 嵌入 SKILL.md 技能加载、无效技能文件错误上报（报错先浮顶的数据来源）、
/// SKILL.md 解析器诊断信息、技能名相近建议。
/// </summary>
public sealed class SkillCatalogTests : IDisposable {
    private static readonly string[] BundledNames = ["docx", "xlsx", "pptx", "pdf", "html", "office-routing", "skill-creator"];
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "jcc-skill-tests");
    private readonly Mock<IFileOperationService> _files = new();
    private readonly Mock<IQueryEngine> _queryEngine = new();
    private readonly Mock<IToolExecutionGateway> _toolGateway = new();
    private bool _disposed;

    public SkillCatalogTests() {
        _files.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(true);
        _files.Setup(x => x.GetFiles(It.IsAny<string>(), "*.json", SearchOption.AllDirectories))
            .Returns(Array.Empty<string>());
        _files.Setup(x => x.GetFiles(It.IsAny<string>(), "SKILL.md", SearchOption.AllDirectories))
            .Returns(Array.Empty<string>());
        _files.Setup(x => x.GetLastWriteTimeUtcAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTime.UtcNow);
    }

    private SkillService CreateService() {
        var options = new SkillOptions { SkillsDirectory = Path.Combine(TempRoot, "skills"), CacheExpiration = TimeSpan.FromMinutes(5) };
        var middlewares = new IMiddleware<Core.Skills.SkillContext>[] {
            new Core.Skills.SkillValidationMiddleware(),
            new Core.Skills.SkillTelemetryMiddleware(),
            new Core.Skills.SkillExecutionMiddleware(_queryEngine.Object, _toolGateway.Object, new VariableResolver()),
            new MetricsMiddleware<Core.Skills.SkillContext>(),
        };
        return new SkillService(options, _files.Object, new MiddlewarePipeline<Core.Skills.SkillContext>(middlewares));
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
    }

    [Fact]
    public async Task BundledSkills_ShouldLoadWithDescriptionTagsAndSteps() {
        await using var service = CreateService();
        var skills = await service.GetAvailableSkillsAsync();

        foreach (var name in BundledNames) {
            var skill = skills.FirstOrDefault(s => s.Name == name);
            skill.Should().NotBeNull($"内置技能 '{name}' 应从嵌入资源加载");
            if (skill is null) continue;
            skill.Description.Should().NotBeNullOrWhiteSpace();
            skill.Tags.Should().NotBeEmpty();
            skill.Steps.Should().NotBeEmpty();
            skill.SourcePath.Should().StartWith("builtin:");
        }
        service.GetLoadIssues().Should().BeEmpty("内置技能资源应全部有效");
    }

    [Fact]
    public async Task InvalidSkillFile_ShouldBeReportedInLoadIssues() {
        var badPath = Path.Combine(TempRoot, "broken", "SKILL.md");
        var goodPath = Path.Combine(TempRoot, "good", "SKILL.md");
        _files.Setup(x => x.GetFiles(It.IsAny<string>(), "SKILL.md", SearchOption.AllDirectories))
            .Returns([badPath, goodPath]);
        _files.Setup(x => x.ReadFileAsync(badPath, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FileReadResult.SuccessResult(badPath, "---\nname: broken\n---\n正文", 3, 1, 3));
        _files.Setup(x => x.ReadFileAsync(goodPath, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FileReadResult.SuccessResult(goodPath, "---\nname: good\ndescription: 可用技能\n---\n按步骤执行", 4, 1, 4));

        await using var service = CreateService();

        service.SkillExists("good").Should().BeTrue("有效技能文件应正常加载");
        var issues = service.GetLoadIssues();
        issues.Should().ContainSingle(i => i.FilePath == badPath);
        issues[0].Errors.Should().Contain(e => e.Contains("description", StringComparison.Ordinal));
    }

    [Fact]
    public void MarkdownParser_MissingFrontmatter_ReportsActionableError() {
        var path = Path.Combine(TempRoot, "x", "SKILL.md");
        var parsed = SkillMarkdownParser.Parse("# 标题\n正文", path, "x");

        parsed.Skill.Should().BeNull();
        parsed.Errors.Should().Contain(e => e.Contains("缺少 frontmatter", StringComparison.Ordinal));
    }

    [Fact]
    public void MarkdownParser_ValidContent_ParsesFields() {
        const string content = """
            ---
            name: demo
            description: 演示用技能
            tags: alpha, beta
            allowed_tools: read, write
            model: gpt-x
            disable_model_invocation: true
            ---
            第一步：读取输入。
            """;
        var path = Path.Combine(TempRoot, "demo", "SKILL.md");

        var parsed = SkillMarkdownParser.Parse(content, path, "demo");

        parsed.Errors.Should().BeEmpty();
        var skill = parsed.Skill;
        skill.Should().NotBeNull();
        if (skill is null) return;
        skill.Name.Should().Be("demo");
        skill.Description.Should().Be("演示用技能");
        skill.Tags.Should().Equal("alpha", "beta");
        skill.AllowedTools.Should().Equal("read", "write");
        skill.Model.Should().Be("gpt-x");
        skill.DisableModelInvocation.Should().BeTrue();
        skill.SourcePath.Should().Be(path);
        skill.Steps.Should().ContainSingle().Which.Prompt.Should().Contain("第一步");
    }

    [Fact]
    public void SkillNameSuggester_ReturnsClosestNamesOnly() {
        SkillNameSuggester.Suggest("docxx", ["docx", "html"], max: 3)
            .Should().Contain("docx").And.NotContain("html");
        SkillNameSuggester.Suggest("zzzzzz", ["docx", "html"], max: 3)
            .Should().BeEmpty();
        SkillNameSuggester.Suggest("/doc", ["docs", "docx", "pdf"], max: 3)
            .Should().Contain(["docs", "docx"]).And.NotContain("pdf");
    }

    [Fact]
    public async Task SkillCreator_BodyGuidesTagVocabularyFirst() {
        await using var service = CreateService();
        var skill = (await service.GetAvailableSkillsAsync()).FirstOrDefault(s => s.Name == "skill-creator");

        skill.Should().NotBeNull("内置技能 skill-creator 应可加载");
        if (skill is null) return;
        var body = skill.Steps[0].Prompt;
        body.Should().Contain("/skills --tags", "写入引导必须让模型先读标签词表");
        body.Should().Contain("/skills --tag", "写入引导必须让模型保存后自检标签筛选");
        body.Should().Contain("不要造同义词");
    }

    [Fact]
    public void MarkdownParser_Tags_AreNormalizedDeduplicatedAndLowercase() {
        const string content = """
            ---
            name: demo
            description: 演示
            tags: Office, DOCX, office,  word  docx
            ---
            正文
            """;

        var parsed = SkillMarkdownParser.Parse(content, Path.Combine(TempRoot, "demo", "SKILL.md"), "demo");

        parsed.Errors.Should().BeEmpty();
        var skill = parsed.Skill;
        skill.Should().NotBeNull();
        if (skill is null) return;
        skill.Tags.Should().Equal("office", "docx", "word");
    }

    private static SkillDefinition CreateTaggedSkill(string name, params string[] tags) => new() {
        Name = name,
        Description = $"{name} 描述",
        Steps = [],
        Tags = tags,
    };

    [Fact]
    public void SkillTagVocabulary_Build_OrdersByCountThenTagAndListsSkillNames() {
        var skills = new[] {
            CreateTaggedSkill("docx", "Office", "DOCX", "word"),
            CreateTaggedSkill("xlsx", "office", "xlsx"),
            CreateTaggedSkill("pdf", "office", "pdf"),
        };

        var vocabulary = SkillTagVocabulary.Build(skills);

        vocabulary[0].Tag.Should().Be("office");
        vocabulary[0].Count.Should().Be(3);
        vocabulary[0].SkillNames.Should().Equal("docx", "pdf", "xlsx");
        vocabulary.Select(v => v.Tag).Should().Equal("office", "docx", "pdf", "word", "xlsx");
    }

    [Fact]
    public void SkillTagVocabulary_Filter_RequiresAllTagsAndIgnoresCase() {
        var skills = new[] {
            CreateTaggedSkill("docx", "office", "docx"),
            CreateTaggedSkill("pdf", "office", "pdf"),
            CreateTaggedSkill("clean", "meta"),
        };

        SkillTagVocabulary.Filter(skills, ["OFFICE", "pdf"]).Select(s => s.Name).Should().Equal("pdf");
        SkillTagVocabulary.Filter(skills, ["office"]).Select(s => s.Name).Should().Equal("docx", "pdf");
        SkillTagVocabulary.Filter(skills, []).Should().HaveCount(3);
        SkillTagVocabulary.Filter(skills, ["office", "meta"]).Should().BeEmpty();
    }

    [Fact]
    public void SkillTagVocabulary_Suggest_ReturnsClosestTag() {
        SkillTagVocabulary.Suggest("offce", ["office", "docx", "pdf"], max: 3)
            .Should().Contain("office").And.NotContain("pdf");
        SkillTagVocabulary.Suggest("zzzzzz", ["office", "docx"], max: 3).Should().BeEmpty();
    }

    [Fact]
    public void SkillTagVocabulary_BuildSearchText_IncludesBadgeDescriptionAndTags() {
        var text = SkillTagVocabulary.BuildSearchText("内置", "创建 Excel 表格", ["office", "XLSX", "excel"]);

        text.Should().Contain("内置");
        text.Should().Contain("Excel");
        text.Should().Contain("excel");
        text.Should().Contain("xlsx");
        SkillTagVocabulary.BuildSearchText("自定义命令", null, null).Should().Be("自定义命令");
    }

    [Fact]
    public void SkillPager_Slice_ComputesPagesAndBounds() {
        var items = Enumerable.Range(1, 45).ToList();

        var first = SkillPager.Slice(items, 1, 20);
        first.Items.Should().HaveCount(20);
        first.TotalPages.Should().Be(3);
        first.HasNext.Should().BeTrue();
        first.HasPrevious.Should().BeFalse();

        var last = SkillPager.Slice(items, 3, 20);
        last.Items.Should().Equal(41, 42, 43, 44, 45);
        last.HasNext.Should().BeFalse();
        last.HasPrevious.Should().BeTrue();

        var outOfRange = SkillPager.Slice(items, 9, 20);
        outOfRange.Items.Should().BeEmpty();
        outOfRange.TotalPages.Should().Be(3);
        outOfRange.HasNext.Should().BeFalse();

        SkillPager.IsValidPageSize(1).Should().BeTrue();
        SkillPager.IsValidPageSize(SkillPager.MaxPageSize).Should().BeTrue();
        SkillPager.IsValidPageSize(0).Should().BeFalse();
        SkillPager.IsValidPageSize(SkillPager.MaxPageSize + 1).Should().BeFalse();
    }

    [Fact]
    public void SkillTagVocabulary_FormatSkillNames_TruncatesBeyondMax() {
        SkillTagVocabulary.FormatSkillNames(["a", "b", "c"], maxNames: 5).Should().Be("a、b、c");
        SkillTagVocabulary.FormatSkillNames(["s1", "s2", "s3", "s4", "s5", "s6"], maxNames: 5)
            .Should().Be("s1、s2、s3、s4、s5… 等 6 个");
    }

    [Fact]
    public void SkillTagVocabulary_MatchesSearch_RequiresAllTokensCaseInsensitive() {
        var text = "xlsx Excel 表格 office xlsx";
        SkillTagVocabulary.MatchesSearch(text, "excel").Should().BeTrue();
        SkillTagVocabulary.MatchesSearch(text, "Excel office").Should().BeTrue("多词按空白切分后 AND");
        SkillTagVocabulary.MatchesSearch(text, "excel pdf").Should().BeFalse();
        SkillTagVocabulary.MatchesSearch(text, "  ").Should().BeTrue();
    }

    [Fact]
    public void SkillTagVocabulary_FindMergeSuggestions_DetectsTypoAndWritingVariants() {
        var vocabulary = new[] {
            new SkillTagCount { Tag = "office", Count = 4, SkillNames = ["a", "b", "c", "d"] },
            new SkillTagCount { Tag = "offic", Count = 1, SkillNames = ["e"] },
            new SkillTagCount { Tag = "web-dev", Count = 1, SkillNames = ["f"] },
            new SkillTagCount { Tag = "webdev", Count = 1, SkillNames = ["g"] },
            new SkillTagCount { Tag = "docs", Count = 1, SkillNames = ["h"] },
            new SkillTagCount { Tag = "doc", Count = 2, SkillNames = ["i", "j"] },
            new SkillTagCount { Tag = "xlsx", Count = 3, SkillNames = ["k", "l", "m"] },
            new SkillTagCount { Tag = "xls", Count = 1, SkillNames = ["n"] },
        };

        var suggestions = SkillTagVocabulary.FindMergeSuggestions(vocabulary);

        suggestions.Should().Contain(s => s.PreferredTag == "office" && s.RedundantTag == "offic" && s.Reason.Contains("拼写相近", StringComparison.Ordinal));
        suggestions.Should().Contain(s => s.PreferredTag == "web-dev" && s.RedundantTag == "webdev" && s.Reason.Contains("写法差异", StringComparison.Ordinal));
        suggestions.Should().Contain(s => s.PreferredTag == "doc" && s.RedundantTag == "docs" && s.Reason.Contains("写法差异", StringComparison.Ordinal));
        suggestions.Should().NotContain(s => s.PreferredTag.Contains("xlsx", StringComparison.Ordinal) || s.RedundantTag.Contains("xlsx", StringComparison.Ordinal),
            "不同标签（xlsx 与 xls）不应被误判为重复");
        suggestions.Should().OnlyContain(s => s.RedundantTag != s.PreferredTag);
        var preferredCounts = suggestions.Select(s => vocabulary.First(v => v.Tag == s.PreferredTag).Count).ToList();
        preferredCounts.Should().BeInDescendingOrder();
    }

    [Fact]
    public void SkillTagVocabulary_BuildGuidanceLines_IncludesCompactVocabularyAndWritingRule() {
        var skills = new[] {
            CreateTaggedSkill("docx", "office", "docx"),
            CreateTaggedSkill("xlsx", "office", "xlsx"),
        };

        var lines = SkillTagVocabulary.BuildGuidanceLines(skills);

        lines.Should().HaveCount(2);
        lines[0].Should().Contain("office(2)").And.Contain("docx(1)");
        lines[1].Should().Be(SkillTagVocabulary.TagWritingGuidance);
        SkillTagVocabulary.BuildGuidanceLines(Array.Empty<SkillDefinition>()).Should().BeEmpty();
    }

    [Fact]
    public void SkillTagVocabulary_BuildSkillSearchText_IncludesNameDescriptionAndTags() {
        var skill = CreateTaggedSkill("xlsx", "office", "Excel");
        skill = skill with { Description = "创建 Excel 表格" };

        var text = SkillTagVocabulary.BuildSkillSearchText(skill);

        text.Should().Contain("xlsx").And.Contain("创建 Excel 表格").And.Contain("excel");
        SkillTagVocabulary.MatchesSearch(text, "excel xlsx").Should().BeTrue();
    }
}
