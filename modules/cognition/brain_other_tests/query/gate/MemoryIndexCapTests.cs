namespace Core.Tests.Query.Gate;

/// <summary>
/// 项目记忆索引加载上限检测测试 — 对齐 Claude Code 2.1.354：超 200 行 / 25KB 给出告警文本，
/// 未超限 / 无索引返回 null，旧扁平 .jcc/MEMORY.md 兜底。
/// </summary>
public sealed class MemoryIndexCapTests {
    private const string Cwd = "/repo";

    private static Testing.Common.Services.InMemoryFileSystem NewFs() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory(Cwd);
        fs.CreateDirectory(Cwd);
        return fs;
    }

    private static async Task WriteIndexAsync(Testing.Common.Services.InMemoryFileSystem fs, string content) {
        var index = MetaMemoryContract.ResolveIndexPath(Cwd);
        fs.CreateDirectory(MetaMemoryContract.ResolveMemoryDirectory(Cwd));
        await fs.WriteAllTextAsync(index, content, CancellationToken.None);
    }

    private static async Task WriteLegacyAsync(Testing.Common.Services.InMemoryFileSystem fs, string content) {
        var legacy = MetaMemoryContract.ResolvePath(Cwd);
        await fs.WriteAllTextAsync(legacy, content, CancellationToken.None);
    }

    private static string ManyLines(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i => $"- item {i}"));

    [Fact]
    public async Task Describe_NoIndex_ReturnsNull() {
        var fs = NewFs();

        var warning = await MemoryIndexCap.DescribeAsync(fs, Cwd);

        warning.Should().BeNull();
    }

    [Fact]
    public async Task Describe_UnderLimits_ReturnsNull() {
        var fs = NewFs();
        await WriteIndexAsync(fs, ManyLines(3));

        var warning = await MemoryIndexCap.DescribeAsync(fs, Cwd);

        warning.Should().BeNull();
    }

    [Fact]
    public async Task Describe_OverLines_ReturnsWarning() {
        var fs = NewFs();
        await WriteIndexAsync(fs, ManyLines(205));

        var warning = await MemoryIndexCap.DescribeAsync(fs, Cwd);

        warning.Should().NotBeNull();
        warning!.Should().Contain(".jcc/memory/MEMORY.md");
        warning.Should().Contain("205 行");
        warning.Should().Contain("200 行");
    }

    [Fact]
    public async Task Describe_OverBytes_ReturnsWarning() {
        var fs = NewFs();
        await WriteIndexAsync(fs, new string('a', 30000));

        var warning = await MemoryIndexCap.DescribeAsync(fs, Cwd);

        warning.Should().NotBeNull();
        warning!.Should().Contain("KB");
        warning.Should().Contain("25.0KB");
    }

    [Fact]
    public async Task Describe_LegacyFlatIndexFallback_ReturnsWarning() {
        var fs = NewFs();
        await WriteLegacyAsync(fs, ManyLines(205));

        var warning = await MemoryIndexCap.DescribeAsync(fs, Cwd);

        warning.Should().NotBeNull();
        warning!.Should().Contain(".jcc/MEMORY.md");
    }
}
