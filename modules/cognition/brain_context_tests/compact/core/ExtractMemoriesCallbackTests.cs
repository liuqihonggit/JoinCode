namespace Brain.Tests.Context.Compact;

[Collection("EnvFlags")]
public sealed class ExtractMemoriesCallbackTests {
    private static Testing.Common.Services.InMemoryFileSystem CreateFileSystem() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        fs.CreateDirectory("/test/project/.jcc/memory");
        return fs;
    }

    private static ExtractMemoriesCallback CreateCallback(
        Testing.Common.Services.InMemoryFileSystem fs,
        IForkSubAgentManager? forkManager = null) {
        return new ExtractMemoriesCallback(fs, forkManager);
    }

    private static PostSamplingContext CreateContext(string? querySource = "repl_main_thread", SessionId? sessionId = null) {
        sessionId ??= SessionId.From("test-session");
        return new PostSamplingContext {
            EstimatedTokenCount = 5000,
            ToolCallsSinceLastExtraction = 0,
            QuerySource = querySource,
            SessionId = sessionId,
            CancellationToken = CancellationToken.None
        };
    }

    [Fact]
    public async Task OnPostSamplingAsync_NonReplSource_DoesNothing() {
        var fs = CreateFileSystem();
        var forkMock = new Mock<IForkSubAgentManager>();
        await using var callback = CreateCallback(fs, forkMock.Object);

        var context = CreateContext(querySource: "sdk");
        await callback.OnPostSamplingAsync(context).ConfigureAwait(true);

        forkMock.Verify(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OnPostSamplingAsync_WithoutForkManager_DoesNotThrow() {
        var fs = CreateFileSystem();
        await using var callback = CreateCallback(fs, forkManager: null);

        var context = CreateContext();
        var act = async () => await callback.OnPostSamplingAsync(context).ConfigureAwait(true);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void BuildExtractAutoOnlyPrompt_DoesNotThrow() {
        try {
            var result = ExtractMemoriesSection.BuildExtractAutoOnlyPrompt(5, "");
            result.Should().NotBeNullOrEmpty();
        } catch (Exception ex) {
            throw new InvalidOperationException($"BuildExtractAutoOnlyPrompt failed: {ex.GetType().Name}: {ex.Message}", ex);
        }
    }

    [Fact]
    public async Task OnPostSamplingAsync_WithForkManager_CallsForkAsync() {
        var fs = CreateFileSystem();
        var forkMock = new Mock<IForkSubAgentManager>();
        forkMock.Setup(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForkResult { ForkId = ForkId.From("fork-1"), State = ForkState.Completed });

        await using var callback = CreateCallback(fs, forkMock.Object);
        var context = CreateContext();

        try {
            await callback.OnPostSamplingAsync(context).ConfigureAwait(true);
        } catch (Exception ex) {
            throw new InvalidOperationException($"ExtractMemoriesCallback threw: {ex.Message}", ex);
        }

        forkMock.Verify(f => f.ForkAsync(
            It.Is<ForkOptions>(o => o.TaskDescription.Contains("memory_topic_write", StringComparison.Ordinal)
                && o.AllowedTools.SequenceEqual(new[] { MemoryToolNameEnumConstants.MemoryTopicWrite, MemoryToolNameEnumConstants.MemoryTopicArchive })),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void BuildMetaMemoryUpdatePrompt_ContainsMetaPathBudgetAndWriteTool() {
        var prompt = ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt(5, "existing-meta", 40000);

        prompt.Should().Contain(".jcc/MEMORY.md");
        prompt.Should().Contain(MemoryToolNameEnumConstants.MemoryMetaWrite);
        prompt.Should().Contain("40000");
        prompt.Should().Contain("existing-meta");
    }

    [Fact]
    public async Task OnPostSamplingAsync_TopicMemoryMode_InjectsIndexAndTopicTools() {
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "1");
        try {
            var fs = CreateFileSystem();
            fs.WriteAllText(MetaMemoryContract.ResolveIndexPath(fs.GetCurrentDirectory()),
                "- [既有结论](existing_rule.md) - 固定预算 40000 字符");
            fs.WriteAllText(MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "existing_rule"),
                "---\nname: 既有结论\n---\n正文");

            var forkMock = new Mock<IForkSubAgentManager>();
            ForkOptions? captured = null;
            forkMock.Setup(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()))
                .Callback<ForkOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(new ForkResult { ForkId = ForkId.From("fork-1"), State = ForkState.Completed });

            await using var callback = CreateCallback(fs, forkMock.Object);
            await callback.OnPostSamplingAsync(CreateContext()).ConfigureAwait(true);

            captured.Should().NotBeNull();
            captured!.TaskDescription.Should().Contain(".jcc/memory/MEMORY.md");
            captured.TaskDescription.Should().Contain("既有结论");
            captured.TaskDescription.Should().Contain("existing_rule.md");
            captured.TaskDescription.Should().Contain(MemoryToolNameEnumConstants.MemoryTopicWrite);
            captured.TaskDescription.Should().Contain(MemoryToolNameEnumConstants.MemoryTopicArchive);
            captured.AllowedTools.Should().Equal(MemoryToolNameEnumConstants.MemoryTopicWrite, MemoryToolNameEnumConstants.MemoryTopicArchive);
            captured.UseExactTools.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
        }
    }

    [Fact]
    public async Task OnPostSamplingAsync_FlatMetaMode_ReadsCanonicalMetaAndPassesPromptToFork() {
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
        try {
            var fs = CreateFileSystem();
            var metaPath = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());
            fs.WriteAllText(metaPath, "既有结论：固定预算 40000 字符");

            var forkMock = new Mock<IForkSubAgentManager>();
            ForkOptions? captured = null;
            forkMock.Setup(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()))
                .Callback<ForkOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(new ForkResult { ForkId = ForkId.From("fork-1"), State = ForkState.Completed });

            await using var callback = CreateCallback(fs, forkMock.Object);
            await callback.OnPostSamplingAsync(CreateContext()).ConfigureAwait(true);

            captured.Should().NotBeNull();
            captured!.TaskDescription.Should().Contain("既有结论：固定预算 40000 字符");
            captured.TaskDescription.Should().Contain(".jcc/MEMORY.md");
            captured.TaskDescription.Should().Contain("memory_meta_write");
            captured.AllowedTools.Should().ContainSingle().Which.Should().Be(MemoryToolNameEnumConstants.MemoryMetaWrite);
            captured.UseExactTools.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
        }
    }

    [Fact]
    public async Task OnPostSamplingAsync_ForkFailure_DoesNotThrow() {
        var fs = CreateFileSystem();
        var forkMock = new Mock<IForkSubAgentManager>();
        forkMock.Setup(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Fork failed"));

        await using var callback = CreateCallback(fs, forkMock.Object);
        var context = CreateContext();
        var act = async () => await callback.OnPostSamplingAsync(context).ConfigureAwait(true);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task OnPostSamplingAsync_WithExistingMemoryFiles_ScansDirectory() {
        var fs = CreateFileSystem();
        await fs.WriteAllTextAsync(MetaMemoryContract.ResolveTopicPath(fs.GetCurrentDirectory(), "user_role"), "# User Role\nDeveloper").ConfigureAwait(true);

        var forkMock = new Mock<IForkSubAgentManager>();
        forkMock.Setup(f => f.ForkAsync(It.IsAny<ForkOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForkResult { ForkId = ForkId.From("fork-1"), State = ForkState.Completed });

        await using var callback = CreateCallback(fs, forkMock.Object);
        var context = CreateContext();
        await callback.OnPostSamplingAsync(context).ConfigureAwait(true);

        forkMock.Verify(f => f.ForkAsync(
            It.Is<ForkOptions>(o => o.SystemPrompt != null && o.TaskDescription.Contains("memory_topic_write", StringComparison.Ordinal)
                && o.TaskDescription.Contains("user_role.md", StringComparison.Ordinal)),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}