
namespace Core.Tests.Memdir;

public sealed class AssistantDailyLogServiceTests : IDisposable {
    private readonly InMemoryFileOperationService _fileOpService;
    private readonly MemoryStore _memoryStore;
    private readonly Mock<IMemoryPaths> _memoryPathsMock;
    private readonly string _tempBasePath;
    private bool _disposed;

    public AssistantDailyLogServiceTests() {
        _fileOpService = new InMemoryFileOperationService();
        _tempBasePath = "/test/memdir/daily-log";
        _memoryStore = new MemoryStore(
            Options.Create(new MemdirOptions { StoragePath = Path.Combine(_tempBasePath, "store.json") }),
            _fileOpService,
            NullLogger<MemoryStore>.Instance);

        _memoryPathsMock = new Mock<IMemoryPaths>();
        _memoryPathsMock.Setup(p => p.GetUserMemoryDirectory(It.IsAny<string?>()))
            .Returns(Path.Combine(_tempBasePath, "users", "default"));
    }

    private AssistantDailyLogService CreateSut(IClockService? clock = null) {
        return new AssistantDailyLogService(
            _memoryStore,
            _memoryPathsMock.Object,
            _fileOpService,
            NullLogger<AssistantDailyLogService>.Instance,
            clock);
    }

    [Fact]
    public async Task AppendEntryAsync_ShouldAddEntry_ToDailyLog() {
        // Arrange
        await using var sut = CreateSut();
        var content = "执行了代码重构操作";

        // Act
        var entry = await sut.AppendEntryAsync(content, DailyLogCategory.Action).ConfigureAwait(true);

        // Assert
        entry.Should().NotBeNull();
        entry.Content.Should().Be(content);
        entry.Category.Should().Be(DailyLogCategory.Action);

        // 验证日志文件中确实包含该条目
        var logFile = await sut.GetDailyLogAsync().ConfigureAwait(true);
        logFile.Entries.Should().ContainSingle(e => e.Content == content);
    }

    [Fact]
    public async Task GetDailyLogAsync_ShouldReturnTodayLog() {
        // Arrange
        await using var sut = CreateSut();
        await sut.AppendEntryAsync("观察到的信息", DailyLogCategory.Observation).ConfigureAwait(true);
        await sut.AppendEntryAsync("做出的决策", DailyLogCategory.Decision).ConfigureAwait(true);

        // Act
        var logFile = await sut.GetDailyLogAsync().ConfigureAwait(true);

        // Assert
        logFile.Should().NotBeNull();
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        logFile.Date.Should().Be(today);
        logFile.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetDailyLogForDateAsync_ShouldReturnEmptyLog_WhenNoLogForDate() {
        // Arrange
        await using var sut = CreateSut();
        var pastDate = DateTime.UtcNow.AddDays(-30);

        // Act
        var logFile = await sut.GetDailyLogForDateAsync(pastDate).ConfigureAwait(true);

        // Assert
        logFile.Should().NotBeNull();
        logFile.Date.Should().Be(pastDate.ToString("yyyy-MM-dd"));
        logFile.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task BuildDailyLogPromptAsync_ShouldReturnNonEmptyString_WhenEntriesExist() {
        // Arrange
        await using var sut = CreateSut();
        await sut.AppendEntryAsync("执行了操作A", DailyLogCategory.Action).ConfigureAwait(true);
        await sut.AppendEntryAsync("观察到结果B", DailyLogCategory.Observation).ConfigureAwait(true);

        // Act
        var prompt = await sut.BuildDailyLogPromptAsync().ConfigureAwait(true);

        // Assert
        prompt.Should().NotBeNullOrEmpty();
        prompt.Should().Contain("今日日志");
        prompt.Should().Contain("执行了操作A");
        prompt.Should().Contain("观察到结果B");
    }

    [Fact]
    public async Task BuildDailyLogPromptAsync_ShouldReturnEmptyString_WhenNoEntries() {
        // Arrange
        await using var sut = CreateSut();

        // Act
        var prompt = await sut.BuildDailyLogPromptAsync().ConfigureAwait(true);

        // Assert
        prompt.Should().BeEmpty();
    }

    [Fact]
    public async Task AppendEntryAsync_AcrossUtcMidnight_ShouldUseSingleClockRead() {
        var prev = Environment.GetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", "1");
            var first = new DateTime(2026, 12, 31, 23, 59, 59, 980, DateTimeKind.Utc);
            await using var sut = CreateSut(new SteppingClock(first, TimeSpan.FromMilliseconds(60)));

            var entry = await sut.AppendEntryAsync("跨日条目", DailyLogCategory.Action);

            entry.Timestamp.Should().Be(first, "条目时间与分桶日期应取自同一次时钟读取");
            var dec31 = await sut.GetDailyLogForDateAsync(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc));
            dec31.Entries.Should().ContainSingle(e => e.Content == "跨日条目");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", prev);
        }
    }

    [Fact]
    public async Task AppendEntryAsync_AcrossUtcMidnight_WithAnchorOff_KeepsLegacySplit() {
        var prev = Environment.GetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", "0");
            var first = new DateTime(2026, 12, 31, 23, 59, 59, 980, DateTimeKind.Utc);
            await using var sut = CreateSut(new SteppingClock(first, TimeSpan.FromMilliseconds(60)));

            var entry = await sut.AppendEntryAsync("跨日条目", DailyLogCategory.Action);

            entry.Timestamp.Should().Be(first);
            var jan1 = await sut.GetDailyLogForDateAsync(new DateTime(2027, 1, 1, 0, 0, 1, DateTimeKind.Utc));
            jan1.Entries.Should().ContainSingle(e => e.Content == "跨日条目", "关闭锚定时分桶日期取第二次时钟读取，落到次日文件");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", prev);
        }
    }

    [Fact]
    public async Task BuildDailyLogPromptAsync_ShouldMarkUtcHeading() {
        var prev = Environment.GetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", "1");
            await using var sut = CreateSut(new FixedUtcClock(new DateTime(2026, 12, 31, 16, 51, 0, DateTimeKind.Utc)));
            await sut.AppendEntryAsync("条目", DailyLogCategory.Action);

            var prompt = await sut.BuildDailyLogPromptAsync();

            prompt.Should().StartWith("## 今日日志 (2026-12-31 UTC)");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_DAILY_LOG_ANCHOR", prev);
        }
    }

    /// <summary>每次读取都推进固定步长的伪时钟 — 复现跨日窗口内的双读分裂。</summary>
    private sealed class SteppingClock(DateTime firstUtc, TimeSpan step) : IClockService {
        private int _calls;
        public TimeProvider TimeProvider => TimeProvider.System;
        public DateTime GetUtcNow() => firstUtc + step * _calls++;
        public DateTime GetLocalNow() => firstUtc.ToLocalTime();
        public DateTimeOffset GetUtcNowOffset() => new(firstUtc, TimeSpan.Zero);
    }

    /// <summary>固定 UTC 时刻的伪时钟。</summary>
    private sealed class FixedUtcClock(DateTime utcNow) : IClockService {
        public TimeProvider TimeProvider => TimeProvider.System;
        public DateTime GetUtcNow() => utcNow;
        public DateTime GetLocalNow() => utcNow.ToLocalTime();
        public DateTimeOffset GetUtcNowOffset() => new(utcNow, TimeSpan.Zero);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _memoryStore?.Dispose();
        _fileOpService.DisposeSafe();
    }
}