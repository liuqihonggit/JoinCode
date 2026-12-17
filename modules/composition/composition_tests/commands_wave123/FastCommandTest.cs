namespace Composition.Tests.Commands;

/// <summary>
/// /fast 命令单元测试 — 覆盖 on/off 开关(激活/停用 FastModeService)/enable-disable-1-0 别名/
/// 空参与未识别参数显示状态/FastModeService 缺失时 WorkflowConfig 回退双分支
/// </summary>
[Collection("command-output")]
public sealed class FastCommandTest {
    private static Mock<IFastModeService> CreateFastModeService(bool active = false) {
        var mock = new Mock<IFastModeService>();
        mock.Setup(f => f.IsFastModeActive).Returns(active);
        mock.Setup(f => f.FastModelId).Returns("fast-model");
        mock.Setup(f => f.PrimaryModelId).Returns("primary-model");
        return mock;
    }

    private static (FastCommand Command, ChatCommandContext Context) Arrange(
        string arguments,
        Mock<IFastModeService>? fastMode = null,
        WorkflowConfig? workflowConfig = null,
        Mock<IConfigurationService>? configService = null) {
        var services = CommandTestHarness.CreateServices(
            workflowConfig: workflowConfig,
            configureDi: di => {
                if (fastMode is not null) di.AddSingleton(fastMode.Object);
                if (configService is not null) di.AddSingleton(configService.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new FastCommand(), context);
    }

    [Fact]
    public async Task Execute_On_ActivatesFastModeService() {
        var fastMode = CreateFastModeService();
        var (cmd, context) = Arrange("on", fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Activate(), Times.Once, "on 应激活 FastModeService");
        fastMode.Verify(f => f.Deactivate(), Times.Never);
        output.Should().Contain("快速模式: 已启用 (使用 fast-model)");
    }

    [Fact]
    public async Task Execute_Off_DeactivatesFastModeService() {
        var fastMode = CreateFastModeService(active: true);
        var (cmd, context) = Arrange("off", fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Deactivate(), Times.Once, "off 应停用 FastModeService");
        fastMode.Verify(f => f.Activate(), Times.Never);
        output.Should().Contain("快速模式: 已禁用 (使用 primary-model)");
    }

    [Fact]
    public async Task Execute_NoArgs_WithoutPrimaryModel_PointsToModelCommandFirst() {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.IsFastModeActive).Returns(false);
        fastMode.Setup(f => f.FastModelId).Returns(string.Empty);
        fastMode.Setup(f => f.PrimaryModelId).Returns(string.Empty);
        var (cmd, context) = Arrange("", fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前模型: 未设置");
        // 没主模型时 /fast on 会被 OnEnabledAsync 挡回来，先给真正的下一步（TASK231 真机）
        output.Should().Contain("/model");
        output.Should().NotContain("使用 /fast on 启用");
    }

    [Fact]
    public async Task Execute_Off_WithoutPrimaryModel_PrintsSingleStatusLine() {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.IsFastModeActive).Returns(false);
        fastMode.Setup(f => f.FastModelId).Returns(string.Empty);
        fastMode.Setup(f => f.PrimaryModelId).Returns(string.Empty);
        var (cmd, context) = Arrange("off", fastMode: fastMode);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Split("快速模式:").Length.Should().Be(2, "off 已输出动作回执，不能再叠加一层不同措辞的状态块");
        output.Should().NotContain("当前模型: 未设置");
    }

    [Theory]
    [InlineData("enable")]
    [InlineData("1")]
    public async Task Execute_OnAliases_ActivateFastMode(string arguments) {
        var fastMode = CreateFastModeService();
        var (cmd, context) = Arrange(arguments, fastMode: fastMode);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Activate(), Times.Once, $"{arguments} 应作为 on 的别名激活快速模式");
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("0")]
    public async Task Execute_OffAliases_DeactivateFastMode(string arguments) {
        var fastMode = CreateFastModeService();
        var (cmd, context) = Arrange(arguments, fastMode: fastMode);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Deactivate(), Times.Once, $"{arguments} 应作为 off 的别名停用快速模式");
    }

    [Fact]
    public async Task Execute_On_PersistsFastModeConfig() {
        var fastMode = CreateFastModeService();
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync("fastMode", "true", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var (cmd, context) = Arrange("on", fastMode: fastMode, configService: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.SetAsync("fastMode", "true", It.IsAny<CancellationToken>()), Times.Once,
            "启动装配读 settings.Current.FastMode，/fast on 必须持久化");
        output.Should().NotContain("保存设置失败");
    }

    [Fact]
    public async Task Execute_Off_PersistFailure_ShowsWarning() {
        var fastMode = CreateFastModeService(active: true);
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync("fastMode", "false", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var (cmd, context) = Arrange("off", fastMode: fastMode, configService: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("本次生效，但保存设置失败：重启后可能回退");
    }

    [Fact]
    public async Task Execute_EmptyArgs_ShowsStatusWithoutToggling() {
        var fastMode = CreateFastModeService(active: false);
        var (cmd, context) = Arrange("", fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Activate(), Times.Never, "无参数仅显示状态,不应切换");
        fastMode.Verify(f => f.Deactivate(), Times.Never);
        output.Should().Contain("快速模式: 已禁用 (当前模型: primary-model)");
        output.Should().Contain("使用 /fast on 启用，/fast off 禁用");
    }

    [Fact]
    public async Task Execute_ActiveServiceStatus_ShowsFastModel() {
        var fastMode = CreateFastModeService(active: true);
        var (cmd, context) = Arrange("", fastMode: fastMode);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("快速模式: 已启用 (当前模型: fast-model)",
            "激活状态显示当前使用的是快速模型");
    }

    [Fact]
    public async Task Execute_UnrecognizedArgument_WarnsWithoutStatus() {
        var fastMode = CreateFastModeService();
        var (cmd, context) = Arrange("bogus", fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Activate(), Times.Never, "未识别参数不应触发任何切换");
        fastMode.Verify(f => f.Deactivate(), Times.Never);
        output.Should().Contain("未知参数: bogus", "拼错的参数不能被静默吞掉");
        output.Should().Contain("用法: /fast [on|off]");
        // TASK231：拒绝参数后紧接着打「快速模式: 已禁用」会被读成动作结果
        output.Should().NotContain("快速模式:");
    }

    [Fact]
    public async Task Execute_On_WithoutPrimaryModel_RefusesAndShowsHint() {
        var fastMode = CreateFastModeService();
        fastMode.Setup(f => f.PrimaryModelId).Returns(string.Empty);
        var config = new WorkflowConfig { FastMode = false };
        var (cmd, context) = Arrange("on", fastMode: fastMode, workflowConfig: config);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        fastMode.Verify(f => f.Activate(), Times.Never, "没有主模型时启用只是假状态");
        config.FastMode.Should().BeFalse("拒绝启用时不能改请求侧开关");
        output.Should().Contain("快速模式需要先设置主模型：/model <model-id>");
    }

    [Fact]
    public async Task Execute_On_WithoutService_SetsWorkflowConfigFastMode() {
        var config = new WorkflowConfig();
        var (cmd, context) = Arrange("on", fastMode: null, workflowConfig: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        // 原地改（不再用 with 造新 record）：从命令行服务取到的是同一个实例
        var effectiveConfig = context.GetCommandServices().WorkflowConfig;
        effectiveConfig.Should().NotBeNull();
        Assert.NotNull(effectiveConfig);
        effectiveConfig.FastMode.Should().BeTrue("FastModeService 缺失时应回退设置 WorkflowConfig.FastMode 标志");
        output.Should().Contain("快速模式: 已启用 (使用 fast model)",
            "无服务时模型名回退为占位文案 fast model");
    }

    /// <summary>
    /// 服务存在时也必须写回 <c>WorkflowConfig.FastMode</c> —— 请求侧每轮读它
    /// （<c>ChatOptionsFactory</c> → <c>ExecutionSettingsProvider.FastMode</c>），
    /// 只 Activate 内存台账的话「快速模式已启用」是假的：请求仍然发主模型（TASK150）。
    /// </summary>
    [Theory]
    [InlineData("on", true)]
    [InlineData("off", false)]
    public async Task Execute_WithService_AlsoWritesWorkflowConfigFastMode(string arguments, bool expected) {
        var config = new WorkflowConfig { FastMode = !expected };
        var fastMode = CreateFastModeService(active: !expected);
        var (cmd, context) = Arrange(arguments, fastMode: fastMode, workflowConfig: config);

        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        config.FastMode.Should().Be(expected, "开关必须写回请求侧读取的那份配置，否则 /fast 只改界面");
    }

    [Fact]
    public async Task Execute_Off_WithoutService_ClearsWorkflowConfigFastMode() {
        var config = new WorkflowConfig { FastMode = true };
        var (cmd, context) = Arrange("off", fastMode: null, workflowConfig: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        var effectiveConfig = context.GetCommandServices().WorkflowConfig;
        effectiveConfig.Should().NotBeNull();
        Assert.NotNull(effectiveConfig);
        effectiveConfig.FastMode.Should().BeFalse("off 在服务缺失时应清除 WorkflowConfig.FastMode 标志");
        output.Should().Contain("快速模式: 已禁用 (使用 primary model)");
    }

    [Fact]
    public async Task Execute_On_NeitherServiceNorConfig_ShowsPlaceholderModel() {
        var (cmd, context) = Arrange("on", fastMode: null, workflowConfig: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("快速模式: 已启用 (使用 fast model)",
            "服务与配置均缺失时不应抛异常,回退占位模型名");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new FastCommand();
        cmd.Name.Should().Be("fast");
        cmd.Usage.Should().Be("/fast [on|off]");
        cmd.Description.Should().Contain("快速模式");
    }
}
