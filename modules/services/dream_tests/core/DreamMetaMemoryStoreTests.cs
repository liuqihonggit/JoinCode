namespace Dream.Tests;

[Collection("EnvFlags")]
public sealed class DreamMetaMemoryStoreTests {
    private static InMemoryFileSystem CreateFileSystem() {
        var fs = new InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }

    [Fact]
    public async Task TryPersistAsync_WithinBudget_WritesDreamTopicAndRebuildsIndex() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };

        var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, "合并后的主题正文").ConfigureAwait(true);

        result.Success.Should().BeTrue();
        var expectedTopic = MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "dream-digest");
        var expectedIndex = MetaMemoryContract.ResolveIndexPath(fs.GetCurrentDirectory());
        result.Path.Should().Be(expectedTopic);
        fs.FileExists(expectedTopic).Should().BeTrue();
        fs.FileExists(expectedIndex).Should().BeTrue();
        var topicText = await fs.ReadAllTextAsync(expectedTopic).ConfigureAwait(true);
        topicText.Should().Contain("合并后的主题正文");
        topicText.Should().Contain("name: Dream 整合摘要");
        var indexText = await fs.ReadAllTextAsync(expectedIndex).ConfigureAwait(true);
        indexText.Should().Contain("[Dream 整合摘要](dream-digest.md)");
    }

    [Fact]
    public async Task TryPersistAsync_TopicLayersOff_WritesFlatMetaFile() {
        var prev = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
        try {
            var fs = CreateFileSystem();
            var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };

            var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, "合并后的元记忆正文").ConfigureAwait(true);

            result.Success.Should().BeTrue();
            var expected = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
            result.Path.Should().Be(expected);
            fs.FileExists(expected).Should().BeTrue();
            (await fs.ReadAllTextAsync(expected).ConfigureAwait(true)).Should().Be("合并后的元记忆正文");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prev);
        }
    }

    [Fact]
    public async Task TryPersistAsync_OverBudget_RejectsAndKeepsExistingFlatFile() {
        var prev = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
        try {
            var fs = CreateFileSystem();
            var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };
            var path = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
            var dir = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("路径缺少目录部分");
            fs.CreateDirectory(dir);
            fs.WriteAllText(path, "旧内容");

            var oversize = new string('x', MetaMemoryContract.GetMaxChars() + 1);
            var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, oversize).ConfigureAwait(true);

            result.Success.Should().BeFalse();
            result.Message.Should().Contain("超出");
            (await fs.ReadAllTextAsync(path).ConfigureAwait(true)).Should().Be("旧内容");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prev);
        }
    }

    [Fact]
    public async Task TryPersistAsync_TopicMode_OverBudget_RejectsWithoutTouchingIndex() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };
        var index = MetaMemoryContract.ResolveIndexPath(fs.GetCurrentDirectory());
        var dir = MetaMemoryContract.ResolveMemoryDirectory(fs.GetCurrentDirectory());
        fs.CreateDirectory(dir);
        fs.WriteAllText(index, "- [已有](old.md) - 已有摘要");

        var oversize = new string('x', MetaMemoryContract.GetMaxChars() + 1);
        var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, oversize).ConfigureAwait(true);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("超出");
        (await fs.ReadAllTextAsync(index).ConfigureAwait(true)).Should().Be("- [已有](old.md) - 已有摘要");
        fs.FileExists(MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "dream-digest")).Should().BeFalse();
    }

    [Fact]
    public void BuildMetaMemoryPrompts_ContainsCurrentContentAndBudget() {
        var (system, user) = ConsolidationPrompt.BuildMetaMemoryPrompts("现有元记忆", 40000, "用户提到关键约束", 2);

        system.Should().Contain("现有元记忆");
        system.Should().Contain("40000");
        user.Should().Contain("用户提到关键约束");
        user.Should().Contain("2 个会话");
    }

    [Fact]
    public void BuildTopicMemoryPrompts_ContainsDigestInstructionAndBudget() {
        var (system, user) = ConsolidationPrompt.BuildTopicMemoryPrompts("现有索引与主题", 40000, "用户提到关键约束", 2);

        system.Should().Contain("dream-digest.md");
        system.Should().Contain("现有索引与主题");
        system.Should().Contain("40000");
        user.Should().Contain("主题正文");
        user.Should().Contain("用户提到关键约束");
    }

    [Fact]
    public async Task BuildPromptsAsync_TopicMode_IncludesIndexAndTopicBodies() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };
        var dir = MetaMemoryContract.ResolveMemoryDirectory(fs.GetCurrentDirectory());
        fs.CreateDirectory(dir);
        fs.WriteAllText(MetaMemoryContract.ResolveIndexPath(fs.GetCurrentDirectory()), "- [规则](rule.md) - 摘要");
        fs.WriteAllText(MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "rule"), "---\nname: 规则\n---\n主题正文内容");

        var prompts = await DreamMetaMemoryStore.BuildPromptsAsync(fs, config, Array.Empty<string>()).ConfigureAwait(true);

        prompts.SystemPrompt.Should().Contain("- [规则](rule.md) - 摘要");
        prompts.SystemPrompt.Should().Contain("主题正文内容");
        prompts.SystemPrompt.Should().Contain("dream-digest.md");
    }

    [Fact]
    public async Task Pipeline_MetaMemoryMode_PersistsResultAsTopicAndIndex() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory(), Enabled = true, MinHours = 1, MinSessions = 1 };
        var registry = new InMemoryDreamTaskRegistry();
        var chatClient = new Mock<IChatCompletionClient>();
        chatClient.Setup(c => c.GetCompletionAsync(It.IsAny<MessageList>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("整合结果正文");

        var pipeline = new PipelineBuilder<DreamContext>()
            .WithShortCircuit(ctx => ctx.Result is not null)
            .Use(new DreamPromptBuildMiddleware(fs, config))
            .Use(new DreamLlmConsolidateMiddleware(chatClient.Object))
            .Use(new DreamRecordTurnMiddleware(registry, fs, config))
            .Build();

        var ctx = new DreamContext { Request = new DreamRequest(), SessionIds = ["s1"], TaskId = TaskId.From("t1") };
        await pipeline.ExecuteAsync(ctx, CancellationToken.None).ConfigureAwait(true);

        ctx.Result.Should().NotBeNull();
        ctx.Result!.IsSuccess.Should().BeTrue();
        ctx.Result.Content.Should().Be("整合结果正文");
        var expectedTopic = MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "dream-digest");
        var expectedIndex = MetaMemoryContract.ResolveIndexPath(fs.GetCurrentDirectory());
        fs.FileExists(expectedTopic).Should().BeTrue();
        (await fs.ReadAllTextAsync(expectedTopic).ConfigureAwait(true)).Should().Contain("整合结果正文");
        (await fs.ReadAllTextAsync(expectedIndex).ConfigureAwait(true)).Should().Contain("dream-digest.md");
    }
}