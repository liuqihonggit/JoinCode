namespace JoinCode.Composition.DependencyInjection.Tests;

/// <summary>
/// TASK151 §8.3 — 努力级别通道：只转发，不自己存值。
/// <para>锁的是「写的请求侧真正读的那份设置」：如果这里缓存一个字段，
/// <c>/effort</c> 改了设置、降级改了缓存，界面显示 high 而请求仍发 max。</para>
/// </summary>
public sealed class EffortLevelSettingTests {
    [Fact]
    public async Task Set_Should_ForwardToExecutionSettings() {
        var settings = new FakeExecutionSettingsProvider();
        await using var channel = new EffortLevelSetting(settings);

        channel.Set(EffortLevel.High);

        settings.EffortLevel.Should().Be(EffortLevel.High);
    }

    [Fact]
    public async Task Current_Should_ReadExecutionSettings() {
        var settings = new FakeExecutionSettingsProvider { EffortLevel = EffortLevel.Max };
        await using var channel = new EffortLevelSetting(settings);

        channel.Current.Should().Be(EffortLevel.Max);
    }

    [Fact]
    public async Task WithoutSettings_Should_DegradeToAutoWithoutThrowing() {
        await using var channel = new EffortLevelSetting();

        channel.Current.Should().Be(EffortLevel.Auto);
        var act = () => channel.Set(EffortLevel.Low);
        act.Should().NotThrow("精简装配下没有执行设置，切换供应商不该因此失败");
    }

    /// <summary>执行设置替身 — 只有 EffortLevel 参与本组断言。</summary>
    private sealed class FakeExecutionSettingsProvider : IExecutionSettingsProvider {
        public EffortLevel EffortLevel { get; set; } = EffortLevel.Auto;
        public VerbosityLevel? Verbosity { get; set; }
        public ReasoningSummaryMode? ReasoningSummary { get; set; }
        public bool ThinkingEnabled { get; set; }
        public bool FastMode => false;
        public string? FastModelId => null;
        public float? Temperature { get; set; }
        public int? MaxTokens { get; set; }
    }
}
