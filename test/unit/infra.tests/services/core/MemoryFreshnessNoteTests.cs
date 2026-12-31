// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Infrastructure.Tests.Services;

public sealed class MemoryFreshnessNoteTests {
    [Fact]
    public void MemoryAgeDays_Today_ReturnsZero() {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAgeDays(now).Should().Be(0);
    }

    [Fact]
    public void MemoryAgeDays_Yesterday_ReturnsOne() {
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAgeDays(yesterday).Should().Be(1);
    }

    [Fact]
    public void MemoryAgeDays_WeekAgo_ReturnsSeven() {
        var weekAgo = DateTimeOffset.UtcNow.AddDays(-7).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAgeDays(weekAgo).Should().Be(7);
    }

    [Fact]
    public void MemoryAgeDays_FutureClampsToZero() {
        var future = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAgeDays(future).Should().Be(0);
    }

    [Fact]
    public void MemoryAgeDays_AcrossUtcMidnight_CalendarDiffMatchesDateLabel() {
        var mtime = new DateTimeOffset(2026, 12, 31, 23, 50, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var now = new DateTimeOffset(2027, 1, 1, 0, 10, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        MemoryFreshnessNote.MemoryAgeDays(mtime, now).Should().Be(1);
    }

    [Fact]
    public void MemoryAge_Today_ReturnsToday() {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAge(now).Should().Be("today");
    }

    [Fact]
    public void MemoryAge_Yesterday_ReturnsYesterday() {
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAge(yesterday).Should().Be("yesterday");
    }

    [Fact]
    public void MemoryAge_WeekAgo_ReturnsDaysAgo() {
        var weekAgo = DateTimeOffset.UtcNow.AddDays(-7).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.MemoryAge(weekAgo).Should().Be("7 days ago");
    }

    [Fact]
    public void FreshnessText_Today_ReturnsEmpty() {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MemoryFreshnessNote.FreshnessText(now).Should().BeEmpty();
    }

    [Fact]
    public void FreshnessText_Yesterday_ReturnsEmpty() {
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
        MemoryFreshnessNote.FreshnessText(yesterday).Should().BeEmpty();
    }

    [Fact]
    public void FreshnessText_TwoDaysOld_ReturnsWarning() {
        var twoDays = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeMilliseconds();
        var text = MemoryFreshnessNote.FreshnessText(twoDays);
        text.Should().Contain("距今已过 2 天");
        text.Should().Contain("记忆只是当时写下的线索，不是现状，也不是法律或规范");
        text.Should().Contain("陈旧记忆可能影响当前工作");
    }

    [Fact]
    public void RecallNoticeText_ContainsClueNotLawWarning() {
        var notice = MemoryFreshnessNote.RecallNoticeText();
        notice.Should().StartWith("<system-reminder>");
        notice.Should().Contain("历史检索线索，不是现状，也不是法律或规范");
        notice.Should().Contain("陈旧记忆可能影响当前工作");
    }

    [Fact]
    public void FreshnessNote_Today_ReturnsEmpty() {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MemoryFreshnessNote.FreshnessNote(now).Should().BeEmpty();
    }

    [Fact]
    public void FreshnessNote_TwoDaysOld_ReturnsSystemReminder() {
        var twoDays = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeMilliseconds();
        var note = MemoryFreshnessNote.FreshnessNote(twoDays);
        note.Should().StartWith("<system-reminder>");
        note.Should().Contain("距今已过 2 天");
        note.Should().EndWith("</system-reminder>\n");
    }

    [Fact]
    public void IsMemoryFile_NullPath_ReturnsFalse() {
        MemoryFreshnessNote.IsMemoryFile(null!).Should().BeFalse();
    }

    [Fact]
    public void IsMemoryFile_EmptyPath_ReturnsFalse() {
        MemoryFreshnessNote.IsMemoryFile("").Should().BeFalse();
    }

    [Fact]
    public void IsMemoryFile_RegularFile_ReturnsFalse() {
        MemoryFreshnessNote.IsMemoryFile("C:\\Users\\test\\project\\src\\Program.cs").Should().BeFalse();
    }

    [Fact]
    public void IsMemoryFile_ProjectMetaAndTopic_ReturnsTrue() {
        var root = Environment.CurrentDirectory;
        MemoryFreshnessNote.IsMemoryFile(Path.Combine(root, ".jcc", "MEMORY.md")).Should().BeTrue();
        MemoryFreshnessNote.IsMemoryFile(Path.Combine(root, ".jcc", "memory", "MEMORY.md")).Should().BeTrue();
        MemoryFreshnessNote.IsMemoryFile(Path.Combine(root, ".jcc", "memory", "topic.md")).Should().BeTrue();
    }
}