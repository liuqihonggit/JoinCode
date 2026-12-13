
namespace Core.Tests.Memdir;

public sealed class MemoryScannerTests {
    private readonly IO.FileSystem.InMemoryFileSystem _fs = new();
    private readonly Mock<IMemoryPaths> _pathsMock = new();

    private MemoryScanner CreateSut() => new(_fs, _pathsMock.Object);

    private static string MemoryJson(MemoryEntry entry) {
        return JsonSerializer.Serialize(entry, MemdirJsonContext.Default.MemoryEntry);
    }

    [Fact]
    public async Task ScanDirectoryAsync_NonExistentDirectory_ReturnsEmpty() {
        await using var sut = CreateSut();

        var result = await sut.ScanDirectoryAsync("/does/not/exist").ConfigureAwait(true);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ScanDirectoryAsync_ValidJsonFiles_ReturnsMemories() {
        await using var sut = CreateSut();
        var entry = MemoryEntry.Create(MemoryType.User, "hello world", now: DateTime.UtcNow) with { Id = "abc" };
        await _fs.WriteAllText("/mem/user/abc.json", MemoryJson(entry));

        var result = await sut.ScanDirectoryAsync("/mem/user").ConfigureAwait(true);

        result.Should().ContainSingle(m => m.Id == "abc" && m.Type == MemoryType.User && m.Content == "hello world");
    }

    [Fact]
    public async Task ScanDirectoryAsync_InvalidJson_IsIgnoredAndReturnsEmpty() {
        await using var sut = CreateSut();
        await _fs.WriteAllText("/mem/user/bad.json", "not json");

        var result = await sut.ScanDirectoryAsync("/mem/user").ConfigureAwait(true);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ScanDirectoryAsync_IdMismatch_ReturnsMemory() {
        await using var sut = CreateSut();
        var entry = MemoryEntry.Create(MemoryType.User, "content", now: DateTime.UtcNow) with { Id = "realid" };
        await _fs.WriteAllText("/mem/user/wrongname.json", MemoryJson(entry));

        var result = await sut.ScanDirectoryAsync("/mem/user").ConfigureAwait(true);

        result.Should().ContainSingle(m => m.Id == "realid");
    }

    [Fact]
    public async Task ScanByTypeAsync_UsesMemoryPathsDirectory() {
        await using var sut = CreateSut();
        _pathsMock.Setup(p => p.GetMemoryDirectoryByType(MemoryType.Project, null)).Returns("/mem/project");
        var entry = MemoryEntry.Create(MemoryType.Project, "project memory", now: DateTime.UtcNow) with { Id = "p1" };
        await _fs.WriteAllText("/mem/project/p1.json", MemoryJson(entry));

        var result = await sut.ScanByTypeAsync(MemoryType.Project).ConfigureAwait(true);

        result.Should().ContainSingle(m => m.Type == MemoryType.Project);
    }

    [Fact]
    public async Task ScanAllAsync_ScansAllTypes() {
        await using var sut = CreateSut();
        _pathsMock.Setup(p => p.GetMemoryDirectoryByType(It.IsAny<MemoryType>(), null))
            .Returns<MemoryType, string?>((type, _) => $"/mem/{type.ToString().ToLowerInvariant()}");
        var userEntry = MemoryEntry.Create(MemoryType.User, "user memory", now: DateTime.UtcNow) with { Id = "u1" };
        var refEntry = MemoryEntry.Create(MemoryType.Reference, "reference memory", now: DateTime.UtcNow) with { Id = "r1" };
        await _fs.WriteAllText("/mem/user/u1.json", MemoryJson(userEntry));
        await _fs.WriteAllText("/mem/reference/r1.json", MemoryJson(refEntry));

        var result = await sut.ScanAllAsync().ConfigureAwait(true);

        result.Should().HaveCount(2);
        result.Should().Contain(m => m.Type == MemoryType.User);
        result.Should().Contain(m => m.Type == MemoryType.Reference);
    }

    /// <summary>
    /// 回归：feedback 子目录嵌在用户记忆目录下，User 与 Feedback 两个类型各扫一遍会把同一份记忆收两遍。
    /// </summary>
    [Fact]
    public async Task ScanAllAsync_FeedbackMemory_AppearsOnlyOnce() {
        await using var sut = CreateSut();
        // Moq 后写的 setup 优先：先放通配，再放具体的两条，模拟真实布局 feedback 嵌在用户目录下
        _pathsMock.Setup(p => p.GetMemoryDirectoryByType(It.IsAny<MemoryType>(), It.IsAny<string?>()))
            .Returns<MemoryType, string?>((type, _) => $"/mem/{type.ToString().ToLowerInvariant()}");
        _pathsMock.Setup(p => p.GetMemoryDirectoryByType(MemoryType.User, null)).Returns("/mem/users/default");
        _pathsMock.Setup(p => p.GetMemoryDirectoryByType(MemoryType.Feedback, null)).Returns("/mem/users/default/feedback");
        var fb = MemoryEntry.Create(MemoryType.Feedback, "prefer tabs", now: DateTime.UtcNow) with { Id = "fb-1" };
        await _fs.WriteAllText("/mem/users/default/feedback/fb-1.json", MemoryJson(fb));

        var result = await sut.ScanAllAsync().ConfigureAwait(true);

        result.Should().ContainSingle(m => m.Id == "fb-1", "feedback 记忆只应被 Feedback 类型收一次");
    }

    /// <summary>
    /// 回归：用户记忆目录下有 AssistantDailyLog 写的 daily-logs/{date}.json（{date,entries}），
    /// 每次启动都被当 MemoryEntry 解析并以 Warning + 异常栈刷屏。外来 schema 必须静默跳过。
    /// </summary>
    [Fact]
    public async Task ScanDirectoryAsync_ForeignSchemaFile_IsSkippedWithoutWarning() {
        var logger = new Mock<ILogger<MemoryScanner>>();
        await using var sut = new MemoryScanner(_fs, _pathsMock.Object, logger.Object);
        var entry = MemoryEntry.Create(MemoryType.User, "real memory", now: DateTime.UtcNow) with { Id = "u1" };
        await _fs.WriteAllText("/mem/user/u1.json", MemoryJson(entry));
        await _fs.WriteAllText("/mem/user/daily-logs/2026-12-05.json",
            """{"date":"2026-12-05","entries":[{"timestamp":"2026-12-05T00:00:00Z","content":"x","category":3}]}""");

        var result = await sut.ScanDirectoryAsync("/mem/user").ConfigureAwait(true);

        result.Should().ContainSingle(m => m.Id == "u1");
        logger.Verify(l => l.Log(
            LogLevel.Warning, It.IsAny<EventId>(), It.Is<It.IsAnyType>((_, _) => true), It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    [Fact]
    public async Task BuildIndex_GroupsByTypeTagAndSource() {
        await using var sut = CreateSut();
        var memories = new List<MemoryEntry>
        {
            MemoryEntry.Create(MemoryType.User, "A", title: "A", tags: new[] { "tag1", "tag2" }, source: "src1"),
            MemoryEntry.Create(MemoryType.User, "B", title: "B", tags: new[] { "tag2", "tag3" }),
            MemoryEntry.Create(MemoryType.Project, "C", title: "C", source: "src1")
        };

        var index = sut.BuildIndex(memories);

        index.ByType.Should().ContainKey(MemoryType.User).WhoseValue.Should().HaveCount(2);
        index.ByType.Should().ContainKey(MemoryType.Project).WhoseValue.Should().HaveCount(1);
        index.ByTag.Should().ContainKey("tag2").WhoseValue.Should().HaveCount(2);
        index.BySource.Should().ContainKey("src1").WhoseValue.Should().HaveCount(2);
    }

    [Fact]
    public async Task BuildIndex_FindByType_ReturnsReadOnlyList() {
        await using var sut = CreateSut();
        var memories = new List<MemoryEntry>
        {
            MemoryEntry.Create(MemoryType.Feedback, "feedback memory")
        };

        var index = sut.BuildIndex(memories);

        index.FindByType(MemoryType.Feedback).Should().ContainSingle();
        index.FindByType(MemoryType.User).Should().BeEmpty();
    }

    [Fact]
    public async Task BuildIndex_FindByTag_ReturnsReadOnlyList() {
        await using var sut = CreateSut();
        var memories = new List<MemoryEntry>
        {
            MemoryEntry.Create(MemoryType.User, "tagged", tags: new[] { "important" })
        };

        var index = sut.BuildIndex(memories);

        index.FindByTag("important").Should().ContainSingle();
        index.FindByTag("missing").Should().BeEmpty();
    }

    [Fact]
    public async Task BuildIndex_FindBySource_ReturnsReadOnlyList() {
        await using var sut = CreateSut();
        var memories = new List<MemoryEntry>
        {
            MemoryEntry.Create(MemoryType.User, "sourced", source: "srcA")
        };

        var index = sut.BuildIndex(memories);

        index.FindBySource("srcA").Should().ContainSingle();
        index.FindBySource("srcB").Should().BeEmpty();
    }
}