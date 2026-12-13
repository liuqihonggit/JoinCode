namespace JoinCode.CodeIndex.Tests;

public sealed class FileWatcherIntegrationRegistryTests : IAsyncDisposable {
    private readonly InMemoryIndexStore _defaultStore;
    private readonly CodeIndexer _defaultIndexer;
    private readonly IO.FileSystem.InMemoryFileSystem _fs;
    private readonly CodeIndexerRegistry _registry;
    private readonly FileWatcherIntegrationRegistry _watcherRegistry;
    private bool _disposed;

    public FileWatcherIntegrationRegistryTests() {
        _defaultStore = new InMemoryIndexStore();
        _fs = new IO.FileSystem.InMemoryFileSystem();
        _defaultIndexer = new CodeIndexer(_defaultStore, _fs);
        _registry = new CodeIndexerRegistry(_fs, _defaultIndexer);
        _watcherRegistry = new FileWatcherIntegrationRegistry(_registry, _fs);
    }

    public async ValueTask DisposeAsync() {
        if (_disposed) return;
        _disposed = true;
        await _defaultStore.DisposeAsync();
        await _defaultIndexer.DisposeAsync();
        await _fs.DisposeAsync();
        await _watcherRegistry.DisposeSafeAsync();
        _registry.DisposeSafe();
    }

    [Fact]
    public async Task RegisterRepo_WatcherIsRunning() {
        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);

        Assert.True(await _watcherRegistry.IsWatchingAsync("repo1"));
    }

    [Fact]
    public async Task UnregisterRepo_WatcherIsStopped() {
        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);
        Assert.True(await _watcherRegistry.IsWatchingAsync("repo1"));

        await _registry.UnregisterAsync("repo1", CancellationToken.None);

        Assert.False(await _watcherRegistry.IsWatchingAsync("repo1"));
    }

    [Fact]
    public async Task MultipleRepos_EachHasIndependentWatcher() {
        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);
        await _registry.RegisterAsync("repo2", "/workspace/repo2", CancellationToken.None);

        Assert.True(await _watcherRegistry.IsWatchingAsync("repo1"));
        Assert.True(await _watcherRegistry.IsWatchingAsync("repo2"));

        var watchingIds = await _watcherRegistry.GetWatchingRepoIdsAsync();
        Assert.Equal(2, watchingIds.Count);
        Assert.Contains("repo1", watchingIds);
        Assert.Contains("repo2", watchingIds);
    }

    [Fact]
    public async Task UnregisterOneRepo_OtherWatchersStillRunning() {
        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);
        await _registry.RegisterAsync("repo2", "/workspace/repo2", CancellationToken.None);

        await _registry.UnregisterAsync("repo1", CancellationToken.None);

        Assert.False(await _watcherRegistry.IsWatchingAsync("repo1"));
        Assert.True(await _watcherRegistry.IsWatchingAsync("repo2"));
    }

    [Fact]
    public async Task IsWatching_UnknownRepo_ReturnsFalse() {
        Assert.False(await _watcherRegistry.IsWatchingAsync("nonexistent"));
    }

    [Fact]
    public async Task GetWatchingRepoIds_NoRepos_ReturnsEmpty() {
        var ids = await _watcherRegistry.GetWatchingRepoIdsAsync();
        Assert.Empty(ids);
    }

    [Fact]
    public async Task DisposeAsync_StopsAllWatchers() {
        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);
        await _registry.RegisterAsync("repo2", "/workspace/repo2", CancellationToken.None);

        await _watcherRegistry.DisposeAsync();

        Assert.False(await _watcherRegistry.IsWatchingAsync("repo1"));
        Assert.False(await _watcherRegistry.IsWatchingAsync("repo2"));
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_DoesNotThrow() {
        await _watcherRegistry.DisposeAsync();
        await _watcherRegistry.DisposeAsync();
    }

    /// <summary>
    /// 回归（CI #703 Collection was modified）: Dispose 与注册命令并发时不得枚举崩溃。
    /// 旧实现在 base.DisposeAsync()（停 Consumer + 等 in-flight）之前就 foreach _watchers，
    /// 与 Consumer 线程上的 RegisterWatcher 写字典并发 → Dictionary 枚举期修改异常。
    /// </summary>
    [Fact]
    public async Task DisposeAsync_ConcurrentBurstRegistrations_CompletesWithoutCollectionModified() {
        for (var round = 0; round < 16; round++) {
            var registry = new CodeIndexerRegistry(_fs, _defaultIndexer);
            var watcherRegistry = new FileWatcherIntegrationRegistry(registry, _fs);
            // 快照 round：当前 .ToArray() 会立即求值所以安全，但捕获 for 变量的写法依赖
            // 「下游必须即时求值」这个隐含前提，改用快照可避免将来改成延迟 LINQ 时静默出错（JCC6801）。
            var currentRound = round;
            var registrations = Enumerable.Range(0, 4)
                .Select(i => registry.RegisterAsync($"race_{currentRound}_{i}", $"/workspace/{currentRound}_{i}", CancellationToken.None))
                .ToArray();

            await watcherRegistry.DisposeAsync();

            await Task.WhenAll(registrations);
            registry.DisposeSafe();
        }
    }

    [Fact]
    public async Task AfterDispose_NewRegistrationDoesNotStartWatcher() {
        await _watcherRegistry.DisposeAsync();

        await _registry.RegisterAsync("repo1", "/workspace/repo1", CancellationToken.None);

        Assert.False(await _watcherRegistry.IsWatchingAsync("repo1"));
    }
}
