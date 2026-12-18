namespace Composition.Tests.Commands;

/// <summary>
/// /advisor 命令单元测试 — 覆盖空参状态查询(启用/禁用)/off 与 unset 关闭/
/// 有效模型设置/未知模型警告仍设置/服务缺失静默/元数据一致性
/// <para>AdvisorService 用 Moq 桩经 DI 注入;ModelConfigLoader 用 Moq 桩构造注入</para>
/// </summary>
[Collection("command-output")]
public sealed class AdvisorCommandTest {
    private static Mock<IModelConfigLoader> LoaderWithModels(params string[] modelIds) {
        var loader = new Mock<IModelConfigLoader>();
        loader.Setup(l => l.GetAllModelIds()).Returns(modelIds);
        return loader;
    }

    private static (AdvisorCommand Command, ChatCommandContext Context, Mock<IAdvisorService> Service) Arrange(
        string arguments = "",
        Mock<IAdvisorService>? service = null,
        Mock<IModelConfigLoader>? loader = null) {
        var advisorService = service ?? new Mock<IAdvisorService>();
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(advisorService.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new AdvisorCommand(loader?.Object), context, advisorService);
    }

    [Fact]
    public async Task Execute_EmptyArgs_AdvisorEnabled_ShowsModelAndReviewHint() {
        var service = new Mock<IAdvisorService>();
        service.Setup(s => s.GetIsAdvisorEnabledAsync()).ReturnsAsync(true);
        service.Setup(s => s.GetAdvisorModelAsync()).ReturnsAsync("test-model");
        var (cmd, context, _) = Arrange(service: service);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("顾问模型: test-model");
        output.Should().Contain("顾问将审查主模型的工作");
    }

    [Fact]
    public async Task Execute_EmptyArgs_AdvisorDisabled_ShowsEnableHint() {
        var service = new Mock<IAdvisorService>();
        service.Setup(s => s.GetIsAdvisorEnabledAsync()).ReturnsAsync(false);
        var (cmd, context, _) = Arrange(service: service);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("顾问模式：未启用");
        output.Should().Contain("使用 /advisor <model> 启用顾问", "禁用状态应引导用户启用方式");
    }

    [Theory]
    [InlineData("off")]
    [InlineData("unset")]
    [InlineData("OFF")]
    [InlineData("Unset")]
    public async Task Execute_OffOrUnset_ClearsAdvisorModel(string arguments) {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: arguments, service: service);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        service.Verify(s => s.ClearAdvisorModel(), Times.Once, $"{arguments} 应关闭顾问模式(大小写不敏感)");
        output.Should().Contain("顾问模式：已禁用");
    }

    [Fact]
    public async Task Execute_QuotedOff_ClearsAdvisorModel() {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: "\"off\"", service: service);

        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        service.Verify(s => s.ClearAdvisorModel(), Times.Once, "shell 风格引号包围的 off 也应关闭顾问模式");
        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Execute_DashOption_RejectedInsteadOfSavedAsModel() {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: "--bogus", service: service);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never,
            "未知选项不能被当成顾问模型落盘");
        output.Should().Contain("未知选项: --bogus");
        output.Should().Contain("用法: /advisor <model-id>");
    }

    [Theory]
    [InlineData("on")]
    [InlineData("enable")]
    public async Task Execute_OnKeyword_IsNotTreatedAsModelId(string arguments) {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: arguments, service: service);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never,
            "on/enable 不是模型 id，不能被原样写进顾问配置");
        output.Should().Contain("用法: /advisor <model-id>");
    }

    [Theory]
    [InlineData("off extra")]
    [InlineData("on extra")]
    [InlineData("unset extra")]
    public async Task Execute_MultipleTokens_RejectedInsteadOfSavedAsModel(string arguments) {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: arguments, service: service);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never,
            "off/on 是无参开关，模型 id 也不含空格，整串不能落成顾问模型");
        service.Verify(s => s.ClearAdvisorModel(), Times.Never, "带多余 token 的 off 不应被当作合法关闭");
        output.Should().Contain("未知参数: " + arguments);
        output.Should().Contain("用法: /advisor <model-id>");
    }

    [Fact]
    public async Task Execute_KnownModel_SetsAdvisorModelDirectly() {
        var service = new Mock<IAdvisorService>();
        var loader = LoaderWithModels("test-model", "test-model");
        var (cmd, context, _) = Arrange(arguments: "test-model", service: service, loader: loader);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        service.Verify(s => s.SetAdvisorModel("test-model"), Times.Once, "已知模型应直接设置");
        output.Should().Contain("顾问模型: test-model");
        output.Should().Contain("顾问将审查主模型的工作");
        output.Should().NotContain("已知支持模型：", "已知模型不应触发支持列表警告");
    }

    [Fact]
    public async Task Execute_UnknownModel_RejectedWithSupportedList() {
        var service = new Mock<IAdvisorService>();
        var loader = LoaderWithModels("test-model", "test-model");
        var (cmd, context, _) = Arrange(arguments: "llama-x", service: service, loader: loader);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("模型 'llama-x' 可能不支持顾问功能", "未知模型应给出警告");
        output.Should().Contain("已知支持模型：");
        output.Should().Contain("  test-model", "警告应列出全部已知模型辅助选择");
        output.Should().Contain("未设置顾问模型");
        output.Should().NotContain("顾问将审查主模型的工作", "拒绝后不能显示启用成功");
        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never,
            "有模型清单时拼错的模型不能启用");
    }

    [Fact]
    public async Task Execute_UnknownModel_WithoutLoader_StillSetsModel() {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: "any-model", service: service, loader: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        service.Verify(s => s.SetAdvisorModel("any-model"), Times.Once,
            "模型列表加载器缺失(空列表)时仍应设置模型");
        output.Should().Contain("顾问模型: any-model");
    }

    [Fact]
    public async Task Execute_WithoutService_ReturnsSilently() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "test-model");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new AdvisorCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("服务缺失应静默返回而非崩溃");
        output.Should().NotContain("顾问模型:", "无服务时不应渲染顾问状态");
    }

    [Fact]
    public async Task Execute_UnknownModel_EmptyCatalog_GuidesToStatusInsteadOfModelList() {
        var service = new Mock<IAdvisorService>();
        var loader = LoaderWithModels();
        var (cmd, context, _) = Arrange(arguments: "any-model", service: service, loader: loader);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有可用模型清单，无法校验顾问模型 any-model");
        output.Should().Contain("可运行 /status 查看 API 密钥状态", "空清单时排查入口与 /model 共用同一口径，不再让用户去 /model 看一个空列表");
        output.Should().NotContain("运行 /model 查看当前可用的模型 ID");
    }

    [Fact]
    public async Task Execute_HelpFlag_DoesNotSetModel() {
        var service = new Mock<IAdvisorService>();
        var (cmd, context, _) = Arrange(arguments: "--help", service: service, loader: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /advisor [model|off]");
        service.Verify(s => s.SetAdvisorModel(It.IsAny<string>()), Times.Never,
            "帮助旗标不能被当成顾问模型 id 保存");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new AdvisorCommand();
        cmd.Name.Should().Be("advisor");
        cmd.Usage.Should().Be("/advisor [model|off]");
        cmd.Description.Should().Contain("顾问模型");
        cmd.ArgumentHint.Should().Be("[model|off]");
    }
}
