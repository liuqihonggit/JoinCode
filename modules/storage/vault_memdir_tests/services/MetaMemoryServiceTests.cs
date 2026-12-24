namespace Core.Tests.Memdir;

/// <summary>
/// 元记忆固定预算服务关键规则测试 — 字符硬上限拒绝不落盘、预算内写入规范路径 .jcc/MEMORY.md。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class MetaMemoryServiceTests {
    private readonly IO.FileSystem.InMemoryFileSystem _fs = new();
    private readonly MetaMemoryService _sut;

    public MetaMemoryServiceTests() {
        _fs.SetCurrentDirectory("/test/meta-memory");
        _sut = new MetaMemoryService(_fs);
    }

    [Fact]
    public async Task WriteAsync_OverBudget_FailsWithoutTouchingFile() {
        var maxChars = _sut.MaxChars;
        maxChars.Should().BeGreaterThan(0);

        var result = await _sut.WriteAsync(new string('a', maxChars + 1));

        result.Success.Should().BeFalse();
        result.CharCount.Should().Be(maxChars + 1);
        result.MaxChars.Should().Be(maxChars);
        result.Message.Should().Contain("超过固定预算");
        result.Message.Should().Contain(MemoryToolNameEnumConstants.MemoryMetaWrite);
        _fs.FileExists(_sut.FilePath).Should().BeFalse();
    }

    [Fact]
    public async Task WriteAsync_WithinBudget_WritesCanonicalPathAndReadsBack() {
        var result = await _sut.WriteAsync("元记忆规则A");

        result.Success.Should().BeTrue();
        _sut.FilePath.Replace('\\', '/').Should().EndWith(MetaMemoryContract.GetDisplayPath());
        _fs.FileExists(_sut.FilePath).Should().BeTrue();
        var snapshot = await _sut.ReadSnapshotAsync();
        snapshot.Exists.Should().BeTrue();
        snapshot.Content.Should().Be("元记忆规则A");
        snapshot.CharCount.Should().Be(MetaMemoryContract.CountChars("元记忆规则A"));
        snapshot.Exceeded.Should().BeFalse();
    }

    [Fact]
    public async Task WriteAsync_CountsUnicodeScalarCharactersNotUtf8BytesOrUtf16CodeUnits() {
        // emoji 记 1 个字符：UTF-16 Length=6、UTF-8 字节=16，而 Unicode 字符数=5。
        const string content = "记忆A🙂B";
        MetaMemoryContract.CountChars(content).Should().Be(5);
        content.Length.Should().Be(6);

        var result = await _sut.WriteAsync(content);

        result.Success.Should().BeTrue();
        result.CharCount.Should().Be(5);
    }
}