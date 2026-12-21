namespace Hands.Tests.Handlers;

/// <summary>文件读写指纹脏写保护（DSG072）— 完整读记录 SHA-256，同秒内容变化也能发现。</summary>
public sealed class FileFingerprintTests {
    [Fact]
    public async Task StaleWriteGuard_UsesContentFingerprint_DetectsExternalChangeEvenWithinTimestampTolerance() {
        var fs = new InMemoryFileSystem();
        var file = Path.Combine(Path.GetTempPath(), "jcc-fp-text.txt");
        await fs.WriteAllTextAsync(file, "hello");
        await using var cache = new IO.FileStateCache();
        var guard = new FileStateGuardNode(fs, cache);
        var mtime = new DateTimeOffset(fs.GetLastWriteTimeUtc(file)).ToUnixTimeMilliseconds();
        cache.RecordRead(file, "hello", mtime);

        var readState = cache.GetReadState(file);
        Assert.NotNull(readState);
        readState.ContentHash.Should().NotBeNullOrEmpty();
        (await guard.CheckStaleWriteAsync(file, CancellationToken.None)).Should().BeNull();

        await fs.WriteAllTextAsync(file, "hello changed");
        var stale = await guard.CheckStaleWriteAsync(file, CancellationToken.None);
        Assert.NotNull(stale);
        stale.IsNotRead.Should().BeFalse();

        await fs.WriteAllTextAsync(file, "hello");
        (await guard.CheckStaleWriteAsync(file, CancellationToken.None)).Should().BeNull("内容恢复一致（如云同步仅改时间戳）应放行");
    }

    [Fact]
    public async Task FileStateCache_Clone_PreservesFingerprint() {
        await using var cache = new IO.FileStateCache();
        var path = Path.Combine(Path.GetTempPath(), "jcc-fp-clone.txt");
        cache.RecordRead(path, "abc", 123);
        var clone = cache.Clone();

        var state = clone.GetReadState(path);
        Assert.NotNull(state);
        state.ContentHash.Should().NotBeNullOrEmpty();
    }
}