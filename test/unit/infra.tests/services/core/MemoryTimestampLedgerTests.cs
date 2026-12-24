namespace Infrastructure.Tests.Services;

/// <summary>记忆时间账本关键契约测试（ADR 0251）：首次登记为准与损坏回退。</summary>
public sealed class MemoryTimestampLedgerTests {
    [Fact]
    public async Task TryRecordAsync_FirstRegistrationWins_AndWritesJson() {
        await using var fs = new InMemoryFileSystem();
        var cwd = Environment.CurrentDirectory;
        var memoryPath = Path.Combine(cwd, ".jcc", "memory", "MEMORY.md");
        var first = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
        var second = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

        (await MemoryTimestampLedger.TryRecordAsync(fs, cwd, memoryPath, "index", first)).Should().BeTrue();
        (await MemoryTimestampLedger.TryRecordAsync(fs, cwd, memoryPath, "index", second)).Should().BeFalse();

        var ledger = await MemoryTimestampLedger.ReadAsync(fs, cwd);
        ledger.SchemaVersion.Should().Be(1);
        ledger.Entries.Should().ContainSingle();
        ledger.Entries[0].Path.Should().Be(".jcc/memory/MEMORY.md");
        ledger.Entries[0].Kind.Should().Be("index");
        MemoryTimestampLedger.FindRecordedAt(ledger, cwd, memoryPath).Should().Be(first);

        var json = await fs.ReadAllTextAsync(MemoryTimestampLedger.ResolvePath(cwd));
        json.Should().Contain("\"schemaVersion\"").And.Contain("\"recordedAt\"");
    }

    [Fact]
    public async Task ReadAsync_CorruptedLedger_ReturnsEmpty() {
        await using var fs = new InMemoryFileSystem();
        var cwd = Environment.CurrentDirectory;
        await fs.WriteAllTextAsync(MemoryTimestampLedger.ResolvePath(cwd), "{ broken json");

        var ledger = await MemoryTimestampLedger.ReadAsync(fs, cwd);
        ledger.Entries.Should().BeEmpty();
    }
}
