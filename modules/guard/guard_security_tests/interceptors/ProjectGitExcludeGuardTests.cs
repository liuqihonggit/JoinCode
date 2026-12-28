namespace Guard.Security.Tests;

/// <summary>
/// ProjectGitExcludeGuard 单元测试 — 验证 .jcc/ 写入 git 本地 info/exclude 的路径推导与幂等性。
/// <para>
/// 覆盖：普通仓库、仓库子目录（相对前缀）、linked worktree（gitdir + commondir 指针）、
/// 非 git 目录（fail-soft）、已有内容保留、CRLF/空白条目去重。
/// </para>
/// </summary>
public class ProjectGitExcludeGuardTests {
    private static JoinCode.Abstractions.Interfaces.IFileSystem NewFs() => IO.FileSystem.FileSystemFactory.Create();

    private static string NewTempDir(JoinCode.Abstractions.Interfaces.IFileSystem fs) {
        var dir = Path.Combine(Path.GetTempPath(), "jcc-footprint-test-" + Guid.NewGuid().ToString("N"));
        fs.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task EnsureExcludedAsync_PlainRepo_AppendsEntryAndIsIdempotent() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var repo = Path.Combine(temp, "repo");
            fs.CreateDirectory(Path.Combine(repo, ".git"));

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, repo)).Should().BeTrue();
            var exclude = Path.Combine(repo, ".git", "info", "exclude");
            (await fs.ReadAllTextAsync(exclude)).Should().Be("/.jcc/\n");

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, repo)).Should().BeFalse("重复调用不应再次追加");
            (await fs.ReadAllTextAsync(exclude)).Split("/.jcc/").Length.Should().Be(2, "只应存在一条 /.jcc/ 条目");
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureExcludedAsync_RepoSubdirectory_WritesRelativePrefix() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var repo = Path.Combine(temp, "repo");
            var sub = Path.Combine(repo, "packages", "web");
            fs.CreateDirectory(Path.Combine(repo, ".git"));
            fs.CreateDirectory(sub);

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, sub)).Should().BeTrue();
            var exclude = Path.Combine(repo, ".git", "info", "exclude");
            (await fs.ReadAllTextAsync(exclude)).Should().Be("/packages/web/.jcc/\n");
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureExcludedAsync_LinkedWorktree_WritesMainCommonExclude() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var main = Path.Combine(temp, "main");
            var mainGit = Path.Combine(main, ".git");
            var wtGitDir = Path.Combine(mainGit, "worktrees", "wt");
            fs.CreateDirectory(wtGitDir);
            await fs.WriteAllText(Path.Combine(wtGitDir, "commondir"), "../..");

            var wt = Path.Combine(temp, "wt");
            fs.CreateDirectory(wt);
            await fs.WriteAllText(Path.Combine(wt, ".git"), $"gitdir: {wtGitDir}\n");

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, wt)).Should().BeTrue();
            var exclude = Path.Combine(mainGit, "info", "exclude");
            (await fs.ReadAllTextAsync(exclude)).Should().Be("/.jcc/\n");
            fs.DirectoryExists(Path.Combine(wtGitDir, "info")).Should().BeFalse("不应写进 worktree 私有 gitdir");
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureExcludedAsync_NotAGitRepo_ReturnsFalseWithoutWriting() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var plain = Path.Combine(temp, "plain");
            fs.CreateDirectory(plain);

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, plain)).Should().BeFalse();
            fs.EnumerateFiles(plain, "*", SearchOption.AllDirectories).Should().BeEmpty();
            fs.EnumerateDirectories(plain, "*", SearchOption.AllDirectories).Should().BeEmpty();
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureExcludedAsync_PreservesExistingContent_AndDeduplicatesTrimmedEntry() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var repo = Path.Combine(temp, "repo");
            var infoDir = Path.Combine(repo, ".git", "info");
            fs.CreateDirectory(infoDir);
            var exclude = Path.Combine(infoDir, "exclude");
            await fs.WriteAllText(exclude, "# existing\r\nbin/\r\n  /.jcc/  \r\n");

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, repo)).Should().BeFalse("已存在（含空白差异）的条目不应重复追加");
            (await fs.ReadAllTextAsync(exclude)).Should().Be("# existing\r\nbin/\r\n  /.jcc/  \r\n");
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureExcludedAsync_ExistingContentWithoutTrailingNewline_AppendsOnNewLine() {
        var fs = NewFs();
        var temp = NewTempDir(fs);
        try {
            var repo = Path.Combine(temp, "repo");
            var infoDir = Path.Combine(repo, ".git", "info");
            fs.CreateDirectory(infoDir);
            var exclude = Path.Combine(infoDir, "exclude");
            await fs.WriteAllText(exclude, "bin/");

            (await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, repo)).Should().BeTrue();
            (await fs.ReadAllTextAsync(exclude)).Should().Be("bin/\n/.jcc/\n");
        } finally {
            fs.DeleteDirectory(temp, recursive: true);
        }
    }
}