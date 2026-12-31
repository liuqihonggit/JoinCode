namespace Core.Tests.Query.Gate;

/// <summary>
/// REVIEW.md 审查规则加载测试 — 对齐 Claude Code 2.1.333/2.1.334：
/// 仓库根规则 + 变更文件祖先目录的目录级规则（去重、由浅到深、越界拒绝、32KB 截断）。
/// </summary>
public sealed class ReviewInstructionsTests {
    private static Testing.Common.Services.InMemoryFileSystem NewFs() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/repo");
        fs.CreateDirectory("/repo");
        return fs;
    }

    private static async Task Write(Testing.Common.Services.InMemoryFileSystem fs, string relativeFile, string content) {
        var fullPath = System.IO.Path.Combine("/repo", relativeFile.Replace('/', System.IO.Path.DirectorySeparatorChar));
        var directory = System.IO.Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException($"测试路径缺少目录: {fullPath}");
        fs.CreateDirectory(directory);
        await fs.WriteAllTextAsync(fullPath, content, CancellationToken.None);
    }

    [Fact]
    public async Task Collect_NoReviewFile_ReturnsEmpty_AndBuildBlockIsEmpty() {
        var fs = NewFs();

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", ["src/a.cs"], includeRepoRules: true, includeNestedRules: true);

        result.HasFiles.Should().BeFalse();
        ReviewInstructions.BuildBlock(result).Should().BeEmpty();
    }

    [Fact]
    public async Task Collect_RootAndAncestors_OrderedRootFirstShallowToDeep() {
        var fs = NewFs();
        await Write(fs, "REVIEW.md", "根规则");
        await Write(fs, "src/REVIEW.md", "src 规则");
        await Write(fs, "src/api/REVIEW.md", "api 规则");
        await Write(fs, "docs/REVIEW.md", "docs 规则");

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", ["src/api/x.cs", "src/y.cs"], includeRepoRules: true, includeNestedRules: true);

        result.Files.Select(f => f.RelativeFile).Should().Equal("REVIEW.md", "src/REVIEW.md", "src/api/REVIEW.md");
        var block = ReviewInstructions.BuildBlock(result);
        block.Should().Contain(ReviewInstructions.BlockHeader);
        block.Should().Contain("根规则").And.Contain("src 规则").And.Contain("api 规则");
        block.Should().NotContain("docs 规则", "只收被改文件祖先目录的目录级 REVIEW.md");
    }

    [Fact]
    public async Task Collect_SharedAncestor_IsIncludedOnce() {
        var fs = NewFs();
        await Write(fs, "src/REVIEW.md", "src 规则");

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", ["src/a/x.cs", "src/b/y.cs"], includeRepoRules: false, includeNestedRules: true);

        result.Files.Select(f => f.RelativeFile).Should().Equal("src/REVIEW.md");
    }

    [Fact]
    public async Task Collect_SubFlags_SelectRootOrFolderIndependently() {
        var fs = NewFs();
        await Write(fs, "REVIEW.md", "根规则");
        await Write(fs, "src/REVIEW.md", "src 规则");

        var rootOnly = await ReviewInstructions.CollectAsync(fs, "/repo", ["src/x.cs"], includeRepoRules: true, includeNestedRules: false);
        rootOnly.Files.Select(f => f.RelativeFile).Should().Equal("REVIEW.md");

        var folderOnly = await ReviewInstructions.CollectAsync(fs, "/repo", ["src/x.cs"], includeRepoRules: false, includeNestedRules: true);
        folderOnly.Files.Select(f => f.RelativeFile).Should().Equal("src/REVIEW.md");
    }

    [Fact]
    public async Task Collect_OverMaxBytes_TruncatesAndMarks() {
        var fs = NewFs();
        await Write(fs, "REVIEW.md", new string('a', ReviewInstructions.RuleCap + 100));

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", null, includeRepoRules: true, includeNestedRules: false);

        var file = result.Files.Should().ContainSingle().Subject;
        file.Truncated.Should().BeTrue();
        file.Content.Length.Should().Be(ReviewInstructions.RuleCap);
        ReviewInstructions.BuildBlock(result).Should().Contain("已截断");
    }

    [Fact]
    public async Task Collect_OutsideOrRootedChangedPaths_AreIgnored() {
        var fs = NewFs();
        await Write(fs, "secret/REVIEW.md", "越界规则");

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", ["../secret/x.cs", "/abs/x.cs"], includeRepoRules: false, includeNestedRules: true);

        result.HasFiles.Should().BeFalse();
    }

    [Fact]
    public async Task Collect_BackslashChangedPath_IsNormalized() {
        var fs = NewFs();
        await Write(fs, "src/REVIEW.md", "src 规则");

        var result = await ReviewInstructions.CollectAsync(fs, "/repo", ["src\\api\\x.cs"], includeRepoRules: false, includeNestedRules: true);

        result.Files.Select(f => f.RelativeFile).Should().Equal("src/REVIEW.md");
    }
}
