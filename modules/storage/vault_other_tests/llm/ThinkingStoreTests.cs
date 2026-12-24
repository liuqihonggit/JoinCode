// 测试使用真实文件系统创建临时工作目录
#pragma warning disable JCC9002

namespace Core.Tests.LLM;

[SuppressMessage("FileSystemAbstraction", "JCC9001", Justification = "思维存储测试需直接访问文件系统验证持久化")]

public sealed class ThinkingStoreTests {
    private static ThinkingStore CreateStore() {
        var tempPath = Path.Combine(Path.GetTempPath(), $"thinking_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);
        var fileOp = new InMemoryFileOperationService();
        return new ThinkingStore(Options.Create(new MemdirOptions { StoragePath = tempPath }), fileOp, new PhysicalFileSystem());
    }

    [Fact]
    public async Task FreshStore_LoadsPersistedEntry_AndAppendKeepsOtherSessions() {
        var tempPath = Path.Combine(Path.GetTempPath(), $"thinking_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);
        var fileOp = new InMemoryFileOperationService();
        var options = Options.Create(new MemdirOptions { StoragePath = tempPath });

        await using (var first = new ThinkingStore(options, fileOp, new PhysicalFileSystem())) {
            await first.StoreAsync(SessionId.From("session1"), "persisted thinking", "model-a", CancellationToken.None).ConfigureAwait(true);
        }

        await using (var second = new ThinkingStore(options, fileOp, new PhysicalFileSystem())) {
            var loaded = await second.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);
            loaded.Should().ContainSingle("新进程首次访问应加载磁盘快照");
            loaded[0].Content.Should().Be("persisted thinking");
            await second.StoreAsync(SessionId.From("session2"), "new thinking", "model-b", CancellationToken.None).ConfigureAwait(true);
        }

        await using (var third = new ThinkingStore(options, fileOp, new PhysicalFileSystem())) {
            var session1 = await third.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);
            var session2 = await third.GetRecentAsync(SessionId.From("session2"), 10, CancellationToken.None).ConfigureAwait(true);
            session1.Should().ContainSingle("追加新思考不能覆盖其他会话记录");
            session2.Should().ContainSingle();
        }
    }

    [Fact]
    public async Task StoreAsync_ShouldAddEntry() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking content", "model-a", CancellationToken.None).ConfigureAwait(true);

        var entries = await store.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);

        entries.Should().HaveCount(1);
        entries[0].Content.Should().Be("thinking content");
        entries[0].ModelId.Should().Be("model-a");
        entries[0].SessionId.Should().Be(SessionId.From("session1"));
    }

    [Fact]
    public async Task StoreAsync_EmptyContent_ShouldNotAddEntry() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "", "model-a", CancellationToken.None).ConfigureAwait(true);

        var entries = await store.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);

        entries.Should().BeEmpty();
    }

    [Fact]
    public async Task StoreAsync_MultipleEntries_ShouldStoreAll() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking 1", "model-a", CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session1"), "thinking 2", "model-b", CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session1"), "thinking 3", "model-a", CancellationToken.None).ConfigureAwait(true);

        var entries = await store.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);

        entries.Should().HaveCount(3);
        entries[0].Content.Should().Be("thinking 1");
        entries[2].Content.Should().Be("thinking 3");
    }

    [Fact]
    public async Task GetRecentAsync_ShouldReturnLastNEntries() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking 1", null, CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session1"), "thinking 2", null, CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session1"), "thinking 3", null, CancellationToken.None).ConfigureAwait(true);

        var entries = await store.GetRecentAsync(SessionId.From("session1"), 2, CancellationToken.None).ConfigureAwait(true);

        entries.Should().HaveCount(2);
        entries[0].Content.Should().Be("thinking 2");
        entries[1].Content.Should().Be("thinking 3");
    }

    [Fact]
    public async Task GetRecentAsync_UnknownSession_ShouldReturnEmpty() {
        await using var store = CreateStore();

        var entries = await store.GetRecentAsync(SessionId.From("unknown"), 10, CancellationToken.None).ConfigureAwait(true);

        entries.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLatestAsync_ShouldReturnLastEntry() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking 1", null, CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session1"), "thinking 2", "model-b", CancellationToken.None).ConfigureAwait(true);

        var latest = await store.GetLatestAsync(SessionId.From("session1"), CancellationToken.None).ConfigureAwait(true);

        latest.Should().NotBeNull();
        latest!.Content.Should().Be("thinking 2");
        latest.ModelId.Should().Be("model-b");
    }

    [Fact]
    public async Task GetLatestAsync_EmptySession_ShouldReturnNull() {
        await using var store = CreateStore();

        var latest = await store.GetLatestAsync(SessionId.From("empty"), CancellationToken.None).ConfigureAwait(true);

        latest.Should().BeNull();
    }

    [Fact]
    public async Task ClearAsync_ShouldRemoveEntries() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking content", null, CancellationToken.None).ConfigureAwait(true);

        await store.ClearAsync(SessionId.From("session1"), CancellationToken.None).ConfigureAwait(true);

        var entries = await store.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);
        entries.Should().BeEmpty();
    }

    [Fact]
    public async Task StoreAsync_DifferentSessions_ShouldIsolate() {
        await using var store = CreateStore();
        await store.StoreAsync(SessionId.From("session1"), "thinking for s1", null, CancellationToken.None).ConfigureAwait(true);
        await store.StoreAsync(SessionId.From("session2"), "thinking for s2", null, CancellationToken.None).ConfigureAwait(true);

        var s1Entries = await store.GetRecentAsync(SessionId.From("session1"), 10, CancellationToken.None).ConfigureAwait(true);
        var s2Entries = await store.GetRecentAsync(SessionId.From("session2"), 10, CancellationToken.None).ConfigureAwait(true);

        s1Entries.Should().HaveCount(1);
        s1Entries[0].Content.Should().Be("thinking for s1");
        s2Entries.Should().HaveCount(1);
        s2Entries[0].Content.Should().Be("thinking for s2");
    }

    [Fact]
    public async Task StoreAsync_EmptySessionId_ShouldThrow() {
        await using var store = CreateStore();

        var act = () => store.StoreAsync(SessionId.Empty, "content", null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(true);
    }
}