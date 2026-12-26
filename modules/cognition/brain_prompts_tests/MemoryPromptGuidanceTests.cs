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
        content.Should().Contain("## 写项目记忆（索引 + 主题）");
        content.Should().Contain("只记不可从代码、git 或现状推导");
        content.Should().Contain("不记用户语气");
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
        prompt.Should().Contain("用户的语气、情绪、态度或说话方式");
    }

    [Fact]
    public void ExtractMemoriesPrompt_MetaAndTopic_ForbidUserTone() {
        var meta = ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt(5, string.Empty, 40000);
        var topic = ExtractMemoriesSection.BuildTopicMemoryUpdatePrompt(5, string.Empty, 40000, string.Empty);

        meta.Should().Contain("用户的语气/情绪/态度/说话方式");
        topic.Should().Contain("用户的语气/情绪/态度/说话方式");
    }

    [Fact]
    public async Task ProviderSections_KeepSnapshotScope_OutsideGetSectionsEnumeration() {
        var fs = new global::Testing.Common.Services.InMemoryFileSystem();
        await using var provider = new DefaultSystemPromptProvider(fs, new SystemPromptProviderOptions { FileSystem = fs });

        var memorySection = provider.GetSections().Single(section => section.Name == "memory");
        var content = await memorySection.ComputeValueTaskAsync();

        content.Should().NotBeNull();
        content.Should().Contain("## 写项目记忆（索引 + 主题）");
        content.Should().Contain("不要无条件信任记忆");
    }

    [Fact]
    public async Task MemorySection_TopicLayersEnabled_InjectsIndexOnlyAndGuidesTopicTools() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        var prevLines = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES");
        var prevBytes = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_SOFT_MAX_BYTES");
        try {
            SetEnv("JCC_META_MEMORY", "1");
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", "1");
            SetEnv("JCC_PARAM_META_MEMORY_MAX_CHARS", null);
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES", null);
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_BYTES", null);
            var fs = new global::Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/topic-memory-cwd");
            var cwd = fs.GetCurrentDirectory();
            var indexText = "- [规则A](rule_a.md) - 索引摘要A";
            var index = MetaMemoryContract.ResolveIndexPath(cwd);
            if (!fs.DirectoryExists(MetaMemoryContract.ResolveMemoryDirectory(cwd)))
                fs.CreateDirectory(MetaMemoryContract.ResolveMemoryDirectory(cwd));
            await fs.WriteAllTextAsync(index, indexText, new UTF8Encoding(false));
            var topic = MetaMemoryContract.ResolveTopicPath(cwd, "rule_a");
            await fs.WriteAllTextAsync(topic, "TOPIC-BODY-ONLY-MARKER", new UTF8Encoding(false));
            var options = new SystemPromptProviderOptions { FileSystem = fs };
            using var scope = PromptConfigSnapshot.EnterScope(options);

            var content = await MemorySection.GetContentAsync();

            content.Should().NotBeNull();
            content.Should().Contain("<memory_index path=\".jcc/memory/MEMORY.md\"");
            content.Should().Contain($"used_chars=\"{MetaMemoryContract.CountChars(indexText)}\"");
            content.Should().Contain("max_chars=\"40000\"");
            content.Should().Contain("lines=\"1\"");
            content.Should().Contain("soft_exceeded=\"false\"");
            content.Should().Contain("over_budget=\"false\"");
            content.Should().Contain(indexText);
            content.Should().NotContain("TOPIC-BODY-ONLY-MARKER");
            content.Should().Contain(MemoryToolNameEnumConstants.MemoryTopicWrite);
            content.Should().Contain(MemoryToolNameEnumConstants.MemoryTopicArchive);
            content.Should().Contain("位于 AGENTS.md 之后");
            content.Should().NotContain("## 写元记忆");
        } finally {
            SetEnv("JCC_META_MEMORY", prevFlag);
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
            SetEnv("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES", prevLines);
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_BYTES", prevBytes);
        }
    }

    [Fact]
    public async Task MemorySection_TopicLayers_SoftLimitWarnsAndLegacyFallsBack() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        var prevLines = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES");
        try {
            SetEnv("JCC_META_MEMORY", "1");
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", "1");
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES", "1");
            var fs = new global::Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/topic-memory-soft");
            var cwd = fs.GetCurrentDirectory();
            var dir = MetaMemoryContract.ResolveMemoryDirectory(cwd);
            if (!fs.DirectoryExists(dir)) fs.CreateDirectory(dir);
            await fs.WriteAllTextAsync(MetaMemoryContract.ResolveIndexPath(cwd),
                "- [A](a.md) - 摘要A\n- [B](b.md) - 摘要B", new UTF8Encoding(false));
            var options = new SystemPromptProviderOptions { FileSystem = fs };
            using var scope = PromptConfigSnapshot.EnterScope(options);

            var content = await MemorySection.GetContentAsync();

            content.Should().Contain("soft_exceeded=\"true\"");
            content.Should().Contain("记忆索引软提醒");
            content.Should().Contain("超过建议上限 1 行");

            var legacyFs = new global::Testing.Common.Services.InMemoryFileSystem();
            legacyFs.SetCurrentDirectory("/test/topic-memory-legacy");
            await legacyFs.WriteAllTextAsync(MetaMemoryContract.ResolvePath(legacyFs.GetCurrentDirectory()), "旧扁平正文", new UTF8Encoding(false));
            var legacyOptions = new SystemPromptProviderOptions { FileSystem = legacyFs };
            using var legacyScope = PromptConfigSnapshot.EnterScope(legacyOptions);
            var legacyContent = await MemorySection.GetContentAsync();
            legacyContent.Should().Contain("<memory_index path=\".jcc/MEMORY.md\"");
            legacyContent.Should().Contain("旧扁平正文");
            legacyContent.Should().Contain("当前读取的是旧版扁平 .jcc/MEMORY.md");
        } finally {
            SetEnv("JCC_META_MEMORY", prevFlag);
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
            SetEnv("JCC_PARAM_META_MEMORY_SOFT_MAX_LINES", prevLines);
        }
    }

    [Fact]
    public async Task MemorySection_TopicLayers_OverBudget_TruncatesAndWarns() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        try {
            SetEnv("JCC_META_MEMORY", "1");
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", "1");
            SetEnv("JCC_PARAM_META_MEMORY_MAX_CHARS", "8");
            var fs = new global::Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/topic-memory-over");
            var cwd = fs.GetCurrentDirectory();
            var dir = MetaMemoryContract.ResolveMemoryDirectory(cwd);
            if (!fs.DirectoryExists(dir)) fs.CreateDirectory(dir);
            await fs.WriteAllTextAsync(MetaMemoryContract.ResolveIndexPath(cwd), "超过预算的索引内容", new UTF8Encoding(false));
            var options = new SystemPromptProviderOptions { FileSystem = fs };
            using var scope = PromptConfigSnapshot.EnterScope(options);

            var content = await MemorySection.GetContentAsync();

            content.Should().Contain("over_budget=\"true\"");
            content.Should().Contain("记忆索引超出固定预算");
            content.Should().Contain("max_chars=\"8\"");
        } finally {
            SetEnv("JCC_META_MEMORY", prevFlag);
            SetEnv("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
            SetEnv("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
        }
    }

    private static void SetEnv(string name, string? value) => Environment.SetEnvironmentVariable(name, value);

    [Fact]
    public async Task MemorySection_MetaMemoryEnabled_InjectsBudgetHeaderAndWriteToolGuidance() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY", "1");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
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
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
            Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
        }
    }

    [Fact]
    public async Task MemorySection_MetaMemoryOverBudget_TruncatesAndWarns() {
        var prevFlag = Environment.GetEnvironmentVariable("JCC_META_MEMORY");
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        var prevParam = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY", "1");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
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
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
            Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", prevParam);
        }
    }
}