namespace Core.Tests.Memdir;

/// <summary>记忆时效天数的开关对照 — 验证 UTC 日历日差与经过 24 小时两种口径（ADR 0268）。</summary>
public sealed class MemoryFreshnessCalendarDaysTests {
    [Fact]
    public void MemoryAgeDays_AcrossUtcMidnight_TogglesBetweenCalendarDaysAndElapsed() {
        var mtime = new DateTimeOffset(2026, 12, 31, 23, 50, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var now = new DateTimeOffset(2027, 1, 1, 0, 10, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var prev = Environment.GetEnvironmentVariable("JCC_UTC_FRESHNESS_CALENDAR_DAYS");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_FRESHNESS_CALENDAR_DAYS", "1");
            Core.Memdir.MemoryFreshnessNote.MemoryAgeDays(mtime, now).Should().Be(1);

            Environment.SetEnvironmentVariable("JCC_UTC_FRESHNESS_CALENDAR_DAYS", "0");
            Core.Memdir.MemoryFreshnessNote.MemoryAgeDays(mtime, now).Should().Be(0);
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_FRESHNESS_CALENDAR_DAYS", prev);
        }
    }
}
