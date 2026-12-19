namespace Core.Tests.Memdir;

/// <summary>
/// P2-1 记忆相关性评分配置与层链轨迹测试。
/// </summary>
public sealed class MemoryRelevanceDataTests {
    private static string ValidYaml() => string.Join("\n",
        "schema_version: 1",
        "min_word_length: 2",
        "default_max_results: 10",
        "max_score: 1.0",
        "scoring_chain:",
        "  - keyword",
        "  - tags",
        "  - title",
        "  - type-weight",
        "  - aging-blend",
        "  - access-frequency",
        "weights:",
        "  keyword: 0.4",
        "  tag: 0.15",
        "  title: 0.2",
        "  type_weight: 1.0",
        "  aging_current: 0.5",
        "  aging_calculated: 0.5",
        "  access_frequency: 0.1",
        "  log_base: 2.718281828459045");

    [Fact]
    public void Default_LoadsYamlValuesAndLayerChain() {
        var data = MemoryRelevanceData.Default;

        data.MinWordLength.Should().Be(2);
        data.DefaultMaxResults.Should().Be(10);
        data.MaxScore.Should().Be(1.0);
        data.ScoringChain.Should().Equal("keyword", "tags", "title", "type-weight", "aging-blend", "access-frequency");
        data.Weights.Keyword.Should().Be(0.4);
        data.Weights.Tag.Should().Be(0.15);
        data.Weights.Title.Should().Be(0.2);
        data.Weights.AccessFrequency.Should().Be(0.1);
    }

    [Fact]
    public void Parse_InvalidConfigs_FailFast() {
        var cases = new[] {
            ValidYaml().Replace("  - title\n", ""),
            ValidYaml().Replace("  keyword: 0.4", "  keyword: -0.4"),
            ValidYaml().Replace("  log_base: 2.718281828459045", "  log_base: 1.0"),
            ValidYaml().Replace("max_score: 1.0", "max_score: 1.5"),
            ValidYaml().Replace("min_word_length: 2", "min_word_length: 0"),
            ValidYaml().Replace("  - tags\n", "  - tags\n  - tags\n"),
            ValidYaml().Replace("weights:\n", "weights:\n  unknown_weight: 1.0\n"),
        };
        foreach (var yaml in cases) {
            Action act = () => MemoryRelevanceData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public async Task ScoreMemory_EmitsLayerTraceInConfiguredOrder() {
        var clock = new FakeClockService();
        var age = new Mock<IMemoryAgeCalculator>();
        age.Setup(a => a.CalculateAgedRelevance(It.IsAny<MemoryEntry>(), It.IsAny<DateTime?>())).Returns(0.0);
        await using var sut = new MemoryRelevanceSelector(age.Object, clock: clock);
        var memory = MemoryEntry.Create(MemoryType.User, "database optimization");
        var words = QueryWordHelper.ExtractWords("database optimization", minLength: 2);
        var ac = AhoCorasick.CreateBool(words, ignoreCase: true);

        var scored = sut.ScoreMemory(memory, words, ac, clock.GetUtcNow());

        scored.Trace.Select(t => t.Layer).Should().Equal(
            "keyword", "tags", "title", "type-weight", "aging-blend", "access-frequency");
        scored.Trace[0].ScoreAfter.Should().BeApproximately(0.4, 1e-9);
        scored.Trace[4].ScoreAfter.Should().BeApproximately(0.2, 1e-9);
        scored.Trace[5].ScoreAfter.Should().BeApproximately(0.2, 1e-9);
    }

    [Fact]
    public async Task SelectRelevantMemoriesAsync_ConfiguredDefaultMaxResults_IsUsedWhenOmitted() {
        var clock = new FakeClockService();
        var age = new Mock<IMemoryAgeCalculator>();
        age.Setup(a => a.CalculateAgedRelevance(It.IsAny<MemoryEntry>(), It.IsAny<DateTime?>())).Returns(0.5);
        var data = MemoryRelevanceData.Parse(
            ValidYaml().Replace("default_max_results: 10", "default_max_results: 1"), "test");
        await using var sut = new MemoryRelevanceSelector(age.Object, null, clock, data);
        var memories = new[] { MemoryEntry.Create(MemoryType.User, "query one"), MemoryEntry.Create(MemoryType.User, "query two") };

        var result = await sut.SelectRelevantMemoriesAsync(memories, "query").ConfigureAwait(true);

        result.Should().ContainSingle();
    }

    [Fact]
    public async Task SelectRelevantMemoriesAsync_NoQueryWordsWithTitle_ReturnsEmptyNotNaN() {
        var clock = new FakeClockService();
        var age = new Mock<IMemoryAgeCalculator>();
        age.Setup(a => a.CalculateAgedRelevance(It.IsAny<MemoryEntry>(), It.IsAny<DateTime?>())).Returns(0.5);
        await using var sut = new MemoryRelevanceSelector(age.Object, clock: clock);
        var memory = MemoryEntry.Create(MemoryType.User, "unrelated", title: "database");

        var result = await sut.SelectRelevantMemoriesAsync(new[] { memory }, "a").ConfigureAwait(true);

        result.Should().BeEmpty();
    }
}