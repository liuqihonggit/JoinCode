namespace Composition.Tests.Commands;

/// <summary>
/// /compaction 命令单元测试 — 默认 claude-code、三策略切换与持久化、模型主动压缩开关、非法参数拒绝。
/// </summary>
[Collection("command-output")]
public sealed class CompactionCommandTests : IDisposable {
    private static void ResetRuntime() => JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Reset();

    public CompactionCommandTests() => ResetRuntime();

    public void Dispose() => ResetRuntime();

    private static (CompactionCommand Command, ChatCommandContext Context, Mock<IConfigurationService> Config, WorkflowConfig Workflow) Arrange(
        string arguments,
        bool persistResult = true,
        WorkflowConfig? workflowConfig = null) {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(persistResult);
        var workflow = workflowConfig ?? new WorkflowConfig();
        var services = CommandTestHarness.CreateServices(
            workflowConfig: workflow,
            configureDi: di => di.AddSingleton(config.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new CompactionCommand(), context, config, workflow);
    }

    [Fact]
    public async Task Execute_NoArgs_ShowsDefaultClaudeCodeStatus() {
        var (cmd, context, config, _) = Arrange("");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("压缩策略: claude-code（用户配置；当前生效: claude-code");
        output.Should().Contain("模型主动压缩: 关闭");
        output.Should().Contain("claude-code（默认，多轮微压缩+摘要）");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_ModeMapReduce_PersistsAndUpdatesRuntime() {
        var (cmd, context, config, workflow) = Arrange("mode map-reduce");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);
        workflow.CompactionMode.Should().Be("map-reduce");
        config.Verify(c => c.SetAsync("compactionMode", "map-reduce", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("压缩策略已切换: map-reduce");
        output.Should().Contain("当前生效: map-reduce");
    }

    [Fact]
    public async Task Execute_ModeHandoff_PersistsAndUpdatesRuntime() {
        var (cmd, context, config, workflow) = Arrange("mode handoff");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff);
        workflow.CompactionMode.Should().Be("handoff");
        config.Verify(c => c.SetAsync("compactionMode", "handoff", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("压缩策略已切换: handoff");
    }

    [Fact]
    public async Task Execute_ModeAliases_NormalizeToCanonicalValue() {
        var (cmd, context, config, workflow) = Arrange("mode mapreduce");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);
        workflow.CompactionMode.Should().Be("map-reduce");
        config.Verify(c => c.SetAsync("compactionMode", "map-reduce", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("压缩策略已切换: map-reduce");
    }

    [Fact]
    public async Task Execute_ModeClaudeCode_RestoresDefault() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff);
        var (cmd, context, config, workflow) = Arrange("mode claude-code");

        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode);
        workflow.CompactionMode.Should().Be("claude-code");
        config.Verify(c => c.SetAsync("compactionMode", "claude-code", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_InvalidMode_RejectedWithoutPersistOrChange() {
        var (cmd, context, config, workflow) = Arrange("mode bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知压缩策略: bogus");
        output.Should().Contain("claude-code/map-reduce/handoff");
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode);
        workflow.CompactionMode.Should().Be("claude-code");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_ModeMissingValue_ShowsUsage() {
        var (cmd, context, config, _) = Arrange("mode");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /compaction mode <claude-code|map-reduce|handoff>");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_ModelOn_PersistsAndUpdatesRuntime() {
        var (cmd, context, config, workflow) = Arrange("model on");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.ModelProactive.Should().BeTrue();
        workflow.CompactionModelProactive.Should().BeTrue();
        config.Verify(c => c.SetAsync("compactionModelProactive", "true", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("模型主动压缩: 开启");
        output.Should().Contain("slash_call");
    }

    [Fact]
    public async Task Execute_ModelOff_PersistsAndUpdatesRuntime() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetModelProactive(true);
        var (cmd, context, config, workflow) = Arrange("model off");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.ModelProactive.Should().BeFalse();
        workflow.CompactionModelProactive.Should().BeFalse();
        config.Verify(c => c.SetAsync("compactionModelProactive", "false", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("模型主动压缩: 关闭");
    }

    [Fact]
    public async Task Execute_ModelInvalid_RejectedWithoutPersist() {
        var (cmd, context, config, _) = Arrange("model maybe");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知取值: maybe");
        output.Should().Contain("可选: on/off");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_PersistFailure_ShowsWarningButRuntimeUpdated() {
        var (cmd, context, _, workflow) = Arrange("mode map-reduce", persistResult: false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);
        workflow.CompactionMode.Should().Be("map-reduce");
        output.Should().Contain("本次生效，但保存设置失败：重启后可能回退");
    }

    [Fact]
    public async Task Execute_Help_ShowsUsageAndModes() {
        var (cmd, context, _, _) = Arrange("--help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]");
        output.Should().Contain("claude-code");
        output.Should().Contain("map-reduce");
        output.Should().Contain("handoff");
    }

    [Fact]
    public async Task Execute_UnknownAction_ShowsUsage() {
        var (cmd, context, _, _) = Arrange("bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知操作: bogus");
        output.Should().Contain("/compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]");
    }

    [Fact]
    public void NameAndUsage_MetadataConsistent() {
        var cmd = new CompactionCommand();

        cmd.Name.Should().Be("compaction");
        cmd.Aliases.Should().Contain("compact-mode");
        cmd.Usage.Should().Be("/compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]");
        cmd.Description.Should().Contain("claude-code");
    }
}
