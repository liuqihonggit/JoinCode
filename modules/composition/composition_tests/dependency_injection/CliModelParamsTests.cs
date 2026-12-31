namespace Core.Tests.DependencyInjection;

/// <summary>
/// CLI 模型参数（--effort / --verbosity / --reasoning-summary）开关族测试 —
/// 锁住 CliTuningParams 总开关与 CliTuningSummary 子开关的三态门控、解析与 ExecutionSettingsProvider 消费。
/// </summary>
[Collection("command-output")]
public sealed class CliTuningParamsTests : IDisposable {
    private readonly List<(string Slot, string? Old)> _saved = [];
    private bool _disposed;

    private void SetEnv(string slot, string? val) {
        _saved.Add((slot, Environment.GetEnvironmentVariable(slot)));
        Environment.SetEnvironmentVariable(slot, val);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        for (var i = _saved.Count - 1; i >= 0; i--)
            Environment.SetEnvironmentVariable(_saved[i].Slot, _saved[i].Old);
    }

    private ExecutionSettingsProvider CreateProvider() =>
        new(new WorkflowConfig(), new Mock<IFileSystem>().Object, new Mock<IProviderDefinitionRegistry>().Object);

    [Fact]
    public void EnvOverride_FlagsOff_ReturnsNull() {
        SetEnv("JCC_CLI_TUNING_PARAMS", "0");
        SetEnv("JCC_CLI_TUNING_SUMMARY", "0");
        SetEnv("JCC_EFFORT_LEVEL", "high");
        SetEnv("JCC_VERBOSITY", "low");
        SetEnv("JCC_REASONING_SUMMARY", "concise");

        Environment.GetEnvironmentVariable("JCC_CLI_TUNING_PARAMS").Should().Be("0");
        Environment.GetEnvironmentVariable("JCC_CLI_TUNING_SUMMARY").Should().Be("0");
        CliModelParamEnv.ReadEffortOverride().Should().BeNull();
        CliModelParamEnv.ReadVerbosityOverride().Should().BeNull();
        CliModelParamEnv.ReadReasoningSummaryOverride().Should().BeNull();
    }

    [Fact]
    public void EnvOverride_MasterOnSummaryOff_ReadsEffortAndVerbosityOnly() {
        SetEnv("JCC_CLI_TUNING_PARAMS", "1");
        SetEnv("JCC_CLI_TUNING_SUMMARY", "0");
        SetEnv("JCC_EFFORT_LEVEL", "high");
        SetEnv("JCC_VERBOSITY", "low");
        SetEnv("JCC_REASONING_SUMMARY", "concise");

        CliModelParamEnv.ReadEffortOverride().Should().Be(EffortLevel.High);
        CliModelParamEnv.ReadVerbosityOverride().Should().Be(VerbosityLevel.Low);
        CliModelParamEnv.ReadReasoningSummaryOverride().Should().BeNull();
    }

    [Fact]
    public void EnvOverride_AllOn_ReadsAllThree() {
        SetEnv("JCC_CLI_TUNING_PARAMS", "1");
        SetEnv("JCC_CLI_TUNING_SUMMARY", "1");
        SetEnv("JCC_EFFORT_LEVEL", "xhigh");
        SetEnv("JCC_VERBOSITY", "HIGH");
        SetEnv("JCC_REASONING_SUMMARY", "detailed");

        CliModelParamEnv.ReadEffortOverride().Should().Be(EffortLevel.Max);
        CliModelParamEnv.ReadVerbosityOverride().Should().Be(VerbosityLevel.High);
        CliModelParamEnv.ReadReasoningSummaryOverride().Should().Be(ReasoningSummaryMode.Detailed);
    }

    [Fact]
    public void EnvOverride_InvalidValues_ReturnNull() {
        SetEnv("JCC_CLI_TUNING_PARAMS", "1");
        SetEnv("JCC_CLI_TUNING_SUMMARY", "1");
        SetEnv("JCC_EFFORT_LEVEL", "bogus");
        SetEnv("JCC_VERBOSITY", "max");
        SetEnv("JCC_REASONING_SUMMARY", "verbose");

        CliModelParamEnv.ReadEffortOverride().Should().BeNull();
        CliModelParamEnv.ReadVerbosityOverride().Should().BeNull();
        CliModelParamEnv.ReadReasoningSummaryOverride().Should().BeNull();
    }

    [Fact]
    public async Task Provider_ReadsEnvOverrides_WhenAllOn() {
        SetEnv("JCC_CLI_TUNING_PARAMS", "1");
        SetEnv("JCC_CLI_TUNING_SUMMARY", "1");
        SetEnv("JCC_EFFORT_LEVEL", "low");
        SetEnv("JCC_VERBOSITY", "high");
        SetEnv("JCC_REASONING_SUMMARY", "auto");
        await using var sut = CreateProvider();

        sut.EffortLevel.Should().Be(EffortLevel.Low);
        sut.Verbosity.Should().Be(VerbosityLevel.High);
        sut.ReasoningSummary.Should().Be(ReasoningSummaryMode.Auto);
    }

    [Fact]
    public async Task Provider_SetOverrides_ReturnSetValues() {
        await using var sut = CreateProvider();

        sut.Verbosity = VerbosityLevel.Medium;
        sut.ReasoningSummary = ReasoningSummaryMode.None;
        sut.EffortLevel = EffortLevel.Max;

        sut.Verbosity.Should().Be(VerbosityLevel.Medium);
        sut.ReasoningSummary.Should().Be(ReasoningSummaryMode.None);
        sut.EffortLevel.Should().Be(EffortLevel.Max);
    }

    [Theory]
    [InlineData("low", VerbosityLevel.Low)]
    [InlineData("MEDIUM", VerbosityLevel.Medium)]
    [InlineData(" high ", VerbosityLevel.High)]
    [InlineData("max", null)]
    [InlineData("", null)]
    public void Parser_ParsesVerbosity(string raw, VerbosityLevel? expected) {
        VerbosityLevelHelper.Parse(raw).Should().Be(expected);
    }

    [Theory]
    [InlineData("auto", ReasoningSummaryMode.Auto)]
    [InlineData("Concise", ReasoningSummaryMode.Concise)]
    [InlineData(" detailed ", ReasoningSummaryMode.Detailed)]
    [InlineData("none", ReasoningSummaryMode.None)]
    [InlineData("verbose", null)]
    public void Parser_ParsesReasoningSummary(string raw, ReasoningSummaryMode? expected) {
        ReasoningSummaryHelper.Parse(raw).Should().Be(expected);
    }
}
