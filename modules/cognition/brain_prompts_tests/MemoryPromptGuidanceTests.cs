namespace Core.Tests.Prompts;

/// <summary>记忆提示词纪律契约：可推导不写、踩坑写当前条件、不无条件信任记忆、两次才记录。</summary>
[Trait("Category", "Unit")]
public class MemoryPromptGuidanceTests {
    [Fact]
    public async Task MemorySection_ContainsRecordingAndTrustConstraints() {
        var options = new SystemPromptProviderOptions {
            FileSystem = new global::Testing.Common.Services.InMemoryFileSystem(),
        };
        using var scope = PromptConfigSnapshot.EnterScope(options);

        var content = await MemorySection.GetContentAsync();

        content.Should().NotBeNull();
        content.Should().Contain("<memory_context>");
        content.Should().Contain("</memory_context>");
        content.Should().Contain("## 写元记忆");
        content.Should().Contain("只记不可从代码、git 或现状推导");
        content.Should().Contain("踩坑记录写清当前条件");
        content.Should().Contain("不要无条件信任记忆");
    }

    [Fact]
    public void ExtractMemoriesPrompt_ContainsConditionAndTwoStrikeConstraints() {
        var prompt = ExtractMemoriesSection.BuildExtractAutoOnlyPrompt(5, string.Empty, skipIndex: true);

        prompt.Should().Contain("可推导的一律不写");
        prompt.Should().Contain("当前条件");
        prompt.Should().Contain("出现两次以上");
        prompt.Should().Contain("性能优化结论");
    }

    [Fact]
    public async Task ProviderSections_KeepSnapshotScope_OutsideGetSectionsEnumeration() {
        var fs = new global::Testing.Common.Services.InMemoryFileSystem();
        await using var provider = new DefaultSystemPromptProvider(fs, new SystemPromptProviderOptions { FileSystem = fs });

        var memorySection = provider.GetSections().Single(section => section.Name == "memory");
        var content = await memorySection.ComputeValueTaskAsync();

        content.Should().NotBeNull();
        content.Should().Contain("## 写元记忆");
        content.Should().Contain("不要无条件信任记忆");
    }

    [Fact]
    public async Task MemorySection_MetaMemoryEnabled_InjectsBudgetHeaderAndWriteToolGuidance() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY", "1");
        Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", null);
        try {
            var fs = new global::Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/meta-memory-cwd");
            var contentText = "元记忆规则A";
            var path = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
            await fs.WriteAllTextAsync(path, contentText, new UTF8Encoding(false));
            var options = new SystemPromptProviderOptions { FileSystem = fs };
            using var scope = PromptConfigSnapshot.EnterScope(options);

            var content = await MemorySection.GetContentAsync();

            content.Should().NotBeNull();
            content.Should().Contain($"used_chars=\"{MetaMemoryContract.CountChars(contentText)}\"");
            content.Should().Contain("max_chars=\"40000\"");
            content.Should().Contain("over_budget=\"false\"");
            content.Should().Contain(contentText);
            content.Should().Contain(MemoryToolNameEnumConstants.MemoryMetaWrite);
            content.Should().Contain("位于 AGENTS.md 之后");
            content.Should().NotContain("## 写记忆\n");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY", prevFlag);
            Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
        }
    }

    [Fact]
    public async Task MemorySection_MetaMemoryOverBudget_TruncatesAndWarns() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY", "1");
        Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", "8");
        try {
            var fs = new global::Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/meta-memory-over");
            var path = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
            await fs.WriteAllTextAsync(path, "超过预算的元记忆内容", new UTF8Encoding(false));
            var options = new SystemPromptProviderOptions { FileSystem = fs };
            using var scope = PromptConfigSnapshot.EnterScope(options);

            var content = await MemorySection.GetContentAsync();

            content.Should().NotBeNull();
            content.Should().Contain("over_budget=\"true\"");
            content.Should().Contain("元记忆超出固定预算");
            content.Should().Contain("max_chars=\"8\"");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY", prevFlag);
            Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
        }
    }
}