
namespace Core.Tests.Memdir;

public class MemoryManagementServiceAddMemoryTests : IDisposable {
    private readonly string _tempStoragePath;
    private readonly MemoryStore _store;
    private readonly Mock<IFileOperationService> _fileOperationServiceMock;
    private readonly MemoryManagementService _sut;
    private bool _disposed;

    public MemoryManagementServiceAddMemoryTests() {
        _tempStoragePath = "/test/memdir/add-memory-test.json";
        _fileOperationServiceMock = new Mock<IFileOperationService>();
        _store = new MemoryStore(Options.Create(new MemdirOptions { StoragePath = _tempStoragePath }), _fileOperationServiceMock.Object, NullLogger<MemoryStore>.Instance);
        _sut = new MemoryManagementService(_store, logger: NullLogger<MemoryManagementService>.Instance);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _store?.Dispose();
        _sut?.Dispose();
    }

    [Fact]
    public async Task AddMemoryAsync_ShouldPersistToStore() {
        var content = "test memory from AddMemoryAsync";

        var memoryId = await _sut.AddMemoryAsync(content).ConfigureAwait(true);

        memoryId.Should().NotBeNullOrEmpty();

        var scanResult = await _sut.ScanMemoriesAsync(content, limit: 1).ConfigureAwait(true);
        scanResult.RelevantMemories.Should().ContainSingle();
        scanResult.RelevantMemories[0].Memory.Content.Should().Be(content);
    }

    [Fact]
    public async Task AddMemoryAsync_WithTypeAndTags_ShouldPersistCorrectly() {
        var content = "typed memory with tags";
        var tags = new List<string> { "test", "unit" };

        var memoryId = await _sut.AddMemoryAsync(content, type: MemoryType.Feedback, tags: tags).ConfigureAwait(true);

        memoryId.Should().NotBeNullOrEmpty();

        var scanResult = await _sut.ScanMemoriesAsync(content, limit: 1).ConfigureAwait(true);
        scanResult.RelevantMemories.Should().ContainSingle();
        var memory = scanResult.RelevantMemories[0].Memory;
        memory.Content.Should().Be(content);
        memory.Type.Should().Be(MemoryType.Feedback);
        memory.Tags.Should().BeEquivalentTo(tags);
    }

    [Fact]
    public async Task AddMemoryAsync_WithTitleAndSource_ShouldPersistCorrectly() {
        var content = "memory with metadata";
        var title = "Test Title";
        var source = "unit-test";

        var memoryId = await _sut.AddMemoryAsync(content, title: title, source: source).ConfigureAwait(true);

        memoryId.Should().NotBeNullOrEmpty();

        var scanResult = await _sut.ScanMemoriesAsync(content, limit: 1).ConfigureAwait(true);
        scanResult.RelevantMemories.Should().ContainSingle();
        var memory = scanResult.RelevantMemories[0].Memory;
        memory.Title.Should().Be(title);
        memory.Source.Should().Be(source);
    }

    [Fact]
    public async Task AddMemoryAsync_WithScannerServices_WritesScannerVisibleFile() {
        // Arrange — MemoryScanner 只认按类型分目录的单条 JSON
        var paths = new Mock<IMemoryPaths>();
        paths.Setup(p => p.GetMemoryFilePath(It.IsAny<MemoryId>(), MemoryType.User, null))
            .Returns("/test/memdir/users/default/new-memory.json");
        var fileOp = new Mock<IFileOperationService>();
        string? writtenPath = null;
        string? writtenContent = null;
        fileOp.Setup(f => f.WriteFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((path, content, _) => { writtenPath = path; writtenContent = content; })
            .ReturnsAsync((string path, string content, CancellationToken _) => FileWriteResult.SuccessResult(path, content, "create"));
        await using var sut = new MemoryManagementService(
            _store,
            optional: new MemoryOptionalServices(MemoryPaths: paths.Object, FileOperationService: fileOp.Object),
            logger: NullLogger<MemoryManagementService>.Instance);

        // Act
        await sut.AddMemoryAsync("scanner visible memory").ConfigureAwait(true);

        // Assert
        writtenPath.Should().Be("/test/memdir/users/default/new-memory.json");
        writtenContent.Should().Contain("scanner visible memory");
    }

    [Fact]
    public async Task AddMemoryAsync_WithEmptyContent_ShouldThrow() {
        var act = async () => await _sut.AddMemoryAsync("").ConfigureAwait(true);

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(true);
    }

    [Fact]
    public async Task ArchiveMemoryAsync_Existing_ShouldArchiveInStore() {
        var memoryId = await _sut.AddMemoryAsync("Memory to archive via service").ConfigureAwait(true);

        var result = await _sut.ArchiveMemoryAsync(MemoryId.From(memoryId)).ConfigureAwait(true);

        result.Should().BeTrue();
        _store.TryGetMemory(memoryId, out var memory).Should().BeTrue();
        var archived = memory ?? throw new InvalidOperationException("归档后记忆应存在");
        archived.IsArchived.Should().BeTrue();
    }

    [Fact]
    public async Task RestoreMemoryAsync_Archived_ShouldRestoreInStore() {
        var memoryId = await _sut.AddMemoryAsync("Memory to restore via service").ConfigureAwait(true);
        await _sut.ArchiveMemoryAsync(MemoryId.From(memoryId)).ConfigureAwait(true);

        var result = await _sut.RestoreMemoryAsync(MemoryId.From(memoryId)).ConfigureAwait(true);

        result.Should().BeTrue();
        _store.TryGetMemory(memoryId, out var memory).Should().BeTrue();
        var restored = memory ?? throw new InvalidOperationException("恢复后记忆应存在");
        restored.IsArchived.Should().BeFalse();
        restored.ArchivedAt.Should().BeNull();
    }

    [Fact]
    public async Task GetHealthReportAsync_FreshService_LoadsPersistedSnapshot() {
        // 真机：/memory list 能读到磁盘记忆，但新进程 /memory stats、/memory health 却报「总记忆数 0」——
        // MemoryStore 的磁盘快照从未在启动时加载，健康统计读到的是空内存表。
        const string snapshot = """[{"id":"persisted-1","type":0,"content":"persisted memory","tags":[],"createdAt":"2026-12-17T00:00:00Z","lastAccessedAt":"2026-12-17T00:00:00Z","accessCount":10,"relevanceScore":0.8,"ttl":"90.00:00:00","isArchived":false,"metadata":{},"relatedMemoryIds":[]}]""";
        var fileOp = new Mock<IFileOperationService>();
        fileOp.Setup(f => f.ReadFileAsync(It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FileReadResult.SuccessResult("/test/memdir/memories.json", snapshot, 1, 1, 1));
        using var store = new MemoryStore(
            Options.Create(new MemdirOptions { StoragePath = _tempStoragePath }),
            fileOp.Object,
            NullLogger<MemoryStore>.Instance);
        await using var sut = new MemoryManagementService(store, logger: NullLogger<MemoryManagementService>.Instance);

        var report = await sut.GetHealthReportAsync().ConfigureAwait(true);

        report.TotalMemories.Should().Be(1, "首次健康检查应先加载磁盘快照，与 /memory list 的口径一致");
        report.HealthyMemories.Should().Be(1);
    }

    [Fact]
    public async Task ArchiveMemoryAsync_NonExistent_ShouldReturnFalse() {
        var result = await _sut.ArchiveMemoryAsync(MemoryId.From("nonexistent_id")).ConfigureAwait(true);
        result.Should().BeFalse();
    }

    [Fact]
    public async Task RestoreMemoryAsync_NonExistent_ShouldReturnFalse() {
        var result = await _sut.RestoreMemoryAsync(MemoryId.From("nonexistent_id")).ConfigureAwait(true);
        result.Should().BeFalse();
    }
}