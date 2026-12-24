// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Core.Agents;


public sealed class SubAgentOutputTruncatorTests {
    private const string ArchiveDir = "X:\\tmp\\subagent";

    private static SubAgentOutputTruncator CreateSut(Mock<IFileSystem> fsMock, int retentionDays = 7) {
        var config = new WorkflowConfig {
            SubAgent = new SubAgentConfig {
                Archive = new SubAgentArchiveConfig { RetentionDays = retentionDays },
            },
        };
        return new SubAgentOutputTruncator(
            fsMock.Object, NullLogger<SubAgentOutputTruncator>.Instance, config, ArchiveDir);
    }

    [Fact]
    public void EstimateTokens_ReturnsLengthDividedByFour() {
        SubAgentOutputTruncator.EstimateTokens(new string('a', 400)).Should().Be(100);
        SubAgentOutputTruncator.EstimateTokens(new string('a', 399)).Should().Be(99);
    }

    [Fact]
    public async Task TruncateAsync_WithinBudget_ReturnsOriginal_NoArchive() {
        var fsMock = new Mock<IFileSystem>();
        await using var sut = CreateSut(fsMock);

        var result = await sut.TruncateAsync(AgentId.From("agent-1"), "small output", 100);

        result.WasTruncated.Should().BeFalse();
        result.ArchivedPath.Should().BeNull();
        result.FinalText.Should().Be("small output");
        fsMock.Verify(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TruncateAsync_ExceedsBudget_ArchivesAndReturnsPointer() {
        var fsMock = new Mock<IFileSystem>();
        fsMock.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(false);
        string? capturedContent = null;
        string? capturedPath = null;
        fsMock.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
              .Callback<string, string, CancellationToken>((p, c, _) => { capturedPath = p; capturedContent = c; })
              .Returns(Task.CompletedTask);
        await using var sut = CreateSut(fsMock);

        var bigOutput = new string('x', 1000);
        var result = await sut.TruncateAsync(AgentId.From("agent-2"), bigOutput, 10);

        result.WasTruncated.Should().BeTrue();
        result.ArchivedPath.Should().NotBeNull();
        capturedContent.Should().Be(bigOutput);
        capturedPath.Should().NotBeNull();
        result.FinalText.Should().Contain("agent-2");
        result.FinalText.Should().Contain("read 查看");
        result.FinalText.Should().NotContain(bigOutput);
    }

    [Fact]
    public async Task TruncateAsync_WithSummary_PointerContainsSummary() {
        var fsMock = new Mock<IFileSystem>();
        fsMock.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(true);
        fsMock.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
              .Returns(Task.CompletedTask);
        await using var sut = CreateSut(fsMock);

        var result = await sut.TruncateAsync(AgentId.From("agent-3"), new string('y', 800), 10, "修复了登录bug");

        result.FinalText.Should().Contain("概要：修复了登录bug");
    }

    [Fact]
    public async Task TruncateAsync_EmptyOutput_ReturnsAsIs() {
        var fsMock = new Mock<IFileSystem>();
        await using var sut = CreateSut(fsMock);

        var result = await sut.TruncateAsync(AgentId.From("agent-4"), "", 10);

        result.WasTruncated.Should().BeFalse();
        result.FinalText.Should().Be("");
    }

    [Fact]
    public async Task TruncateAsync_ExactBudgetBoundary_ReturnsOriginal() {
        var fsMock = new Mock<IFileSystem>();
        await using var sut = CreateSut(fsMock);

        var output = new string('z', 400);
        var result = await sut.TruncateAsync(AgentId.From("agent-5"), output, 100);

        result.WasTruncated.Should().BeFalse();
        result.FinalText.Should().Be(output);
    }

    [Fact]
    public async Task TruncateAsync_ExceedsBudget_PrunesExpiredArchives_OnlyOwnFiles() {
        var fsMock = new Mock<IFileSystem>();
        fsMock.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(true);
        fsMock.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
              .Returns(Task.CompletedTask);

        // 时间戳必须相对当前时间生成：写死日期会在「保留期边界」那天突然从 fresh 变成 expired（真红过一次）
        var now = DateTime.UtcNow;
        var expired = Path.Combine(ArchiveDir, $"agent-6_{now.AddDays(-30):yyyyMMddHHmmssfff}.md");
        var fresh = Path.Combine(ArchiveDir, $"agent-7_{now.AddDays(-1):yyyyMMddHHmmssfff}.md");
        var foreign = Path.Combine(ArchiveDir, "notes.md");                  // 人放进来的，不是本类写的
        var badStamp = Path.Combine(ArchiveDir, "agent-8_2026120700000.md"); // 时间戳位数不对

        fsMock.Setup(x => x.EnumerateFiles(ArchiveDir, "*.md", SearchOption.TopDirectoryOnly))
              .Returns([expired, fresh, foreign, badStamp]);
        // 保留期按文件名里的归档时间判定，不看 mtime —— 两个文件都是刚写出来的，mtime 不参与

        await using var sut = CreateSut(fsMock, retentionDays: 7);
        await sut.TruncateAsync(AgentId.From("agent-6"), new string('x', 1000), 10);

        fsMock.Verify(x => x.DeleteFile(expired), Times.Once);
        fsMock.Verify(x => x.DeleteFile(fresh), Times.Never);
        fsMock.Verify(x => x.DeleteFile(foreign), Times.Never);
        fsMock.Verify(x => x.DeleteFile(badStamp), Times.Never);
        fsMock.Verify(x => x.DeleteFile(It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task TruncateAsync_RetentionZero_NeverPrunes() {
        var fsMock = new Mock<IFileSystem>();
        fsMock.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(true);
        fsMock.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
              .Returns(Task.CompletedTask);

        await using var sut = CreateSut(fsMock, retentionDays: 0);
        await sut.TruncateAsync(AgentId.From("agent-9"), new string('x', 1000), 10);

        fsMock.Verify(x => x.EnumerateFiles(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SearchOption>()), Times.Never);
        fsMock.Verify(x => x.DeleteFile(It.IsAny<string>()), Times.Never);
    }
}