namespace Core.Tests.Prompts;

public sealed class EnvironmentSectionTests {
    [Fact]
    public void GetContent_ShouldContainCurrentDate() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions { FileSystem = fs });

        var content = EnvironmentSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("当前日期");
        content.Should().Contain(DateTime.Now.ToString("yyyy-MM-dd"));
        content.Should().Contain("<environment>");
        content.Should().Contain("</environment>");
    }

    [Fact]
    public async Task DefaultProvider_BindsSnapshot_EnvironmentSectionRenders() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        PromptConfigSnapshot.Clear();
        await using var provider = new DefaultSystemPromptProvider(fs, new SystemPromptProviderOptions());

        var section = provider.GetSections().Single(s => s.Name == "environment");
        var content = await section.ComputeValueTaskAsync();

        content.Should().NotBeNullOrWhiteSpace("provider 绑定配置快照后环境段应渲染真实内容");
        content.Should().Contain("工作目录");
        content.Should().Contain("/test/project");
    }

    [Fact]
    public void GetContent_ShouldContainDateBeforeWorkingDirectory() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions { FileSystem = fs });

        var content = EnvironmentSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("当前日期");
        content.Should().Contain("工作目录");
        var dateIndex = content!.IndexOf("当前日期", StringComparison.Ordinal);
        var cwdIndex = content.IndexOf("工作目录", StringComparison.Ordinal);
        dateIndex.Should().BeLessThan(cwdIndex, "当前日期应在工作目录之前，便于 LLM 第一时间感知日期");
    }

    [Fact]
    public void GetContent_WithInjectedClock_ShouldUseClockDate() {
        var fixedDate = new DateTime(2026, 1, 15, 10, 30, 0);
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions {
            FileSystem = fs,
            Clock = new FakeClock(fixedDate)
        });

        var content = EnvironmentSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("当前日期(UTC): 2026-01-15");
        content.Should().Contain("本地日期(UTC+00:00): 2026-01-15");
    }

    [Fact]
    public void GetContent_AcrossUtcMidnight_ShouldDualLabelUtcAndLocalDate() {
        // 2027-01-01 00:51 +08:00 == 2026-12-31 16:51 UTC
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions {
            FileSystem = fs,
            Clock = new OffsetFakeClock(
                new DateTime(2026, 12, 31, 16, 51, 0, DateTimeKind.Utc),
                new DateTime(2027, 1, 1, 0, 51, 0, DateTimeKind.Local))
        });

        var content = EnvironmentSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("当前日期(UTC): 2026-12-31");
        content.Should().Contain("本地日期(UTC+08:00): 2027-01-01");
    }

    [Fact]
    public void GetContent_WithUtcDateLedgerOff_ShouldFallbackToLocalDateOnly() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_UTC_DATE_LEDGER");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_DATE_LEDGER", "0");
            var fs = new Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/project");
            PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions {
                FileSystem = fs,
                Clock = new OffsetFakeClock(
                    new DateTime(2026, 12, 31, 16, 51, 0, DateTimeKind.Utc),
                    new DateTime(2027, 1, 1, 0, 51, 0, DateTimeKind.Local))
            });

            var content = EnvironmentSection.GetContent();

            content.Should().NotBeNull();
            content.Should().Contain("当前日期: 2027-01-01");
            content.Should().NotContain("当前日期(UTC)");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_DATE_LEDGER", prevMaster);
        }
    }

    [Fact]
    public void GetContent_WithDateLineDualOff_ShouldFallbackToLocalDate() {
        var prev = Environment.GetEnvironmentVariable("JCC_UTC_DATE_LINE_DUAL");
        try {
            Environment.SetEnvironmentVariable("JCC_UTC_DATE_LINE_DUAL", "0");
            var fs = new Testing.Common.Services.InMemoryFileSystem();
            fs.SetCurrentDirectory("/test/project");
            PromptConfigSnapshot.SetCurrent(new SystemPromptProviderOptions {
                FileSystem = fs,
                Clock = new OffsetFakeClock(
                    new DateTime(2026, 12, 31, 16, 51, 0, DateTimeKind.Utc),
                    new DateTime(2027, 1, 1, 0, 51, 0, DateTimeKind.Local))
            });

            var content = EnvironmentSection.GetContent();

            content.Should().NotBeNull();
            content.Should().Contain("当前日期: 2027-01-01");
            content.Should().NotContain("当前日期(UTC)");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UTC_DATE_LINE_DUAL", prev);
        }
    }

    private sealed class FakeClock : IClockService {
        private readonly DateTime _localNow;
        public FakeClock(DateTime localNow) => _localNow = localNow;
        public TimeProvider TimeProvider => TimeProvider.System;
        public DateTime GetUtcNow() => _localNow;
        public DateTime GetLocalNow() => _localNow;
        public DateTimeOffset GetUtcNowOffset() => new(_localNow);
    }

    /// <summary>分别给出 UTC 与本地墙钟的伪时钟 — 复现跨 UTC 午夜与任意时区偏移。</summary>
    private sealed class OffsetFakeClock(DateTime utcNow, DateTime localNow) : IClockService {
        public TimeProvider TimeProvider => TimeProvider.System;
        public DateTime GetUtcNow() => utcNow;
        public DateTime GetLocalNow() => localNow;
        public DateTimeOffset GetUtcNowOffset() => new(utcNow, TimeSpan.Zero);
    }
}