namespace Hands.Tests.ToolHandlers;

/// <summary>软删除隔离区测试 — ADR 0213：移动、manifest、目录树。</summary>
public class DeletionTrashServiceTests {
    [Fact]
    public async Task MoveFileToTrash_ShouldMoveAndWriteManifest() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        await fs.WriteAllText("/work/cache.txt", "abc");

        var result = await DeletionTrashService.MoveToTrashAsync(
            fs, "/work/cache.txt", isDirectory: false, "sha256:0123456789abcdef", retentionDays: 7);

        fs.FileExists("/work/cache.txt").Should().BeFalse();
        fs.FileExists(result.TrashPath).Should().BeTrue();
        fs.FileExists(result.ManifestPath).Should().BeTrue();
        var manifest = await fs.ReadAllText(result.ManifestPath);
        manifest.Should().Contain("/work/cache.txt");
        result.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task MoveDirectoryToTrash_ShouldMoveTree() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        await fs.WriteAllText("/work/dir/a.txt", "a");

        var result = await DeletionTrashService.MoveToTrashAsync(
            fs, "/work/dir", isDirectory: true, "sha256:fedcba9876543210", retentionDays: 3);

        fs.DirectoryExists("/work/dir").Should().BeFalse();
        fs.DirectoryExists(result.TrashPath).Should().BeTrue();
        fs.FileExists($"{result.TrashPath}/a.txt").Should().BeTrue();
    }

    [Fact]
    public async Task MoveToTrash_ShouldPurgeExpiredEntries() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var trashRoot = Path.Combine(fs.GetCurrentDirectory(), ".jcc", "trash");
        var expired = Path.Combine(trashRoot, "20200101000000_expired");
        fs.CreateDirectory(expired);

        await fs.WriteAllText("/work/keep.txt", "x");
        await DeletionTrashService.MoveToTrashAsync(
            fs, "/work/keep.txt", isDirectory: false, "sha256:0123456789abcdef", retentionDays: 7);

        fs.DirectoryExists(expired).Should().BeFalse("超过保留期的隔离条目应被物理清除");
    }
}