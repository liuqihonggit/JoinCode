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
        content.Should().Contain("当前日期: 2026-01-15");
    }

    private sealed class FakeClock : IClockService {
        private readonly DateTime _localNow;
        public FakeClock(DateTime localNow) => _localNow = localNow;
        public TimeProvider TimeProvider => TimeProvider.System;
        public DateTime GetUtcNow() => _localNow;
        public DateTime GetLocalNow() => _localNow;
        public DateTimeOffset GetUtcNowOffset() => new(_localNow);
    }
}