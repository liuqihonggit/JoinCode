namespace Core.Tests.Memdir;

/// <summary>
/// 项目记忆索引+主题服务关键规则测试 — ADR 0249：索引自动重建、超限拒写不落盘、归档不删除、旧扁平迁移。
/// </summary>
[Trait("Category", "Deterministic")]
[Collection("EnvFlags")]
public sealed class MemoryTopicServiceTests {
    private readonly IO.FileSystem.InMemoryFileSystem _fs = new();
    private readonly MemoryTopicService _sut;

    public MemoryTopicServiceTests() {
        _fs.SetCurrentDirectory("/test/topic-memory");
        _sut = new MemoryTopicService(_fs);
    }

    [Fact]
    public async Task WriteTopicAsync_CreatesTopicAndIndex_ThenUpdatesWithoutDuplicateLine() {
        var first = await _sut.WriteTopicAsync("rule_a", "规则A", "摘要A", "正文A");
        first.Success.Should().BeTrue();
        var topicPath = MetaMemoryContract.ResolveTopicPath(_fs.GetCurrentDirectory(), "rule_a");
        var indexPath = MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory());
        _fs.FileExists(topicPath).Should().BeTrue();
        _fs.FileExists(indexPath).Should().BeTrue();
        var topicText = await _fs.ReadAllTextAsync(topicPath);
        topicText.Should().Contain("name: 规则A");
        topicText.Should().Contain("description: 摘要A");
        topicText.Should().Contain("type: project");
        topicText.Should().Contain("正文A");
        var indexText = await _fs.ReadAllTextAsync(indexPath);
        indexText.Should().Be("- [规则A](rule_a.md) - 摘要A");

        var second = await _sut.WriteTopicAsync("rule_a", "规则A2", "摘要A2", "正文A2", "feedback");

        second.Success.Should().BeTrue();
        var updatedIndex = await _fs.ReadAllTextAsync(indexPath);
        updatedIndex.Should().Be("- [规则A2](rule_a.md) - 摘要A2");
        var updatedTopic = await _fs.ReadAllTextAsync(topicPath);
        updatedTopic.Should().Contain("type: feedback");
        updatedTopic.Should().Contain("正文A2");
        updatedTopic.Should().NotContain("正文A\n");
    }

    [Fact]
    public async Task WriteTopicAsync_IndexOverBudget_RejectsAndWritesNothing() {
        var first = await _sut.WriteTopicAsync("rule_a", "规则A", "摘要A", "正文A");
        first.Success.Should().BeTrue();
        var prevMax = Environment.GetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS");
        Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", "30");
        try {
            var result = await _sut.WriteTopicAsync("rule_b", "规则B", "一段很长的摘要会超过索引预算", "正文B");

            result.Success.Should().BeFalse();
            result.Message.Should().Contain("索引写入失败");
            result.Message.Should().Contain("未写入主题与索引");
            var indexPath = MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory());
            (await _fs.ReadAllTextAsync(indexPath)).Should().Be("- [规则A](rule_a.md) - 摘要A");
            _fs.FileExists(MetaMemoryContract.ResolveTopicPath(_fs.GetCurrentDirectory(), "rule_b")).Should().BeFalse();
        } finally {
            Environment.SetEnvironmentVariable("JCC_PARAM_META_MEMORY_MAX_CHARS", prevMax);
        }
    }

    [Fact]
    public async Task ArchiveTopicAsync_MovesToArchiveAndRemovesIndexLine() {
        await _sut.WriteTopicAsync("rule_a", "规则A", "摘要A", "正文A");
        await _sut.WriteTopicAsync("rule_b", "规则B", "摘要B", "正文B");

        var result = await _sut.ArchiveTopicAsync("rule_a");

        result.Success.Should().BeTrue();
        var topicPath = MetaMemoryContract.ResolveTopicPath(_fs.GetCurrentDirectory(), "rule_a");
        _fs.FileExists(topicPath).Should().BeFalse();
        var archiveDir = MetaMemoryContract.ResolveArchiveDirectory(_fs.GetCurrentDirectory());
        var archived = _fs.GetFiles(archiveDir, "rule_a.*.md", SearchOption.TopDirectoryOnly);
        archived.Should().ContainSingle();
        (await _fs.ReadAllTextAsync(archived[0])).Should().Contain("正文A");
        var indexPath = MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory());
        (await _fs.ReadAllTextAsync(indexPath)).Should().Be("- [规则B](rule_b.md) - 摘要B");
    }

    [Fact]
    public async Task WriteTopicAsync_WithLegacyFlatFile_MigratesLegacyCoreBeforeNewTopic() {
        var legacyPath = MetaMemoryContract.ResolvePath(_fs.GetCurrentDirectory());
        var legacyDir = Path.GetDirectoryName(legacyPath) ?? throw new InvalidOperationException("路径缺少目录部分");
        _fs.CreateDirectory(legacyDir);
        await _fs.WriteAllTextAsync(legacyPath, "旧扁平结论");

        var result = await _sut.WriteTopicAsync("rule_a", "规则A", "摘要A", "正文A");

        result.Success.Should().BeTrue();
        result.Message.Should().Contain("迁移");
        var legacyTopic = MetaMemoryContract.ResolveTopicPath(_fs.GetCurrentDirectory(), "legacy-core");
        _fs.FileExists(legacyTopic).Should().BeTrue();
        (await _fs.ReadAllTextAsync(legacyTopic)).Should().Contain("旧扁平结论");
        var indexPath = MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory());
        var indexText = await _fs.ReadAllTextAsync(indexPath);
        indexText.Should().Contain("legacy-core.md");
        indexText.Should().Contain("rule_a.md");
        (await _fs.ReadAllTextAsync(legacyPath)).Should().Be("旧扁平结论");
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("memory")]
    [InlineData("archive")]
    [InlineData("")]
    [InlineData("bad slug")]
    public async Task WriteTopicAsync_InvalidSlug_RejectsWithoutWriting(string slug) {
        var result = await _sut.WriteTopicAsync(slug, "标题", "摘要", "正文");

        result.Success.Should().BeFalse();
        _fs.FileExists(MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory())).Should().BeFalse();
    }

    [Fact]
    public void Contract_UpsertAndRemoveIndexLine_PreservesOtherLines() {
        var index = "- [A](a.md) - 摘要A\n- [B](b.md) - 摘要B";
        var upserted = MetaMemoryContract.UpsertIndexLine(index, "a", "A2", "新摘要");
        upserted.Should().Be("- [A2](a.md) - 新摘要\n- [B](b.md) - 摘要B");
        MetaMemoryContract.RemoveIndexLine(upserted, "a").Should().Be("- [B](b.md) - 摘要B");
        MetaMemoryContract.ParseIndexEntries(upserted).Should().HaveCount(2);
    }
}