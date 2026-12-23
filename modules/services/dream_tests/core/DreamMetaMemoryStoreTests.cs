namespace Dream.Tests;

public sealed class DreamMetaMemoryStoreTests {
    private static InMemoryFileSystem CreateFileSystem() {
        var fs = new InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }

    [Fact]
    public async Task TryPersistAsync_WithinBudget_WritesCanonicalMetaMemory() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };

        var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, "合并后的元记忆正文").ConfigureAwait(true);

        result.Success.Should().BeTrue();
        var expected = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
        result.Path.Should().Be(expected);
        fs.FileExists(expected).Should().BeTrue();
        (await fs.ReadAllTextAsync(expected).ConfigureAwait(true)).Should().Be("合并后的元记忆正文");
    }

    [Fact]
    public async Task TryPersistAsync_OverBudget_RejectsAndKeepsExistingFile() {
        var fs = CreateFileSystem();
        var config = new AutoDreamConfig { ProjectDir = fs.GetCurrentDirectory() };
        var path = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
        var dir = Path.GetDirectoryName(path)!;
        fs.CreateDirectory(dir);
        fs.WriteAllText(path, "旧内容");

        var oversize = new string('x', MetaMemoryContract.GetMaxChars() + 1);
        var result = await DreamMetaMemoryStore.TryPersistAsync(fs, config, oversize).ConfigureAwait(true);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("超出");
        (await fs.ReadAllTextAsync(path).ConfigureAwait(true)).Should().Be("旧内容");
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
    public async Task Pipeline_MetaMemoryMode_PersistsResultToCanonicalFile() {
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

        var ctx = new DreamContext { Request = new DreamRequest(), SessionIds = ["s1"], TaskId = "t1" };
        await pipeline.ExecuteAsync(ctx, CancellationToken.None).ConfigureAwait(true);

        ctx.Result.Should().NotBeNull();
        ctx.Result!.IsSuccess.Should().BeTrue();
        ctx.Result.Content.Should().Be("整合结果正文");
        var expected = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
        fs.FileExists(expected).Should().BeTrue();
        (await fs.ReadAllTextAsync(expected).ConfigureAwait(true)).Should().Be("整合结果正文");
    }
}